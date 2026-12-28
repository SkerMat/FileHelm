using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Media;

namespace FileHelm
{
    // Keep the shell handler for Store apps and programs with custom launch arguments.
    internal sealed class OpenWithProgram
    {
        IAssocHandler handler;
        string executable;
        public string Key { get; private set; }
        public string Name { get; private set; }
        public ImageSource Icon { get; private set; }
        public bool IsPreferred { get; internal set; }
        public bool SystemDefault { get { return Key == null; } }

        internal static OpenWithProgram WindowsDefault(string extension)
        {
            var name = new StringBuilder(512);
            int length = name.Capacity;
            const int FriendlyAppName = 4;
            bool known = extension.Length > 0 && AssocQueryString(0, FriendlyAppName, extension, null, name, ref length) == 0;
            return new OpenWithProgram {
                Name = known ? name.ToString() : I18n.T("Predvolená aplikácia Windowsu"),
                Icon = FileIcon.ShellImage(extension, null)
            };
        }

        internal static OpenWithProgram FromExecutable(string path)
        {
            if (!Path.IsPathRooted(path) || !string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)
                || !File.Exists(path)) throw new FileNotFoundException(I18n.T("Vyberte existujúci program s príponou .exe."));
            return new OpenWithProgram {
                Key = "exe:" + path, Name = Path.GetFileName(path), Icon = FileIcon.ShellImage(".exe", path), executable = path
            };
        }

        static IEnumerable<OpenWithProgram> Registered(string extension)
        {
            IEnumAssocHandlers handlers;
            if (extension.Length == 0 || SHAssocEnumHandlers(extension, 0, out handlers) != 0 || handlers == null) yield break;
            IAssocHandler app;
            int count;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            while (handlers.Next(1, out app, out count) == 0 && count == 1 && app != null)
            {
                string path, label;
                if (app.GetName(out path) != 0 || string.IsNullOrWhiteSpace(path) || !seen.Add(path)) continue;
                if (app.GetUIName(out label) != 0 || string.IsNullOrWhiteSpace(label)) label = Path.GetFileName(path);
                yield return new OpenWithProgram { Key = "app:" + path, Name = label, handler = app };
            }
        }

        internal static IEnumerable<OpenWithProgram> Choices(string extension, string preferred)
        {
            yield return WindowsDefault(extension);
            if (preferred != null && preferred.StartsWith("exe:", StringComparison.Ordinal) && File.Exists(preferred.Substring(4)))
                yield return FromExecutable(preferred.Substring(4));
            foreach (var program in Registered(extension).OrderByDescending(p => p.handler.IsRecommended() == 0))
            {
                string location;
                int index;
                if (program.handler.GetIconLocation(out location, out index) == 0 && !string.IsNullOrEmpty(location))
                    program.Icon = FileIcon.ProgramImage(location, index);
                yield return program;
            }
        }

        internal static OpenWithProgram Find(string extension, string key)
        {
            if (key.StartsWith("exe:", StringComparison.Ordinal)) return FromExecutable(key.Substring(4));
            var app = Registered(extension).FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase));
            if (app == null) throw new FileNotFoundException(I18n.T("Uložená aplikácia už nie je dostupná."));
            return app;
        }

        internal void Open(string path)
        {
            if (handler == null)
            {
                var start = executable == null
                    ? new ProcessStartInfo(path) { UseShellExecute = true }
                    : new ProcessStartInfo(executable, "\"" + path + "\"") { UseShellExecute = false };
                Process.Start(start);
                return;
            }
            Guid itemId = typeof(IShellItem).GUID, dataId = typeof(IDataObject).GUID;
            Guid dataHandler = new Guid("B8C0BD9F-ED24-455C-83E6-D5390C4FE8C4");
            IShellItem item;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref itemId, out item);
            IDataObject data;
            item.BindToHandler(IntPtr.Zero, ref dataHandler, ref dataId, out data);
            handler.Invoke(data);
        }

        [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
        static extern int AssocQueryString(int flags, int kind, string extension, string verb, StringBuilder name, ref int length);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int SHAssocEnumHandlers(string extension, int filter, out IEnumAssocHandlers handlers);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid iid, out IShellItem item);

        [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem
        {
            void BindToHandler(IntPtr context, ref Guid handler, ref Guid iid, out IDataObject data);
        }

        [ComImport, Guid("973810AE-9599-4B88-9E4D-6EE98C9552DA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumAssocHandlers
        {
            [PreserveSig] int Next(int requested, out IAssocHandler handler, out int fetched);
        }

        [ComImport, Guid("F04061AC-1659-4A3F-A954-775AA57FC083"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAssocHandler
        {
            [PreserveSig] int GetName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            [PreserveSig] int GetUIName([MarshalAs(UnmanagedType.LPWStr)] out string name);
            [PreserveSig] int GetIconLocation([MarshalAs(UnmanagedType.LPWStr)] out string path, out int index);
            [PreserveSig] int IsRecommended();
            void MakeDefault([MarshalAs(UnmanagedType.LPWStr)] string description);
            void Invoke(IDataObject data);
        }
    }
}
