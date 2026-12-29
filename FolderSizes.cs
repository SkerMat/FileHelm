using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace FileHelm
{
    internal struct FolderSize
    {
        internal long DirectoryId;
        internal int Nodes;
        internal long Bytes;
        internal bool Incomplete;
        // The pane includes hidden entries and file links. Analysis excludes links
        // and can omit hidden subtrees. Derive both totals from the same directory read.
        internal long RegularBytes, VisibleBytes;
        internal int Skipped, VisibleSkipped;
        internal void Include(FolderSize child,bool hidden)
        {
            Nodes+=child.Nodes;
            Bytes+=child.Bytes;
            RegularBytes+=child.RegularBytes;
            Skipped+=child.Skipped;
            Incomplete|=child.Incomplete;
            if(!hidden){VisibleBytes+=child.VisibleBytes;VisibleSkipped+=child.VisibleSkipped;}
        }
    }

    // Both panes share scans. Each job lists just one directory and then waits
    // for child totals without occupying a worker or an open directory handle.
    internal sealed partial class FolderSizes : IDisposable
    {
        struct Child { internal string Path; internal bool Hidden; }

        sealed class Job
        {
            internal string Path;
            internal Job Parent;
            internal List<Observer> Observers;
            internal int Remaining;
            internal FolderSize Size;
            internal bool HiddenInParent;
            internal bool Dirty;
            internal bool Retry;
            internal bool Monitored;
            internal SizeStore Store;
            internal LinkedListNode<Job> Queued;

            internal bool Needed()
            {
                for (var job = this; job != null; job = job.Parent)
                    if (job.Observers != null)
                        foreach (var observer in job.Observers)
                            if (!observer.Token.IsCancellationRequested) return true;
                return false;
            }
        }

        sealed class Observer
        {
            internal CancellationToken Token;
            internal Action<FolderSize> Report;
        }

        readonly object gate = new object();
        readonly Dictionary<string, Job> jobs = new Dictionary<string, Job>(StringComparer.OrdinalIgnoreCase);
        readonly FolderSizeCache cache = new FolderSizeCache();
        readonly Dictionary<string, FileSystemWatcher> watchers = new Dictionary<string, FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);
        readonly LinkedList<Job> queue = new LinkedList<Job>();
        readonly LinkedList<Job> visible = new LinkedList<Job>();
        readonly int maxWorkers = Math.Min(12, Math.Max(2, Environment.ProcessorCount));
        readonly object mounting=new object();
        readonly Dictionary<string,SizeStore> stores=new Dictionary<string,SizeStore>(StringComparer.OrdinalIgnoreCase);
        string storageDirectory;
        string restoringRoot;
        List<KeyValuePair<string,bool>> duringRestore;
        internal void UseStorage(string directory){storageDirectory=directory;}
        int workers;
        int generation;
        bool disposed;

        internal void RestoreCachedSizes(string folder, List<FileRow> rows)
        {
            if (!rows.Exists(row => !row.SizeReady)) return;
            Watch(folder);
            string root = Path.GetPathRoot(folder);
            lock (gate)
            {
                bool monitored = watchers.ContainsKey(root);
                foreach (var row in rows)
                {
                    FolderSize size;
                    if (!row.SizeReady && cache.TryGet(row.FullPath, true, monitored, out size))
                        row.SetSize(size);
                    else if(!row.SizeReady && cache.TryEstimate(row.FullPath,out size))
                        row.SizeEstimate=size.Bytes;
                }
            }
        }

        void Watch(string folder)
        {
            string root=Path.GetPathRoot(folder);
            lock(gate)if(disposed || (watchers.ContainsKey(root) && !String.Equals(restoringRoot,root,StringComparison.OrdinalIgnoreCase)))return;
            lock(mounting)WatchDrive(root);
        }

        void WatchDrive(string root)
        {
            int version;
            lock (gate)
                if (disposed || watchers.ContainsKey(root)) return;

            FileSystemWatcher watcher = null;
            try
            {
                watcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.Attributes,
                    InternalBufferSize = 65536
                };
                watcher.Changed += OnChange;
                watcher.Created += OnChange;
                watcher.Deleted += OnChange;
                watcher.Renamed += OnRename;
                watcher.Error += OnWatchError;
                watcher.EnableRaisingEvents = true;
                lock (gate)
                {
                    if (disposed || watchers.ContainsKey(root)) return;
                    cache.Invalidate(root, true);
                    InvalidateReports(root,true);
                    watchers.Add(root, watcher);
                    watcher = null;
                    version=generation;
                    restoringRoot=root;
                    duringRestore=new List<KeyValuePair<string,bool>>();
                }

                List<SizeStore.Row> rows;
                var store=SizeStore.Open(storageDirectory,root,out rows);
                lock(gate)
                {
                    restoringRoot=null;
                    var changes=duringRestore;
                    duringRestore=null;
                    if(disposed || store==null || !watchers.ContainsKey(root))return;
                    stores[root]=store;
                    if(version!=generation || rows==null || changes==null)return;
                    foreach(var row in rows)cache.Store(row.Path,row.Size,row.Displayed,store);
                    // The watcher was running while we loaded and checked the file.
                    foreach(var change in changes)Invalidate(change.Key,change.Value);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (System.ComponentModel.Win32Exception) { }
            finally { if (watcher != null) watcher.Dispose(); }
        }

        void OnChange(object sender, FileSystemEventArgs args)
        {
            Invalidate(args.FullPath, args.ChangeType != WatcherChangeTypes.Changed);
        }

        void OnRename(object sender, RenamedEventArgs args)
        {
            Invalidate(args.OldFullPath, true);
            Invalidate(args.FullPath, true);
        }

        void OnWatchError(object sender, ErrorEventArgs args)
        {
            var watcher = (FileSystemWatcher)sender;
            string root = watcher.Path;
            lock (gate)
            {
                FileSystemWatcher current;
                if (!watchers.TryGetValue(root, out current) || current != watcher) return;
                cache.Invalidate(root, true);
                InvalidateReports(root,true);
                foreach (var job in jobs.Values)
                    if (job.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) job.Dirty = true;
                if(restoringRoot==root)duringRestore=null;
                if (args.GetException() is InternalBufferOverflowException) return;
                stores.Remove(root);
                watchers.Remove(root);
            }
            watcher.Dispose();
        }

        internal void Invalidate(string path, bool subtree)
        {
            lock (gate)
            {
                if(duringRestore!=null && path.StartsWith(restoringRoot,StringComparison.OrdinalIgnoreCase))
                {
                    if(duringRestore.Count<16384)duringRestore.Add(new KeyValuePair<string,bool>(path,subtree));
                    else duringRestore=null;
                }
                InvalidateReports(path,subtree);
                while (!string.IsNullOrEmpty(path))
                {
                    cache.Invalidate(path, subtree);
                    Job job;
                    if (jobs.TryGetValue(path, out job)) job.Dirty = true;
                    path = FolderSizeCache.ParentPath(path);
                    subtree = false;
                }
            }
        }

        public void Dispose()
        {
            List<FileSystemWatcher> active;
            var snapshots=new Dictionary<SizeStore,List<SizeStore.Row>>();
            lock (gate)
            {
                if(disposed)return;
                disposed = true;
                foreach(var store in stores.Values)
                    snapshots.Add(store,new List<SizeStore.Row>(cache.Export(store.Root)));
                stores.Clear();
                active = new List<FileSystemWatcher>(watchers.Values);
                watchers.Clear();
                Clear();
            }
            foreach (var watcher in active) watcher.Dispose();
            foreach(var snapshot in snapshots)snapshot.Key.Save(snapshot.Value);
        }

        internal void Clear()
        {
            lock (gate)
            {
                generation++;
                cache.Clear();
                ClearReports();
                jobs.Clear();
                queue.Clear();
                visible.Clear();
            }
        }

        internal void Request(FileRow[] rows, CancellationToken token, Action<FileRow, FolderSize> report)
        {
            if (rows.Length == 0) return;
            string root = Path.GetPathRoot(rows[0].FullPath);
            lock (gate)
            {
                if (disposed) return;
                bool monitored = watchers.ContainsKey(root);
                // Put the first rows of the newly opened pane at the front.
                for (int i = rows.Length - 1; i >= 0; i--)
                {
                    var row = rows[i];
                    if (!row.IsDirectory || row.SizeReady) continue;
                    Subscribe(row.FullPath,monitored,token,size=>report(row,size));
                }
                StartWorkers();
            }
        }

        // Called under gate. An analysis and both panes can observe the same job.
        void Subscribe(string path,bool monitored,CancellationToken token,Action<FolderSize> report)
        {
            FolderSize size;
            if(cache.TryGet(path,true,monitored,out size)){report(size);return;}
            var job=GetJob(path,monitored);
            if(job.Queued!=null)
            {
                job.Queued.List.Remove(job.Queued);
                visible.AddFirst(job.Queued);
            }
            if(job.Observers==null)job.Observers=new List<Observer>();
            job.Observers.Add(new Observer{Token=token,Report=report});
        }

        Job GetJob(string path, bool monitored)
        {
            Job job;
            if (jobs.TryGetValue(path, out job))
            {
                if (job.Dirty) job.Retry = true;
                return job;
            }
            SizeStore store;
            stores.TryGetValue(Path.GetPathRoot(path),out store);
            job = new Job { Path = path, Monitored = monitored, Store=store };
            jobs.Add(path, job);
            // Keep the frontier bounded on large trees by finishing subtrees
            // before expanding another level of a wide directory.
            job.Queued = queue.AddFirst(job);
            return job;
        }

        void StartWorkers()
        {
            int count = Math.Min(visible.Count + queue.Count, maxWorkers - workers);
            for (int i = 0; i < count; i++)
            {
                workers++;
                Task.Run((Action)Work);
            }
        }

        void Work()
        {
            while (true)
            {
                Job job;
                int version;
                lock (gate)
                {
                    var pending = visible.Count > 0 ? visible : queue;
                    if (pending.Count == 0) { workers--; return; }
                    version = generation;
                    job = pending.First.Value;
                    pending.RemoveFirst();
                    job.Queued = null;
                    job.Dirty = job.Retry = false;
                    if (!job.Needed())
                    {
                        Abandon(job);
                        continue;
                    }
                }

                var children = new List<Child>();
                long identity=job.Store==null?0:job.Store.Identity(job.Path);
                FolderSize size = ReadDirectory(job.Path, children, delegate
                {
                    lock (gate)
                    {
                        if (generation != version) return true;
                        if (job.Needed()) return false;
                        Abandon(job);
                        return true;
                    }
                });
                lock (gate)
                {
                    if (version != generation) continue;
                    if (!job.Needed())
                    {
                        Abandon(job);
                        continue;
                    }
                    size.DirectoryId=identity;
                    size.Nodes=1;
                    job.Size = size;
                    foreach (var entry in children)
                    {
                        var path=entry.Path;
                        FolderSize cached;
                        if (cache.TryGet(path, false, job.Monitored, out cached))
                        {
                            job.Size.Include(cached,entry.Hidden);
                        }
                        else
                        {
                            var child = GetJob(path, job.Monitored);
                            if (child.Parent == job) continue;
                            child.Parent = job;
                            child.HiddenInParent=entry.Hidden;
                            job.Remaining++;
                        }
                    }
                    if (job.Remaining == 0) Finish(job);
                    else StartWorkers();
                }
            }
        }

        // Once any child is dropped, an abandoned parent must never be reused
        // by a new request for the same path.
        void Abandon(Job job)
        {
            Job current;
            while (job != null && jobs.TryGetValue(job.Path, out current) && current == job)
            {
                jobs.Remove(job.Path);
                job = job.Parent;
            }
        }

        void Finish(Job job)
        {
            while (job != null)
            {
                Job current;
                if (!jobs.TryGetValue(job.Path, out current) || current != job) return;
                if (job.Retry && job.Needed())
                {
                    job.Queued = visible.AddFirst(job);
                    return;
                }
                jobs.Remove(job.Path);
                if (!job.Dirty) cache.Store(job.Path, job.Size, job.Observers != null);
                if (job.Observers != null)
                    foreach (var observer in job.Observers)
                        if (!observer.Token.IsCancellationRequested) observer.Report(job.Size);
                var parent = job.Parent;
                if (parent == null) return;
                parent.Dirty |= job.Dirty;
                parent.Size.Include(job.Size,job.HiddenInParent);
                if (--parent.Remaining > 0) return;
                job = parent;
            }
        }

        // WIN32_FIND_DATAW. Keep the name inline so the scan allocates strings
        // only for directories, even in folders with hundreds of thousands of files.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        unsafe struct FindData
        {
            internal FileAttributes Attributes;
            internal System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Modified;
            internal uint SizeHigh, SizeLow, Reserved0, Reserved1;
            internal fixed char Name[260];
            internal fixed char AlternateName[14];
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr FindFirstFileExW(string pattern, int infoLevel, out FindData data, int search, IntPtr filter, int flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool FindNextFileW(IntPtr handle, out FindData data);

        [DllImport("kernel32.dll")]
        static extern bool FindClose(IntPtr handle);

        static unsafe FolderSize ReadDirectory(string path, List<Child> children, Func<bool> canceled,
            Action<string,long> file=null,bool includeHidden=true,bool root=false)
        {
            const int BasicInfo = 1, LargeFetch = 2, NoMoreFiles = 18, FileNotFound = 2;
            var size = new FolderSize();
            string prefix=path.TrimEnd('\\')+"\\";
            string pattern = prefix + "*";
            if (!pattern.StartsWith(@"\\?\", StringComparison.Ordinal))
                pattern = pattern.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + pattern.Substring(2) : @"\\?\" + pattern;
            FindData data;
            IntPtr handle = FindFirstFileExW(pattern, BasicInfo, out data, 0, IntPtr.Zero, LargeFetch);
            if (handle == new IntPtr(-1))
            {
                int error=Marshal.GetLastWin32Error();
                size.Incomplete = error != FileNotFound;
                if(size.Incomplete)
                {
                    if(root)throw new IOException(path+"  ·  "+new System.ComponentModel.Win32Exception(error).Message);
                    size.Skipped=size.VisibleSkipped=1;
                }
                return size;
            }
            try
            {
                int count = 0;
                do
                {
                    if ((++count & 511) == 0 && canceled())
                    {
                        size.Incomplete = true;
                        return size;
                    }
                    bool hidden=(data.Attributes & (FileAttributes.System|FileAttributes.Hidden))!=0;
                    bool directory=(data.Attributes & FileAttributes.Directory)!=0;
                    long bytes=((long)data.SizeHigh << 32) | data.SizeLow;
                    if(!directory)size.Bytes+=bytes;
                    if ((data.Attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        size.Skipped++;
                        if(!hidden)size.VisibleSkipped++;
                        continue;
                    }
                    char* name = data.Name;
                    if (!directory)
                    {
                        size.RegularBytes+=bytes;
                        if(!hidden)size.VisibleBytes+=bytes;
                        if(file!=null && (includeHidden || !hidden))file(new string(name),bytes);
                        continue;
                    }
                    if (name[0] == '.' && (name[1] == 0 || (name[1] == '.' && name[2] == 0))) continue;
                    if(includeHidden || !hidden)children.Add(new Child{Path=prefix+new string(name),Hidden=hidden});
                } while (FindNextFileW(handle, out data));
                size.Incomplete = Marshal.GetLastWin32Error() != NoMoreFiles;
                if(size.Incomplete){size.Skipped++;size.VisibleSkipped++;}
            }
            finally { FindClose(handle); }
            return size;
        }
    }
}
