using System;
using System.Collections.Generic;

namespace FileHelm
{
    // Access is serialized by FolderSizes. Keep totals shown in a pane separate
    // from intermediate totals so a large scan cannot evict other drives' rows.
    internal sealed class FolderSizeCache
    {
        sealed class Entry
        {
            internal string Path;
            internal Entry Parent;
            internal HashSet<Entry> Children;
            internal LinkedListNode<Entry> Position;
            internal FolderSize Size;
            internal int Created;
        }

        const int DisplayLimit = 16384;
        const int SubtreeLimit = 65536;
        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
        readonly LinkedList<Entry> displayed = new LinkedList<Entry>();
        readonly LinkedList<Entry> subtrees = new LinkedList<Entry>();

        internal static string ParentPath(string path)
        {
            int slash = path.LastIndexOf('\\');
            if (slash < 0) return null;
            if (slash == 2 && path[1] == ':') return path.Length == 3 ? null : path.Substring(0, 3);
            return slash < 2 ? null : path.Substring(0, slash);
        }

        Entry GetOrCreate(string path)
        {
            Entry entry;
            if (entries.TryGetValue(path, out entry)) return entry;
            entry = new Entry { Path = path };
            entries.Add(path, entry);
            var child = entry;
            for (string parentPath = ParentPath(path); parentPath != null; parentPath = ParentPath(parentPath))
            {
                Entry parent;
                bool found = entries.TryGetValue(parentPath, out parent);
                if (!found)
                {
                    parent = new Entry { Path = parentPath };
                    entries.Add(parentPath, parent);
                }
                child.Parent = parent;
                if (parent.Children == null) parent.Children = new HashSet<Entry>();
                parent.Children.Add(child);
                if (found) break;
                child = parent;
            }
            return entry;
        }

        internal bool TryGet(string path, bool visible, bool monitored, out FolderSize size)
        {
            size = new FolderSize();
            Entry entry;
            if (!entries.TryGetValue(path, out entry) || entry.Position == null) return false;
            if (!monitored && unchecked((uint)(Environment.TickCount - entry.Created)) >= 60000) return false;
            size = entry.Size;
            Touch(entry, visible);
            return true;
        }

        internal void Store(string path, FolderSize size, bool visible)
        {
            Entry entry = GetOrCreate(path);
            entry.Size = size;
            entry.Created = Environment.TickCount;
            Touch(entry, visible);
        }

        void Touch(Entry entry, bool visible)
        {
            if (entry.Position == null) entry.Position = new LinkedListNode<Entry>(entry);
            else
            {
                var previous = entry.Position.List;
                visible |= previous == displayed;
                previous.Remove(entry.Position);
            }
            var list = visible ? displayed : subtrees;
            list.AddFirst(entry.Position);
            if (list.Count > (visible ? DisplayLimit : SubtreeLimit)) RemoveTotal(list.Last.Value);
        }

        void RemoveTotal(Entry entry)
        {
            if (entry.Position != null)
            {
                entry.Position.List.Remove(entry.Position);
                entry.Position = null;
            }
            while (entry != null && entry.Position == null && (entry.Children == null || entry.Children.Count == 0))
            {
                entries.Remove(entry.Path);
                if (entry.Parent != null) entry.Parent.Children.Remove(entry);
                entry = entry.Parent;
            }
        }

        internal void Invalidate(string path, bool subtree)
        {
            Entry entry;
            if (!entries.TryGetValue(path, out entry)) return;
            if (subtree && entry.Children != null)
            {
                var pending = new Stack<Entry>(entry.Children);
                while (pending.Count > 0)
                {
                    var child = pending.Pop();
                    if (child.Children != null)
                        foreach (var nested in child.Children) pending.Push(nested);
                    if (child.Position != null) child.Position.List.Remove(child.Position);
                    entries.Remove(child.Path);
                }
                entry.Children.Clear();
            }
            RemoveTotal(entry);
        }

        internal void Clear()
        {
            displayed.Clear();
            subtrees.Clear();
            entries.Clear();
        }
    }
}
