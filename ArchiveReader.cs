using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using SharpCompress.Archives;
using SharpCompress.Archives.Rar;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Common.Rar;

namespace FileHelm
{
    internal static class ArchiveReader
    {
        // Resolve the bundled .NET Framework libraries lazily. The file manager
        // and ZIP operations don't have to load the RAR / 7z decoder at startup.
        static readonly Dictionary<string, Assembly> Loaded = new Dictionary<string, Assembly>();

        static ArchiveReader()
        {
            AppDomain.CurrentDomain.AssemblyResolve += ResolveLibrary;
        }

        static Assembly ResolveLibrary(object sender, ResolveEventArgs args)
        {
            string name = new AssemblyName(args.Name).Name;
            lock (Loaded)
            {
                Assembly library;
                if (Loaded.TryGetValue(name, out library)) return library;
                using (var stream = typeof(ArchiveReader).Assembly.GetManifestResourceStream("Libraries." + name + ".dll"))
                {
                    if (stream == null) return null;
                    using (var reader = new BinaryReader(stream))
                        library = Assembly.Load(reader.ReadBytes((int)stream.Length));
                }
                Loaded.Add(name, library);
                return library;
            }
        }

        internal static void Extract(string archivePath, string destination, string extension, Func<string,bool> include)
        {
            ReadArchive(archivePath, destination, extension, include, null);
        }

        internal static void List(string path, Action<string,bool,long> add)
        {
            ReadArchive(path,null,Path.GetExtension(path).ToLowerInvariant(),null,add);
        }

        // Install the resolver before the JIT binds the first SharpCompress type.
        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ReadArchive(string archivePath, string destination, string extension, Func<string,bool> include, Action<string,bool,long> add)
        {
            string Encrypted = I18n.T("Archívy chránené heslom zatiaľ nie sú podporované.");
            try
            {
                using (var input = File.OpenRead(archivePath))
                using (IArchive archive = extension == ".rar"
                    ? (IArchive)RarArchive.OpenArchive(input)
                    : SevenZipArchive.OpenArchive(input))
                {
                    if (archive.Entries.Any(entry => entry.IsEncrypted)) throw new NotSupportedException(Encrypted);
                    if (!archive.IsComplete) throw new InvalidDataException(I18n.T("Archív je neúplný alebo mu chýba ďalšia časť."));
                    if(add!=null)
                    {
                        foreach(var entry in archive.Entries)
                        {
                            CheckLink(entry);
                            add(entry.Key,entry.IsDirectory,entry.Size);
                        }
                        return;
                    }
                    var buffer = new byte[81920];
                    if (extension == ".rar" && !archive.IsSolid)
                    {
                        foreach (var entry in archive.Entries)
                            if(include==null || include(entry.Key)) ExtractEntry(entry, entry.OpenEntryStream, destination, buffer);
                        return;
                    }
                    // A sequential reader decodes solid archives only once.
                    using (var reader = archive.ExtractAllEntries())
                        while (reader.MoveToNextEntry())
                            if(include==null || include(reader.Entry.Key)) ExtractEntry(reader.Entry, reader.OpenEntryStream, destination, buffer);
                }
            }
            catch (CryptographicException error) { throw new NotSupportedException(Encrypted, error); }
            catch (SharpCompressException error)
            {
                throw new InvalidDataException(I18n.T("Archív je neúplný, poškodený alebo používa nepodporovaný spôsob kompresie. ") + error.Message, error);
            }
        }

        static void CheckLink(IEntry entry)
        {
            var rar = entry as RarEntry;
            if (entry.LinkTarget != null || (rar != null && rar.IsRedir))
                throw new InvalidDataException(I18n.T("Odkazy v archíve nie sú podporované: ") + entry.Key);
        }

        static void ExtractEntry(IEntry entry, Func<Stream> open, string destination, byte[] buffer)
        {
            CheckLink(entry);
            var rar = entry as RarEntry;
            string path = FileOperations.PrepareEntry(destination, entry.Key, entry.IsDirectory, entry.Size);
            if (path == null) return;
            // RAR streams verify their own checksum, which may be BLAKE2sp instead of CRC-32.
            uint? crc = rar == null ? (uint?)entry.Crc : null;
            using (var data = open())
                FileOperations.WriteEntry(data, path, entry.Key, entry.Size, crc, buffer);
            if (entry.LastModifiedTime.HasValue)
                File.SetLastWriteTime(path, entry.LastModifiedTime.Value);
        }
    }
}
