using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace FileHelm
{
    // Keep the shell identifier returned for this exact deletion. A name and date
    // are not unique when several versions of a file are in the Recycle Bin.
    [ComVisible(true),Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IProgressSink
    {
        void StartOperations();
        void FinishOperations(int hr);
        void PreRenameItem(uint flags,IntPtr item,IntPtr name);
        void PostRenameItem(uint flags,IntPtr item,IntPtr name,int hr,IntPtr result);
        void PreMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name);
        void PostMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int hr,IntPtr result);
        void PreCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name);
        void PostCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int hr,IntPtr result);
        void PreDeleteItem(uint flags,IntPtr item);
        void PostDeleteItem(uint flags,IntPtr item,int hr,IntPtr result);
        void PreNewItem(uint flags,IntPtr folder,IntPtr name);
        void PostNewItem(uint flags,IntPtr folder,IntPtr name,IntPtr templateName,uint attrs,int hr,IntPtr result);
        void UpdateProgress(uint total,uint complete);
        void ResetTimer();
        void PauseTimer();
        void ResumeTimer();
    }

    [ComVisible(true),ClassInterface(ClassInterfaceType.None)]
    public sealed class Sink:IProgressSink
    {
        [DllImport("shell32.dll")] static extern int SHGetIDListFromObject(IntPtr item,out IntPtr list);
        [DllImport("shell32.dll",ExactSpelling=true)] static extern uint ILGetSize(IntPtr list);
        internal byte[] Identifier;
        public void PostDeleteItem(uint flags,IntPtr item,int hr,IntPtr result)
        {
            IntPtr list;
            if(hr<0 || result==IntPtr.Zero || SHGetIDListFromObject(result,out list)<0 || list==IntPtr.Zero)return;
            try{
                var id=new byte[ILGetSize(list)];
                Marshal.Copy(list,id,0,id.Length);
                Identifier=id;
            }finally{Marshal.FreeCoTaskMem(list);}
        }
        public void StartOperations(){}
        public void FinishOperations(int hr){}
        public void PreRenameItem(uint flags,IntPtr item,IntPtr name){}
        public void PostRenameItem(uint flags,IntPtr item,IntPtr name,int hr,IntPtr result){}
        public void PreMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name){}
        public void PostMoveItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int hr,IntPtr result){}
        public void PreCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name){}
        public void PostCopyItem(uint flags,IntPtr item,IntPtr folder,IntPtr name,int hr,IntPtr result){}
        public void PreDeleteItem(uint flags,IntPtr item){}
        public void PreNewItem(uint flags,IntPtr folder,IntPtr name){}
        public void PostNewItem(uint flags,IntPtr folder,IntPtr name,IntPtr templateName,uint attrs,int hr,IntPtr result){}
        public void UpdateProgress(uint total,uint complete){}
        public void ResetTimer(){}
        public void PauseTimer(){}
        public void ResumeTimer(){}
    }

    internal static partial class RecycleBin
    {
        [DllImport("shell32.dll",ExactSpelling=true,PreserveSig=false)]
        static extern void SHCreateItemFromIDList(byte[] pidl,ref Guid iid,out IShellItem item);

        internal static void Restore(byte[] id,string path)
        {
            if(id==null || File.Exists(path) || Directory.Exists(path))
                throw new IOException(I18n.T("Skontrolujte položky:")+" "+path);
            var operation=(IFileOperation)new FileOperation();
            IShellItem item=null,destination=null;
            try{
                Guid iid=typeof(IShellItem).GUID;
                SHCreateItemFromIDList(id,ref iid,out item);
                SHCreateItemFromParsingName(Path.GetDirectoryName(path),IntPtr.Zero,ref iid,out destination);
                operation.SetOperationFlags(0x00100000|0x0400|0x0004|0x0008);
                operation.MoveItem(item,destination,Path.GetFileName(path),IntPtr.Zero);
                operation.PerformOperations();
                bool aborted;
                operation.GetAnyOperationsAborted(out aborted);
                if(aborted || !(File.Exists(path)||Directory.Exists(path)))throw new IOException(path);
            }finally{
                if(item!=null)Marshal.ReleaseComObject(item);
                if(destination!=null)Marshal.ReleaseComObject(destination);
                Marshal.ReleaseComObject(operation);
            }
        }
    }

    internal sealed class Journal
    {
        sealed class Change
        {
            internal string Source,Target,Stamp;
            internal bool Trash,Copy;
            internal byte[] Id;
            internal RenamePlan[] Names;
            internal string[] Stamps;
        }
        readonly List<List<Change>> undo=new List<List<Change>>(),redo=new List<List<Change>>();
        List<Change> pending;
        internal void Begin(){pending=new List<Change>();}
        internal void ForgetRedo(){redo.Clear();}
        internal void Barrier(){undo.Clear();redo.Clear();pending=null;}
        internal void End()
        {
            if(pending!=null && pending.Count!=0)
            {
                undo.Add(pending);
                if(undo.Count>50)undo.RemoveAt(0);
                redo.Clear();
            }
            pending=null;
        }

        internal IEnumerable<string> History()
        {
            foreach(var group in undo.AsEnumerable().Reverse())
            {
                var c=group.First();
                string title=c.Names!=null?"Hromadné premenovanie":c.Trash?"Do Koša":c.Copy?"Kopírovať":
                    Inventory.Paths.Equals(Path.GetDirectoryName(c.Source),Path.GetDirectoryName(c.Target))?"Premenovať":"Presunúť";
                string path=c.Names!=null?c.Names[0].Target:c.Target??c.Source;
                yield return I18n.T(title)+"   ·   "+(c.Names==null?group.Count:c.Names.Length)+"   ·   "+path;
            }
        }

        static FileRow Row(string path)
        {
            return new FileRow(Directory.Exists(path)?(FileSystemInfo)new DirectoryInfo(path):new FileInfo(path));
        }

        // Hash the metadata tree, not the file data. Reject links and unreadable
        // trees rather than hiding later changes inside a folder during undo.
        static string Stamp(string path)
        {
            using(var h=SHA256.Create())
            using(var stream=new CryptoStream(Stream.Null,h,CryptoStreamMode.Write))
            using(var writer=new BinaryWriter(stream))
            {
                var folders=new Stack<string>();
                folders.Push(path);
                while(folders.Count>0)
                {
                    var p=folders.Pop();
                    var attributes=File.GetAttributes(p);
                    if(attributes.HasFlag(FileAttributes.ReparsePoint))throw new IOException(p);
                    writer.Write(p.Substring(path.Length));
                    writer.Write((int)attributes);
                    writer.Write(File.GetCreationTimeUtc(p).Ticks);
                    writer.Write(File.GetLastWriteTimeUtc(p).Ticks);
                    if(attributes.HasFlag(FileAttributes.Directory))
                        foreach(var entry in Directory.EnumerateFileSystemEntries(p).OrderBy(n=>n,StringComparer.Ordinal))folders.Push(entry);
                    else writer.Write(new FileInfo(p).Length);
                }
                writer.Flush();stream.FlushFinalBlock();
                return Convert.ToBase64String(h.Hash);
            }
        }
        internal void Transferred(string from,string to,bool move)
        {
            if(pending==null)return;
            try{pending.Add(new Change{Source=from,Target=to,Copy=!move,Stamp=Stamp(to)});}
            catch(Exception){Barrier();}
        }
        internal void Deleted(string path,byte[] id)
        {
            if(pending==null)return;
            if(id==null){Barrier();return;}
            pending.Add(new Change{Source=path,Trash=true,Id=id});
        }
        internal void Renamed(RenamePlan[] plans)
        {
            if(pending==null)return;
            try{pending.Add(new Change{Names=plans,Stamps=plans.Select(p=>Stamp(p.Target)).ToArray()});}
            catch(Exception){Barrier();}
        }
        static void Validate(string path,string stamp)
        {
            if(stamp!=Stamp(path))throw new IOException(I18n.T("Položka sa zmenila: ")+path);
        }
        internal string Replay(bool forward,Action<string,string> moved)
        {
            var from=forward?redo:undo;
            var to=forward?undo:redo;
            if(from.Count==0)return I18n.T("Žiadne položky");
            var batch=from.Last();
            var completed=new List<Change>();
            try{
                while(batch.Count>0)
                {
                    var c=batch.Last();
                    if(c.Names!=null)
                    {
                        var plans=c.Names.Select((p,i)=>{
                            Validate(p.Target,c.Stamps[i]);
                            return new RenamePlan(Row(p.Target),p.Old);
                        }).ToArray();
                        RenamePlan.Apply(plans);
                        c.Names=plans;
                        c.Stamps=plans.Select(p=>Stamp(p.Target)).ToArray();
                        foreach(var p in plans)moved(p.Source,p.Target);
                    }
                    else if(c.Trash || c.Copy)
                    {
                        string path=c.Trash?c.Source:c.Target;
                        Inventory.SafeFolder(Path.GetDirectoryName(path));
                        if(c.Trash==forward)
                        {
                            Validate(path,c.Stamp);
                            c.Id=RecycleBin.Delete(path);
                            moved(path,null);
                        }
                        else
                        {
                            RecycleBin.Restore(c.Id,path);
                            c.Stamp=Stamp(path);
                        }
                    }
                    else
                    {
                        string source=forward?c.Source:c.Target,dest=forward?c.Target:c.Source;
                        Validate(source,c.Stamp);
                        Inventory.SafeFolder(Path.GetDirectoryName(dest));
                        Inventory.SafeFolder(Path.GetDirectoryName(source));
                        if(Inventory.Paths.Equals(Path.GetDirectoryName(source),Path.GetDirectoryName(dest)))
                            FileOperations.Rename(Row(source),dest);
                        else FileOperations.Relocate(source,dest);
                        c.Stamp=Stamp(dest);
                        moved(source,dest);
                    }
                    completed.Add(c);
                    batch.RemoveAt(batch.Count-1);
                }
            }finally{
                if(batch.Count==0)from.RemoveAt(from.Count-1);
                if(completed.Count>0)to.Add(completed);
            }
            return I18n.T(forward?"Znova":"Vrátiť späť")+"  ·  "+completed.Count;
        }
    }

    internal sealed partial class Explorer
    {
        readonly Journal journal=new Journal();
        void Replay(bool forward)
        {
            if(working)return;
            Run(I18n.T(forward?"Znova":"Vrátiť späť"),delegate{
                try{return journal.Replay(forward,UpdateFavorites);}
                finally{folderSizes.Clear();}
            });
        }
        void RecycleTracked(string path)
        {
            var id=RecycleBin.Delete(path);
            journal.Deleted(path,id);
            UpdateFavorites(path,null);
            folderSizes.Invalidate(path,true);
        }
    }
}
