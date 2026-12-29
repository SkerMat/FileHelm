using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace FileHelm
{
    public sealed partial class FileRow : INotifyPropertyChanged
    {
        static CultureInfo Culture { get { return I18n.Culture; } }

        internal FileRow(FileSystemInfo item)
        {
            FullPath = item.FullName;
            Name = item.Name;
            IsDirectory = item is DirectoryInfo;
            IsDirectoryLink = IsDirectory && (item.Attributes & FileAttributes.ReparsePoint) != 0;
            SizeReady = !IsDirectory || IsDirectoryLink;
            Extension = item.Extension.ToLowerInvariant();
            IsArchive = !IsDirectory && FileOperations.CanExtract(Extension);
            Modified = item.LastWriteTime;
            Length = IsDirectory ? 0 : ((FileInfo)item).Length;
        }

        public string FullPath { get; private set; }
        public string Name { get; private set; }
        public bool IsDirectory { get; private set; }
        public string Extension { get; private set; }
        public bool IsArchive { get; private set; }
        public DateTime Modified { get; private set; }
        public long Length { get; private set; }
        public FileIcon Icon { get { return FileIcon.For(this); } }
        public string TypeText { get { return IsDirectory ? I18n.T("Priečinok") : Extension.Length == 0 ? I18n.T("Bez prípony") : Extension.Substring(1).ToUpperInvariant(); } }
        internal bool IsDirectoryLink { get; private set; }
        internal long? SizeEstimate;
        internal bool SizeReady { get; private set; }
        internal bool SizeIncomplete { get; private set; }
        public string SizeText
        {
            get
            {
                if (IsDirectoryLink) return "–";
                if (!SizeReady) return SizeEstimate.HasValue ? "≈ " + FormatSize(SizeEstimate.Value) : "…";
                if (SizeIncomplete && Length == 0) return "N/A";
                return (SizeIncomplete ? "≥ " : "") + FormatSize(Length);
            }
        }
        public string SizeDetail
        {
            get
            {
                if (IsDirectoryLink) return I18n.T("Odkaz na priečinok sa do veľkosti nezapočítava.");
                if (!SizeReady) return (SizeEstimate.HasValue ? SizeText + " · " : "") + I18n.T("Počítam veľkosť…");
                if (SizeIncomplete && Length == 0) return I18n.T("Veľkosť sa nepodarilo zistiť.");
                return SizeText + " (" + Length.ToString("N0", Culture) + " B)" +
                    (SizeIncomplete ? I18n.T(" · Časť obsahu je nedostupná.") : "");
            }
        }
        public event PropertyChangedEventHandler PropertyChanged;

        internal void SetSize(FolderSize size)
        {
            Length = size.Bytes;
            SizeIncomplete = size.Incomplete;
            SizeReady = true;
            SizeEstimate = null;
            var changed = PropertyChanged;
            if (changed == null) return;
            changed(this, new PropertyChangedEventArgs("SizeText"));
            changed(this, new PropertyChangedEventArgs("SizeDetail"));
        }
        public string DateText { get { return Modified.ToString("dd.MM.yyyy  HH:mm", Culture); } }

        internal static string FormatSize(long bytes)
        {
            var units = new[] { "B", "KB", "MB", "GB", "TB" };
            double size = bytes;
            int unit = 0;
            while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
            return size.ToString(unit == 0 ? "N0" : "0.#", Culture) + " " + units[unit];
        }
    }

    internal static class FileOperations
    {
        internal static string Describe(FileRow row)
        {
            FileSystemInfo item = row.IsDirectory ? (FileSystemInfo)new DirectoryInfo(row.FullPath) : new FileInfo(row.FullPath);
            if (!item.Exists) throw new IOException(I18n.T("Položka už nie je dostupná."));
            string details = row.Name + I18n.T("\n\nTyp   ") + row.TypeText + I18n.T("\nCesta   ") + item.FullName;
            var file = item as FileInfo;
            if (file != null)
                details += I18n.T("\nVeľkosť   ") + FileRow.FormatSize(file.Length) + " (" + file.Length.ToString("N0") + " B)";
            const string dateFormat = "dd.MM.yyyy HH:mm:ss";
            details += I18n.T("\nVytvorené   ") + item.CreationTime.ToString(dateFormat)
                + I18n.T("\nZmenené   ") + item.LastWriteTime.ToString(dateFormat)
                + I18n.T("\nPosledný prístup   ") + item.LastAccessTime.ToString(dateFormat);
            var attributes = item.Attributes;
            if (attributes.HasFlag(FileAttributes.ReadOnly)) details += I18n.T("\nIba na čítanie");
            if (attributes.HasFlag(FileAttributes.Hidden)) details += I18n.T("\nSkrytá položka");
            if (attributes.HasFlag(FileAttributes.System)) details += I18n.T("\nSystémová položka");
            return details;
        }

        static readonly StringComparer PathComparer = StringComparer.OrdinalIgnoreCase;
        const int SearchLimit = 2000;

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        internal static extern int StrCmpLogicalW(string first, string second);

        internal static DirectoryInfo[] Subfolders(string path, bool showHidden)
        {
            return new DirectoryInfo(path).EnumerateDirectories()
                .Where(item => showHidden || (item.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .OrderBy(item => item.Name, Comparer<string>.Create(StrCmpLogicalW)).ToArray();
        }

        internal sealed class Listing
        {
            internal readonly List<FileRow> Rows = new List<FileRow>();
            internal readonly List<FileRow> SizeRows = new List<FileRow>();
            // Only direct children contribute to the total. Search matches deeper
            // in the tree are already included in their parent directory's size.
            internal readonly HashSet<FileRow> PendingTotal = new HashSet<FileRow>();
            internal FolderSize Total;
            internal DriveSpace Drive;
            internal bool IsDrive { get { return Drive != null; } }
            internal int Skipped;
            internal bool Limited;

            internal void IncludeSize(FileRow row)
            {
                if (!PendingTotal.Remove(row)) return;
                Total.Bytes += row.Length;
                Total.Incomplete |= row.SizeIncomplete;
            }
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern bool GetDiskFreeSpaceEx(string directory, out long available, out long capacity, out long free);

        internal sealed class DriveSpace
        {
            internal long Capacity, Free;
            internal bool Available { get { return Capacity > 0 && Free >= 0 && Free <= Capacity; } }
            internal long Used { get { return Capacity - Free; } }
            internal double Fraction { get { return Available ? (double)Used / Capacity : 0; } }
            internal string Summary
            {
                get { return Available ? I18n.T("Obsadené: ") + FileRow.FormatSize(Used) + I18n.T(" z ") +
                    FileRow.FormatSize(Capacity) : I18n.T("Kapacita nedostupná"); }
            }
            internal string Detail
            {
                get { return Available ? I18n.T("Obsadené: ") + FileRow.FormatSize(Used) + " (" + Fraction.ToString("P1") +
                    I18n.T(")\nVoľné: ") + FileRow.FormatSize(Free) + I18n.T("\nKapacita: ") + FileRow.FormatSize(Capacity)
                    : I18n.T("Veľkosť disku sa nepodarilo zistiť."); }
            }
        }

        // Query the volume only at its root, independently of any file filters or cached scan.
        internal static DriveSpace ReadDriveSpace(string fullPath)
        {
            string root = Path.GetPathRoot(fullPath);
            if (!PathComparer.Equals(fullPath.TrimEnd('\\'), root.TrimEnd('\\'))) return null;
            var drive = new DriveSpace();
            long available;
            if (!GetDiskFreeSpaceEx(root.TrimEnd('\\') + "\\", out available, out drive.Capacity, out drive.Free))
                drive.Capacity = 0;
            return drive;
        }

        internal static Listing List(string path, bool hidden, string query, bool recursive, CancellationToken token)
        {
            var result = new Listing();
            var matcher = new SearchQuery(query);
            var root = new DirectoryInfo(path);
            result.Drive = ReadDriveSpace(root.FullName);
            var pending = new Stack<DirectoryInfo>();
            pending.Push(root);
            while (pending.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                var folder = pending.Pop();
                bool count = folder == root && !result.IsDrive;
                try
                {
                    foreach (var item in folder.EnumerateFileSystemInfos())
                    {
                        token.ThrowIfCancellationRequested();
                        try
                        {
                            FileAttributes attributes = item.Attributes;
                            bool visible = hidden || (attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0;
                            if (recursive && !result.Limited && visible && item is DirectoryInfo && !attributes.HasFlag(FileAttributes.ReparsePoint))
                                pending.Push((DirectoryInfo)item);
                            bool match = visible && !result.Limited && (query.Length == 0 || matcher.Matches(item, token));
                            if (match && recursive && result.Rows.Count == SearchLimit)
                            {
                                result.Limited = true;
                                if (!count) return result;
                                // Finish counting this directory even when the search is capped.
                                pending.Clear();
                                match = false;
                            }
                            if (count && item is FileInfo) result.Total.Bytes += ((FileInfo)item).Length;
                            if (!match && !(count && item is DirectoryInfo)) continue;
                            var row = new FileRow(item);
                            if (match) result.Rows.Add(row);
                            if (!row.SizeReady)
                            {
                                result.SizeRows.Add(row);
                                if (count) result.PendingTotal.Add(row);
                            }
                        }
                        catch (IOException) { result.Skipped++; result.Total.Incomplete |= count; }
                        catch (UnauthorizedAccessException) { result.Skipped++; result.Total.Incomplete |= count; }
                    }
                }
                catch (IOException) { if (folder == root) throw; result.Skipped++; }
                catch (UnauthorizedAccessException) { if (folder == root) throw; result.Skipped++; }
            }
            return result;
        }

        internal static string Normalize(string path)
        {
            string full = Path.GetFullPath(path);
            return PathComparer.Equals(Path.GetPathRoot(full), full) ? full : full.TrimEnd('\\', '/');
        }

        static bool Within(string candidate, string parent)
        {
            return candidate.StartsWith(parent.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
        }

        internal static string ChildPath(string folder, string name)
        {
            string stem = name.Split('.')[0].TrimEnd(' ');
            string upper = stem.ToUpperInvariant();
            bool device = new[] { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$" }.Contains(upper) ||
                (upper.Length == 4 && (upper.StartsWith("COM", StringComparison.Ordinal) || upper.StartsWith("LPT", StringComparison.Ordinal)) &&
                "123456789¹²³".Contains(upper[3]));
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal) || device)
                throw new IOException(I18n.T("Neplatný názov: ") + name);
            return Path.Combine(folder, name);
        }

        static void RequireAvailable(string path)
        {
            if (File.Exists(path) || Directory.Exists(path))
                throw new IOException(I18n.T("Položka s týmto názvom už existuje: ") + path);
        }

        internal static string AvailablePath(string path, bool file)
        {
            string folder = Path.GetDirectoryName(path);
            string name = Path.GetFileName(path);
            string extension = file && name.LastIndexOf('.') > 0 ? Path.GetExtension(path) : "";
            name = name.Substring(0, name.Length - extension.Length);
            string candidate = path;
            int copy = 2;
            while (File.Exists(candidate) || Directory.Exists(candidate))
                candidate = Path.Combine(folder, name + " (" + copy++ + ")" + extension);
            return candidate;
        }

        internal static string CreateFolder(string folder, string name)
        {
            string path = ChildPath(folder, name);
            RequireAvailable(path);
            Directory.CreateDirectory(path);
            return path;
        }

        internal static void Rename(FileRow row, string target)
        {
            if (row.FullPath == target) return;
            if (PathComparer.Equals(row.FullPath, target))
            {
                string temporary = TemporaryPath(Path.GetDirectoryName(target));
                Move(row.FullPath, temporary, row.IsDirectory);
                try { Move(temporary, target, row.IsDirectory); }
                catch { Move(temporary, row.FullPath, row.IsDirectory); throw; }
                return;
            }
            RequireAvailable(target);
            Move(row.FullPath, target, row.IsDirectory);
        }

        static void Move(string source, string destination, bool directory)
        {
            if (directory) Directory.Move(source, destination);
            else File.Move(source, destination);
        }

        static string TemporaryPath(string folder)
        {
            return Path.Combine(folder, ".filehelm-" + Guid.NewGuid().ToString("N") + ".tmp");
        }

        static void Cleanup(string path)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    foreach (string file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                        ClearReadOnly(file);
                    Directory.Delete(path, true);
                }
                else if (File.Exists(path))
                {
                    ClearReadOnly(path);
                    File.Delete(path);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static void ClearReadOnly(string path)
        {
            var attributes = File.GetAttributes(path);
            if (attributes.HasFlag(FileAttributes.ReadOnly)) File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }

        static void EnsureRegular(string path)
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
                throw new IOException(I18n.T("Položka je symbolický odkaz alebo bod pripojenia: ") + path);
        }

        static void ValidateTransfer(string source, string folder, bool directory)
        {
            if (!directory) return;
            if (PathComparer.Equals(source, folder) || Within(folder, source))
                throw new IOException(I18n.T("Priečinok sa nedá vložiť do seba ani do vlastného podpriečinka."));
            // Refuse a destination alias that could lead back into the source.
            for (var parent = new DirectoryInfo(folder); parent != null; parent = parent.Parent)
                EnsureRegular(parent.FullName);
        }

        internal sealed class TransferConflict
        {
            internal readonly string Source, Target;
            internal readonly bool IsDirectory, CanOverwrite;
            internal readonly int StemLength;
            string copyPath;
            internal string Destination { get; private set; }
            internal bool Overwrite { get; private set; }

            int StemSize(string name)
            {
                int dot = name.LastIndexOf('.');
                return IsDirectory || dot <= 0 ? name.Length : dot;
            }

            internal TransferConflict(string source, string target, bool directory)
            {
                Source = source;
                Target = target;
                IsDirectory = directory;
                StemLength = StemSize(Path.GetFileName(target));
                CanOverwrite = !PathComparer.Equals(source, target) && !Within(source, target)
                    && directory == Directory.Exists(target)
                    && !File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint)
                    && !File.GetAttributes(source).HasFlag(FileAttributes.ReparsePoint);
            }

            internal void Replace()
            {
                if (!CanOverwrite) throw new IOException(I18n.T("Túto položku nemožno prepísať."));
                Overwrite = true;
                Destination = Target;
            }

            internal void Rename(string name)
            {
                var path = ChildPath(Path.GetDirectoryName(Target), name);
                RequireAvailable(path);
                Destination = path;
            }

            internal string RenamedStem
            {
                get
                {
                    string name = Path.GetFileName(Destination);
                    return name.Substring(0, StemSize(name));
                }
            }

            internal void RenameNumbered(string stem, ref int number)
            {
                string extension = Path.GetFileName(Source).Substring(StemLength);
                string path;
                do
                {
                    path = ChildPath(Path.GetDirectoryName(Target), stem + " (" + number++ + ")" + extension);
                } while (File.Exists(path) || Directory.Exists(path));
                Destination = path;
            }

            internal string CopyPath
            {
                get
                {
                    if (copyPath == null)
                    {
                        var copy = Path.GetFileName(Target).Insert(StemLength, I18n.T("-kópia"));
                        copyPath = AvailablePath(ChildPath(Path.GetDirectoryName(Target), copy), !IsDirectory);
                    }
                    return copyPath;
                }
            }

            internal void SaveCopy() { Destination = CopyPath; }
        }

        internal static string Transfer(string source, string folder, bool move, Action<TransferConflict> resolve)
        {
            return TransferTracked(source,folder,move,resolve,null);
        }

        internal static string TransferTracked(string source, string folder, bool move, Action<TransferConflict> resolve, TransferProgress progress)
        {
            if (progress != null) progress.Check();
            source = Normalize(source);
            folder = Normalize(folder);
            bool directory = File.GetAttributes(source).HasFlag(FileAttributes.Directory);
            var destination = ChildPath(folder, Path.GetFileName(source));
            if (move && PathComparer.Equals(source, destination)) return source;
            ValidateTransfer(source, folder, directory);
            bool overwrite = false;
            if (File.Exists(destination) || Directory.Exists(destination))
            {
                var conflict = new TransferConflict(source, destination, directory);
                resolve(conflict);
                if (conflict.Destination == null) return null;
                destination = conflict.Destination;
                overwrite = conflict.Overwrite;
                if (overwrite && directory)
                    for (var parent = new DirectoryInfo(source).Parent; parent != null; parent = parent.Parent)
                        EnsureRegular(parent.FullName);
            }
            TransferCore(source, destination, directory, move, overwrite, progress);
            return destination;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string source, string target, int flags);

        // Publish the completed file in one rename. Never delete the old file first.
        static void Publish(string source, string target, bool directory, bool overwrite)
        {
            if (!overwrite) { Move(source, target, directory); return; }
            const int ReplaceExisting = 1;
            if (!MoveFileEx(source, target, ReplaceExisting))
            {
                int error = Marshal.GetLastWin32Error();
                throw new IOException(new Win32Exception(error).Message, unchecked((int)0x80070000) | error);
            }
        }

        internal static void SyncFile(string source,string target,bool replace,Action recheck)
        {
            var temp=TemporaryPath(Path.GetDirectoryName(target));
            try
            {
                Copy(source,temp,false,null);
                recheck();
                Publish(temp,target,false,replace);
            }
            finally{Cleanup(temp);}
        }

        internal static void Relocate(string source,string destination)
        {
            bool directory=Directory.Exists(source);
            ValidateTransfer(source,Path.GetDirectoryName(destination),directory);
            TransferCore(source,destination,directory,true,false,null);
        }

        static void TransferCore(string source, string destination, bool directory, bool move, bool overwrite, TransferProgress progress)
        {
            if (progress != null) progress.Check();
            if (overwrite)
            {
                EnsureRegular(source);
                EnsureRegular(destination);
                if (directory != Directory.Exists(destination))
                    throw new IOException(I18n.T("Túto položku nemožno prepísať."));
                if (directory)
                {
                    // A merge must never remove items unique to the destination.
                    foreach (var item in new DirectoryInfo(source).EnumerateFileSystemInfos())
                    {
                        EnsureRegular(item.FullName);
                        string target = ChildPath(destination, item.Name);
                        TransferCore(item.FullName, target, item is DirectoryInfo, move, File.Exists(target) || Directory.Exists(target), progress);
                    }
                    if (move) Directory.Delete(source, false);
                    return;
                }
            }
            else RequireAvailable(destination);

            if (move && PathComparer.Equals(Path.GetPathRoot(source), Path.GetPathRoot(destination)))
            {
                try { Publish(source, destination, directory, overwrite); return; }
                catch (IOException error)
                {
                    const int NotSameDevice = 17;
                    if ((error.HResult & 0xFFFF) != NotSameDevice) throw;
                    if (!overwrite) RequireAvailable(destination);
                }
            }

            string temporary = TemporaryPath(Path.GetDirectoryName(destination));
            try
            {
                Copy(source, temporary, directory, progress);
                if (progress != null) progress.Check();
                Publish(temporary, destination, directory, overwrite);
            }
            finally { Cleanup(temporary); }
            if (move)
            {
                try { Recycle(source); }
                catch (Exception error)
                {
                    throw new IOException(I18n.T("Kópia je uložená v cieli, originál sa nepodarilo presunúť do Koša. ") + error.Message, error);
                }
            }
        }

        static void Copy(string source, string destination, bool directory, TransferProgress progress)
        {
            if (progress != null) progress.Check();
            EnsureRegular(source);
            if (!directory)
            {
                if (progress == null) File.Copy(source, destination);
                else progress.CopyFile(source, destination);
                return;
            }
            Directory.CreateDirectory(destination);
            foreach (var item in new DirectoryInfo(source).EnumerateFileSystemInfos())
                Copy(item.FullName, Path.Combine(destination, item.Name), item is DirectoryInfo, progress);
            Directory.SetLastWriteTime(destination, Directory.GetLastWriteTime(source));
        }

        internal static void DeletePermanently(string path)
        {
            path = Normalize(path);
            if (PathComparer.Equals(path.TrimEnd('\\'), Path.GetPathRoot(path).TrimEnd('\\')))
                throw new IOException(I18n.T("Koreň disku nemožno odstrániť."));
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) == 0) File.Delete(path);
            else
            {
                // Never recurse into junctions or directory symlinks.
                if ((attributes & FileAttributes.ReparsePoint) == 0)
                    foreach (var child in Directory.EnumerateFileSystemEntries(path))
                        DeletePermanently(child);
                Directory.Delete(path, false);
            }
        }

        internal static void Recycle(string path)
        {
            // SHFileOperation can fall back to permanent deletion on unsupported volumes.
            // IFileOperation with RECYCLEONDELETE explicitly requires recycling.
            RecycleBin.Delete(path);
        }

        internal static string Compress(IEnumerable<FileRow> selection, string folder, string name)
        {
            string destination = ChildPath(folder, name);
            RequireAvailable(destination);
            var items = selection.ToList();
            foreach (var item in items) ValidateTransfer(item.FullPath, folder, item.IsDirectory);
            if (items.Select(item => item.Name).Distinct(PathComparer).Count() != items.Count)
                throw new IOException(I18n.T("Výber obsahuje viac položiek s rovnakým názvom."));
            string temporary = TemporaryPath(folder);
            try
            {
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
                    foreach (var item in items) AddToZip(archive, item.FullPath, item.Name, item.IsDirectory);
                File.Move(temporary, destination);
            }
            finally { Cleanup(temporary); }
            return destination;
        }

        static void AddToZip(ZipArchive archive, string source, string entry, bool directory)
        {
            EnsureRegular(source);
            if (!directory)
            {
                archive.CreateEntryFromFile(source, entry, CompressionLevel.Optimal);
                return;
            }
            archive.CreateEntry(entry + "/");
            foreach (var item in new DirectoryInfo(source).EnumerateFileSystemInfos())
                AddToZip(archive, item.FullName, entry + "/" + item.Name, item is DirectoryInfo);
        }

        // .NET Framework 4.8 reads the CRC from the ZIP central directory but
        // neither exposes it publicly nor checks it when extracting an entry.
        static readonly FieldInfo EntryCrc = typeof(ZipArchiveEntry).GetField("_crc32", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly uint[] CrcTable = CreateCrcTable();

        static uint[] CreateCrcTable()
        {
            var table = new uint[256];
            for (uint i = 0; i < table.Length; i++)
            {
                uint value = i;
                for (int bit = 0; bit < 8; bit++)
                    value = (value & 1) == 0 ? value >> 1 : (value >> 1) ^ 0xEDB88320u;
                table[i] = value;
            }
            return table;
        }

        static void ExtractFile(ZipArchiveEntry entry, string path, byte[] buffer)
        {
            if (EntryCrc == null || EntryCrc.FieldType != typeof(uint))
                throw new NotSupportedException(I18n.T("Táto verzia .NET nepodporuje kontrolu integrity ZIP archívu."));
            using (var input = entry.Open())
                WriteEntry(input, path, entry.FullName, entry.Length, (uint)EntryCrc.GetValue(entry), buffer);
            File.SetLastWriteTime(path, entry.LastWriteTime.DateTime);
        }

        internal static void WriteEntry(Stream input, string path, string name, long remaining, uint? expected, byte[] buffer)
        {
            uint crc = uint.MaxValue;
            using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    if (count > remaining) throw new InvalidDataException(I18n.T("Nesprávna veľkosť súboru v archíve: ") + name);
                    remaining -= count;
                    if (expected.HasValue)
                        for (int i = 0; i < count; i++)
                            crc = CrcTable[(crc ^ buffer[i]) & 255] ^ (crc >> 8);
                    output.Write(buffer, 0, count);
                }
            }
            if (remaining != 0 || (expected.HasValue && ~crc != expected.Value))
                throw new InvalidDataException(I18n.T("Poškodený súbor v archíve: ") + name);
        }

        internal static bool CanExtract(string extension)
        {
            return extension == ".zip" || extension == ".rar" || extension == ".7z";
        }

        // All formats use the same validated paths and create files exclusively.
        internal static string PrepareEntry(string root, string name, bool directory, long length)
        {
            if (string.IsNullOrEmpty(name) || length < 0 || (directory && length != 0))
                throw new InvalidDataException(I18n.T("Neplatná položka archívu: ") + name);
            name = name.Replace('\\', '/');
            if (directory && name.EndsWith("/", StringComparison.Ordinal)) name = name.Substring(0, name.Length - 1);
            string path = root;
            foreach (var part in name.Split('/'))
                if (part != ".") path = ChildPath(path, part);
            if (directory && path == root) return null;
            if (!Within(Normalize(path), root)) throw new IOException(I18n.T("Archív obsahuje neplatnú cestu."));
            Directory.CreateDirectory(directory ? path : Path.GetDirectoryName(path));
            return directory ? null : path;
        }

        static void ExtractZip(string archivePath, string temporary, Func<string,bool> include)
        {
            var buffer = new byte[81920];
            using (var archive = ZipFile.OpenRead(archivePath))
                foreach (var entry in archive.Entries)
                {
                    string name = entry.FullName.Replace('\\', '/');
                    if(include!=null && !include(name)) continue;
                    string path = PrepareEntry(temporary, name, name.EndsWith("/", StringComparison.Ordinal), entry.Length);
                    if (path != null) ExtractFile(entry, path, buffer);
                }
        }

        internal static string Extract(string archivePath, string folder)
        {
            return ExtractSelected(archivePath,folder,null);
        }

        internal static string ExtractSelected(string archivePath, string folder, Func<string,bool> include)
        {
            string extension = Path.GetExtension(archivePath).ToLowerInvariant();
            if (!CanExtract(extension)) throw new NotSupportedException(I18n.T("Podporované archívy sú ZIP, RAR a 7z."));
            string stem = Path.GetFileNameWithoutExtension(archivePath).TrimEnd(' ', '.');
            string destination = AvailablePath(ChildPath(folder, stem.Length == 0 ? I18n.T("Archív") : stem), false);
            string temporary = TemporaryPath(folder);
            Directory.CreateDirectory(temporary);
            try
            {
                if (extension == ".zip") ExtractZip(archivePath, temporary, include);
                else ArchiveReader.Extract(archivePath, temporary, extension, include);
                if(include!=null && !Directory.EnumerateFileSystemEntries(temporary).Any())
                    throw new IOException(I18n.T("Položka už nie je dostupná."));
                Directory.Move(temporary, destination);
            }
            finally { Cleanup(temporary); }
            return destination;
        }
    }

    internal static partial class RecycleBin
    {
        [ComImport, Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
        class FileOperation { }

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem { }

        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IFileOperation
        {
            void Advise(IntPtr sink, out uint cookie);
            void Unadvise(uint cookie);
            void SetOperationFlags(uint flags);
            void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
            void SetProgressDialog(IntPtr dialog);
            void SetProperties(IntPtr properties);
            void SetOwnerWindow(IntPtr window);
            void ApplyPropertiesToItem(IShellItem item);
            void ApplyPropertiesToItems(IntPtr items);
            void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink);
            void RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string name);
            void MoveItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink);
            void MoveItems(IntPtr items, IShellItem destination);
            void CopyItem(IShellItem item, IShellItem destination, [MarshalAs(UnmanagedType.LPWStr)] string name, IntPtr sink);
            void CopyItems(IntPtr items, IShellItem destination);
            void DeleteItem(IShellItem item, IntPtr sink);
            void DeleteItems(IntPtr items);
            void NewItem(IShellItem destination, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name,
                [MarshalAs(UnmanagedType.LPWStr)] string templateName, IntPtr sink);
            void PerformOperations();
            void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid interfaceId, out IShellItem item);

        internal static byte[] Delete(string path)
        {
            var sink=new Sink();
            var operation = (IFileOperation)new FileOperation();
            IShellItem item = null;
            try
            {
                const uint Silent = 0x0004;
                const uint NoConfirmation = 0x0010;
                const uint AllowUndo = 0x0040;
                const uint NoErrorUi = 0x0400;
                const uint EarlyFailure = 0x00100000;
                const uint RecycleOnDelete = 0x00080000;
                operation.SetOperationFlags(Silent | NoConfirmation | AllowUndo | NoErrorUi | EarlyFailure | RecycleOnDelete);
                Guid id = typeof(IShellItem).GUID;
                SHCreateItemFromParsingName(path, IntPtr.Zero, ref id, out item);
                var observer=Marshal.GetComInterfaceForObject(sink,typeof(IProgressSink));
                try{operation.DeleteItem(item,observer);}finally{Marshal.Release(observer);}
                operation.PerformOperations();
                bool aborted;
                operation.GetAnyOperationsAborted(out aborted);
                if (aborted || File.Exists(path) || Directory.Exists(path))
                    throw new IOException(I18n.T("Položku sa nepodarilo presunúť do Koša: ") + path);
                return sink.Identifier;
            }
            finally
            {
                if (item != null) Marshal.ReleaseComObject(item);
                Marshal.ReleaseComObject(operation);
            }
        }
    }
}
