using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;

namespace FileHelm
{
    internal sealed class TransferClipboard
    {
        const string PreferredEffect = "Preferred DropEffect";
        readonly uint sequence;
        readonly HashSet<string> moved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal readonly string[] Paths;
        internal readonly bool Move;

        [DllImport("user32.dll")]
        static extern uint GetClipboardSequenceNumber();

        TransferClipboard(string[] paths, bool move, uint version)
        {
            Paths = paths;
            Move = move;
            sequence = version;
        }

        internal static DataObject Create(IEnumerable<string> paths, bool move)
        {
            var list = new StringCollection();
            list.AddRange(paths.ToArray());
            var data = new DataObject();
            data.SetFileDropList(list);
            data.SetData(PreferredEffect, new MemoryStream(BitConverter.GetBytes(move ? 2 : 1)), false);
            return data;
        }

        internal static TransferClipboard FromClipboard()
        {
            uint version = GetClipboardSequenceNumber();
            return Read(Clipboard.GetDataObject(), version);
        }

        internal static TransferClipboard Read(IDataObject data, uint version)
        {
            if (data == null || !data.GetDataPresent(DataFormats.FileDrop, false)) return null;
            var files = data.GetData(DataFormats.FileDrop, false) as System.Collections.IEnumerable;
            if (files == null) return null;
            var paths = files.OfType<string>().Where(p => !string.IsNullOrWhiteSpace(p) && Path.IsPathRooted(p))
                .Select(FileOperations.Normalize).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (paths.Length == 0) return null;
            var effect = data.GetData(PreferredEffect, false);
            var stream = effect as MemoryStream;
            var bytes = stream != null ? stream.ToArray() : effect as byte[];
            int flags = bytes != null && bytes.Length >= 4 ? BitConverter.ToInt32(bytes, 0) : effect is int ? (int)effect : 0;
            // Do not infer a cut from a list of multiple allowed actions.
            return new TransferClipboard(paths, (flags & 7) == 2, version);
        }

        internal void Completed(string path) { if (Move) moved.Add(path); }
        internal string[] Remaining { get { return Paths.Where(p => !moved.Contains(p)).ToArray(); } }

        internal void Finish()
        {
            if (moved.Count == 0 || sequence == 0 || sequence != GetClipboardSequenceNumber()) return;
            var pending = Remaining;
            if (pending.Length == 0) Clipboard.Clear();
            else Clipboard.SetDataObject(Create(pending, true), true);
        }
    }
}
