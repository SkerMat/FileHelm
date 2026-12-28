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
        internal long Bytes;
        internal bool Incomplete;
    }

    // Both panes share scans. Each job lists just one directory and then waits
    // for child totals without occupying a worker or an open directory handle.
    internal sealed class FolderSizes : IDisposable
    {
        sealed class Job
        {
            internal string Path;
            internal Job Parent;
            internal List<Observer> Observers;
            internal int Remaining;
            internal FolderSize Size;
            internal bool Dirty;
            internal bool Retry;
            internal bool Monitored;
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
            internal FileRow Row;
            internal Action<FileRow, FolderSize> Report;
        }

        readonly object gate = new object();
        readonly Dictionary<string, Job> jobs = new Dictionary<string, Job>(StringComparer.OrdinalIgnoreCase);
        readonly FolderSizeCache cache = new FolderSizeCache();
        readonly Dictionary<string, FileSystemWatcher> watchers = new Dictionary<string, FileSystemWatcher>(StringComparer.OrdinalIgnoreCase);
        readonly LinkedList<Job> queue = new LinkedList<Job>();
        readonly LinkedList<Job> visible = new LinkedList<Job>();
        readonly int maxWorkers = Math.Min(12, Math.Max(2, Environment.ProcessorCount));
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
                }
            }
        }

        void Watch(string folder)
        {
            string root = Path.GetPathRoot(folder);
            lock (gate)
                if (disposed || watchers.ContainsKey(root)) return;

            FileSystemWatcher watcher = null;
            try
            {
                watcher = new FileSystemWatcher(root)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size,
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
                    watchers.Add(root, watcher);
                    watcher = null;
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
                foreach (var job in jobs.Values)
                    if (job.Path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) job.Dirty = true;
                if (args.GetException() is InternalBufferOverflowException) return;
                watchers.Remove(root);
            }
            watcher.Dispose();
        }

        internal void Invalidate(string path, bool subtree)
        {
            lock (gate)
            {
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
            lock (gate)
            {
                disposed = true;
                active = new List<FileSystemWatcher>(watchers.Values);
                watchers.Clear();
                Clear();
            }
            foreach (var watcher in active) watcher.Dispose();
        }

        internal void Clear()
        {
            lock (gate)
            {
                generation++;
                cache.Clear();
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
                    FolderSize size;
                    if (cache.TryGet(row.FullPath, true, monitored, out size))
                    {
                        report(row, size);
                        continue;
                    }
                    var job = GetJob(row.FullPath, monitored);
                    if (job.Queued != null)
                    {
                        job.Queued.List.Remove(job.Queued);
                        visible.AddFirst(job.Queued);
                    }
                    if (job.Observers == null) job.Observers = new List<Observer>();
                    job.Observers.Add(new Observer { Row = row, Token = token, Report = report });
                }
                StartWorkers();
            }
        }

        Job GetJob(string path, bool monitored)
        {
            Job job;
            if (jobs.TryGetValue(path, out job))
            {
                if (job.Dirty) job.Retry = true;
                return job;
            }
            job = new Job { Path = path, Monitored = monitored };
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

                var children = new List<string>();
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
                    job.Size = size;
                    foreach (var path in children)
                    {
                        FolderSize cached;
                        if (cache.TryGet(path, false, job.Monitored, out cached))
                        {
                            job.Size.Bytes += cached.Bytes;
                            job.Size.Incomplete |= cached.Incomplete;
                        }
                        else
                        {
                            var child = GetJob(path, job.Monitored);
                            if (child.Parent == job) continue;
                            child.Parent = job;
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
                        if (!observer.Token.IsCancellationRequested) observer.Report(observer.Row, job.Size);
                var parent = job.Parent;
                if (parent == null) return;
                parent.Dirty |= job.Dirty;
                parent.Size.Bytes += job.Size.Bytes;
                parent.Size.Incomplete |= job.Size.Incomplete;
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

        static unsafe FolderSize ReadDirectory(string path, List<string> children, Func<bool> canceled)
        {
            const int BasicInfo = 1, LargeFetch = 2, NoMoreFiles = 18, FileNotFound = 2;
            var size = new FolderSize();
            string pattern = path + @"\*";
            if (!pattern.StartsWith(@"\\?\", StringComparison.Ordinal))
                pattern = pattern.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + pattern.Substring(2) : @"\\?\" + pattern;
            FindData data;
            IntPtr handle = FindFirstFileExW(pattern, BasicInfo, out data, 0, IntPtr.Zero, LargeFetch);
            if (handle == new IntPtr(-1))
            {
                size.Incomplete = Marshal.GetLastWin32Error() != FileNotFound;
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
                    if ((data.Attributes & FileAttributes.Directory) == 0)
                    {
                        size.Bytes += ((long)data.SizeHigh << 32) | data.SizeLow;
                        continue;
                    }
                    if ((data.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    char* name = data.Name;
                    if (name[0] == '.' && (name[1] == 0 || (name[1] == '.' && name[2] == 0))) continue;
                    children.Add(path + "\\" + new string(name));
                } while (FindNextFileW(handle, out data));
                size.Incomplete = Marshal.GetLastWin32Error() != NoMoreFiles;
            }
            finally { FindClose(handle); }
            return size;
        }
    }
}
