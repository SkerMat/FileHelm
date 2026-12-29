using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace FileHelm
{
    // One bounded, disposable snapshot per local volume. Never create or change a
    // journal. Only trust totals if Windows can account for the entire offline gap.
    internal sealed class SizeStore
    {
        const int Magic=0x46534801, MaxBytes=24*1024*1024, MaxEntries=81920;
        const uint QueryJournal=0x900f4, ReadUnprivileged=0x903ab;
        const uint DirectoryHandle=0x02000000, OpenReparsePoint=0x00200000;
        internal readonly string Root;
        readonly string file;
        readonly uint serial;
        readonly long journal, cursor;
        internal bool EstimatesOnly { get { return journal==0; } }

        [DllImport("kernel32.dll",CharSet=CharSet.Unicode)]
        static extern bool GetVolumeInformation(string root,IntPtr name,int capacity,out uint volume,
            out uint maxComponent,out uint flags,IntPtr format,int formatCapacity);

        [StructLayout(LayoutKind.Sequential)]
        struct FileInfoNative
        {
            public uint Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;
            public uint Volume,LengthHigh,LengthLow,Links,IdHigh,IdLow;
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string path,uint access,uint share,IntPtr security,int disposition,uint flags,IntPtr template);
        [DllImport("kernel32.dll")]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileInfoNative info);
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool DeviceIoControl(SafeFileHandle handle,uint code,byte[] input,int length,
            [Out] byte[] output,int capacity,out int written,IntPtr overlap);

        internal sealed class Row
        {
            internal string Path;
            internal FolderSize Size;
            internal bool Displayed;
            internal int Covered;
        }

        SizeStore(string directory,string root,uint volume,long journalId,long next)
        {
            Root=root;
            serial=volume;
            journal=journalId;
            cursor=next;
            file=Path.Combine(directory,"sizes-"+char.ToUpperInvariant(root[0])+".bin");
        }

        static SizeStore Estimates(string directory,string root,out List<Row> rows)
        {
            rows=null;
            uint volume,maxComponent,flags;
            if(!GetVolumeInformation(root,IntPtr.Zero,0,out volume,out maxComponent,out flags,IntPtr.Zero,0))return null;
            var store=new SizeStore(directory,root,volume,0,0);
            try{rows=store.Read(null,0);}catch(Exception){rows=null;}
            return store;
        }

        internal static SizeStore Open(string directory,string root,out List<Row> rows)
        {
            rows=null;
            if(directory==null || root.Length!=3 || root[1]!=':')return null;
            try
            {
                var drive=new DriveInfo(root);
                if(drive.DriveType!=DriveType.Fixed && drive.DriveType!=DriveType.Removable)return null;
                if(drive.DriveFormat!="NTFS")return Estimates(directory,root,out rows);
                // FILE_TRAVERSE on the root works with the user's normal permissions.
                using(var handle=CreateFile(root,32,7,IntPtr.Zero,3,DirectoryHandle,IntPtr.Zero))
                {
                    FileInfoNative info;
                    var state=new byte[128];
                    int length;
                    if(handle.IsInvalid || !GetFileInformationByHandle(handle,out info) ||
                       !DeviceIoControl(handle,QueryJournal,null,0,state,state.Length,out length,IntPtr.Zero) || length<56)
                        return Estimates(directory,root,out rows);
                    var store=new SizeStore(directory,root,info.Volume,BitConverter.ToInt64(state,0),BitConverter.ToInt64(state,16));
                    long first=Math.Max(BitConverter.ToInt64(state,8),BitConverter.ToInt64(state,24));
                    try{rows=store.Read(handle,first);}catch(Exception){rows=null;}
                    return store;
                }
            }
            catch(Exception){return null;}
        }

        internal long Identity(string path)
        {
            if(EstimatesOnly)return 0;
            try
            {
                using(var handle=CreateFile(@"\\?\"+path,0,7,IntPtr.Zero,3,DirectoryHandle|OpenReparsePoint,IntPtr.Zero))
                {
                    FileInfoNative info;
                    if(handle.IsInvalid || !GetFileInformationByHandle(handle,out info) || info.Volume!=serial ||
                       (info.Attributes & 0x410)!=0x10)return 0;
                    return ((long)info.IdHigh<<32)|info.IdLow;
                }
            }
            catch(Exception){return 0;}
        }

        bool Changes(SafeFileHandle drive,long start,HashSet<long> changed)
        {
            if(start==cursor)return true;
            var input=new byte[48];
            var output=new byte[65536];
            Array.Copy(BitConverter.GetBytes(uint.MaxValue),0,input,8,4);
            Array.Copy(BitConverter.GetBytes(journal),0,input,32,8);
            input[40]=input[42]=2; // USN_RECORD_V2, 64-bit NTFS file references
            var timer=Stopwatch.StartNew();
            while(start<cursor)
            {
                if(timer.ElapsedMilliseconds>1200 || changed.Count>500000)return false;
                Array.Copy(BitConverter.GetBytes(start),input,8);
                int bytes;
                if(!DeviceIoControl(drive,ReadUnprivileged,input,input.Length,output,output.Length,out bytes,IntPtr.Zero) || bytes<8)return false;
                long next=BitConverter.ToInt64(output,0);
                if(next<=start)return false;
                for(int offset=8;offset<bytes;)
                {
                    if(bytes-offset<60 || BitConverter.ToUInt16(output,offset+4)!=2)return false;
                    int length=BitConverter.ToInt32(output,offset);
                    if(length<60 || length>bytes-offset)return false;
                    // Names are deliberately unnecessary. File changes affect their
                    // parent, directory changes also affect the directory itself.
                    changed.Add(BitConverter.ToInt64(output,offset+16));
                    if((BitConverter.ToUInt32(output,offset+52)&16)!=0)
                        changed.Add(BitConverter.ToInt64(output,offset+8));
                    offset+=length;
                }
                start=next;
            }
            return true;
        }

        List<Row> Read(SafeFileHandle drive,long first)
        {
            if(!File.Exists(file) || new FileInfo(file).Length>MaxBytes+32)return null;
            var data=File.ReadAllBytes(file);
            if(data.Length<64 || data.Length>MaxBytes+32)return null;
            int payload=data.Length-32;
            using(var sha=SHA256.Create())
            {
                var digest=sha.ComputeHash(data,0,payload);
                for(int i=0;i<digest.Length;i++)if(digest[i]!=data[payload+i])return null;
            }
            using(var reader=new BinaryReader(new MemoryStream(data,0,payload,false),Encoding.UTF8))
            {
                if(reader.ReadInt32()!=Magic || reader.ReadUInt32()!=serial || reader.ReadInt64()!=journal)return null;
                long saved=reader.ReadInt64();
                if(saved<first || saved>cursor)return null;
                int count=reader.ReadInt32();
                if(count<1 || count>MaxEntries)return null;
                var changed=new HashSet<long>();
                if(!Changes(drive,saved,changed))return null;
                var entries=new Dictionary<string,Row>(StringComparer.OrdinalIgnoreCase);
                for(int i=0;i<count;i++)
                {
                    string path=reader.ReadString();
                    bool displayed=reader.ReadBoolean();
                    var size=new FolderSize{DirectoryId=reader.ReadInt64(),Nodes=reader.ReadInt32(),Bytes=reader.ReadInt64(),
                        RegularBytes=reader.ReadInt64(),VisibleBytes=reader.ReadInt64(),Skipped=reader.ReadInt32(),VisibleSkipped=reader.ReadInt32()};
                    if(path.Length>32767 || !path.StartsWith(Root,StringComparison.OrdinalIgnoreCase) || path.Length<=Root.Length ||
                       (!EstimatesOnly && size.DirectoryId==0) || size.Nodes<1 || size.VisibleBytes<0 || size.RegularBytes<size.VisibleBytes ||
                       size.Bytes<size.RegularBytes || size.VisibleSkipped<0 || size.Skipped<size.VisibleSkipped)return null;
                    if(!changed.Contains(size.DirectoryId))entries.Add(path,new Row{Path=path,Size=size,Displayed=displayed});
                }
                if(reader.BaseStream.Position!=payload)return null;
                if(EstimatesOnly)return entries.Values.ToList();
                // A missing child (changed, unreadable or evicted) rules out reuse
                // of every ancestor. Sibling totals are independently reusable.
                var valid=new List<Row>();
                foreach(var entry in entries.Values.OrderByDescending(row=>row.Path.Length))
                {
                    if(++entry.Covered!=entry.Size.Nodes)continue;
                    valid.Add(entry);
                    Row parent;
                    if(entries.TryGetValue(FolderSizeCache.ParentPath(entry.Path),out parent))parent.Covered+=entry.Covered;
                }
                return valid;
            }
        }

        internal void Save(IEnumerable<Row> entries)
        {
            string temporary=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            try
            {
                using(var data=new MemoryStream())
                using(var writer=new BinaryWriter(data,Encoding.UTF8))
                {
                    writer.Write(Magic);writer.Write(serial);writer.Write(journal);writer.Write(cursor);
                    int count=0;
                    writer.Write(count);
                    foreach(var entry in entries)
                    {
                        var s=entry.Size;
                        if(s.Incomplete || (!EstimatesOnly && s.DirectoryId==0) || s.Nodes<1 || entry.Path.Length<=Root.Length)continue;
                        long position=data.Position;
                        writer.Write(entry.Path);writer.Write(entry.Displayed);
                        writer.Write(s.DirectoryId);writer.Write(s.Nodes);writer.Write(s.Bytes);
                        writer.Write(s.RegularBytes);writer.Write(s.VisibleBytes);writer.Write(s.Skipped);writer.Write(s.VisibleSkipped);
                        if(data.Position>MaxBytes){data.SetLength(position);break;}
                        if(++count==MaxEntries)break;
                    }
                    data.Position=24;writer.Write(count);writer.Flush();
                    Directory.CreateDirectory(Path.GetDirectoryName(file));
                    using(var output=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                    using(var sha=SHA256.Create())
                    {
                        data.WriteTo(output);
                        output.Write(sha.ComputeHash(data.GetBuffer(),0,(int)data.Length),0,32);
                    }
                    if(File.Exists(file))File.Replace(temporary,file,null);
                    else File.Move(temporary,file);
                }
            }
            catch(Exception){try{File.Delete(temporary);}catch(Exception){}}
        }
    }
}
