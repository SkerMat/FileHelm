using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FileHelm
{
    // The WPF binding requests icons only when a row is displayed. The two
    // panes share one pending or completed result for each file association.
    public sealed class FileIcon : INotifyPropertyChanged
    {
        const int Capacity = 512;
        static readonly Dictionary<string, FileIcon> Cache = new Dictionary<string, FileIcon>(StringComparer.OrdinalIgnoreCase);
        static readonly Queue<string> Keys = new Queue<string>();
        static readonly BlockingCollection<FileIcon> Requests = new BlockingCollection<FileIcon>();
        static readonly FileIcon Placeholder = new FileIcon();
        readonly Dispatcher dispatcher;
        readonly string extension;
        readonly string filePath;

        static FileIcon()
        {
            var worker = new Thread(LoadIcons) { IsBackground = true, Name = "Ikony súborov" };
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        FileIcon() { }

        FileIcon(string extension, string filePath)
        {
            dispatcher = Dispatcher.CurrentDispatcher;
            this.extension = extension;
            this.filePath = filePath;
        }

        public ImageSource Image { get; private set; }
        public event PropertyChangedEventHandler PropertyChanged;

        internal static FileIcon For(FileRow row)
        {
            if (row.IsDirectory || row.Extension.Length == 0) return Placeholder;
            string path = null;
            string key = row.Extension;
            if ((key == ".exe" || key == ".ico") && !row.FullPath.StartsWith(@"\\", StringComparison.Ordinal))
            {
                path = row.FullPath;
                key = path + "|" + row.Modified.Ticks + "|" + row.Length;
            }
            FileIcon icon;
            if (Cache.TryGetValue(key, out icon)) return icon;
            if (Cache.Count == Capacity) Cache.Remove(Keys.Dequeue());
            icon = new FileIcon(row.Extension, path);
            Cache.Add(key, icon);
            Keys.Enqueue(key);
            Requests.Add(icon);
            return icon;
        }

        static void LoadIcons()
        {
            foreach (var icon in Requests.GetConsumingEnumerable())
            {
                if (icon.dispatcher.HasShutdownStarted) return;
                ImageSource image;
                try
                {
                    image = ShellImage(icon.extension, icon.filePath) ?? TypeBadge(icon.extension);
                }
                catch (Exception error)
                {
                    // A broken icon should leave the row's default glyph in place.
                    if (error is OutOfMemoryException) throw;
                    continue;
                }
                icon.dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    icon.Image = image;
                    var changed = icon.PropertyChanged;
                    if (changed != null) changed(icon, new PropertyChangedEventArgs("Image"));
                }));
            }
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct ShellFileInfo
        {
            internal IntPtr Icon;
            internal int Index;
            internal uint Attributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] internal string DisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] internal string TypeName;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SHGetFileInfo(string path, FileAttributes attributes, out ShellFileInfo info, int size, uint flags);

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr icon);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        static extern int Shell_GetCachedImageIndex(string path, int index, uint flags);

        [DllImport("comctl32.dll")]
        static extern IntPtr ImageList_GetIcon(IntPtr list, int index, uint flags);

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int SHLoadIndirectString(string source, StringBuilder value, int capacity, IntPtr reserved);

        internal static ImageSource ProgramImage(string location, int index)
        {
            // Store apps supply a packaged image resource instead of an executable.
            if (location.StartsWith("@{", StringComparison.Ordinal))
            {
                var path = new StringBuilder(2048);
                if (SHLoadIndirectString(location, path, path.Capacity, IntPtr.Zero) != 0) return null;
                try
                {
                    using (var stream = File.OpenRead(path.ToString()))
                    {
                        var image = new BitmapImage();
                        image.BeginInit();
                        image.CacheOption = BitmapCacheOption.OnLoad;
                        image.StreamSource = stream;
                        image.DecodePixelWidth = 64;
                        image.EndInit();
                        image.Freeze();
                        return image;
                    }
                }
                catch (IOException) { return null; }
                catch (UnauthorizedAccessException) { return null; }
                catch (NotSupportedException) { return null; }
                catch (FormatException) { return null; }
            }
            int cached = Shell_GetCachedImageIndex(location, index, 0);
            if (cached < 0) return null;
            const uint SystemIconIndex = 0x4000, UseFileAttributes = 0x10;
            ShellFileInfo info;
            var list = SHGetFileInfo("file", FileAttributes.Normal, out info, Marshal.SizeOf(typeof(ShellFileInfo)),
                SystemIconIndex | UseFileAttributes);
            return list == IntPtr.Zero ? null : FromIcon(ImageList_GetIcon(list, cached, 1));
        }

        internal static ImageSource ShellImage(string extension, string filePath)
        {
            const uint IconFlag = 0x100;
            const uint UseFileAttributes = 0x10;
            ShellFileInfo info;
            uint flags = IconFlag;
            if (filePath == null) flags |= UseFileAttributes;
            var result = SHGetFileInfo(filePath ?? "file" + extension, FileAttributes.Normal,
                out info, Marshal.SizeOf(typeof(ShellFileInfo)), flags);
            // Index zero is the blank document in the system image list.
            if (result != IntPtr.Zero && info.Index != 0) return FromIcon(info.Icon);
            if (info.Icon != IntPtr.Zero) DestroyIcon(info.Icon);
            return null;
        }

        static ImageSource FromIcon(IntPtr icon)
        {
            if (icon == IntPtr.Zero) return null;
            try
            {
                var source = Imaging.CreateBitmapSourceFromHIcon(icon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                source.Freeze();
                return source;
            }
            finally { DestroyIcon(icon); }
        }

        static ImageSource TypeBadge(string extension)
        {
            string label = extension.Substring(1).ToUpperInvariant();
            string color = "#435B80";
            switch (extension)
            {
                case ".cs": label = "C#"; color = "#6944A0"; break;
                case ".xaml": label = "<>"; color = "#16649C"; break;
                case ".ps1": label = ">_"; color = "#165CA6"; break;
                case ".md": color = "#236486"; break;
                case ".manifest": case ".xml": label = "</>"; color = "#974B26"; break;
                case ".json": label = "{}"; color = "#80582C"; break;
                case ".exe": color = "#2258AB"; break;
                case ".pdf": color = "#B9383B"; break;
                case ".zip": case ".rar": case ".7z": color = "#7544A0"; break;
            }
            if (label.Length > 3) label = label.Substring(0, char.IsHighSurrogate(label[2]) ? 2 : 3);
            var fill = (Brush)new BrushConverter().ConvertFromString(color);
            var drawing = new DrawingGroup();
            using (var context = drawing.Open())
            {
                context.DrawGeometry(Brushes.AliceBlue, new Pen(Brushes.LightSlateGray, .8),
                    Geometry.Parse("M3,1 H13 L18,6 V19 H3 Z"));
                context.DrawGeometry(Brushes.LightSteelBlue, null, Geometry.Parse("M13,1 V6 H18 Z"));
                context.DrawRoundedRectangle(fill, null, new Rect(0, 7, 20, 12), 2, 2);
                var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    new Typeface("Segoe UI Bold"), label.Length == 3 ? 7 : 9, Brushes.White, 1);
                context.DrawText(text, new Point((20 - text.Width) / 2, 13 - text.Height / 2));
            }
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }
}
