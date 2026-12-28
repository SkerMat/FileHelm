using Microsoft.Win32;
using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;

namespace FileHelm
{
    // Only the default verb for physical directories. Leave Folder, Drive,
    // shell namespace objects and Explorer's own open command alone.
    internal static class FolderHandler
    {
        const string Shell = @"Software\Classes\Directory\shell";
        const string Verb = "FileHelm.OpenFolder";
        const string Owner = "FileHelm.Owner";

        [DllImport("shell32.dll")]
        static extern void SHChangeNotify(int id, uint flags, IntPtr first, IntPtr second);

        internal static bool Enabled
        {
            get
            {
                using (var key = Registry.CurrentUser.OpenSubKey(Shell))
                    return key != null && IsOurs(key);
            }
        }

        static bool IsOurs(RegistryKey key)
        {
            return string.Equals(key.GetValue("") as string, Verb, StringComparison.OrdinalIgnoreCase);
        }

        internal static void Set(bool enabled)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Shell))
                Configure(key, Assembly.GetExecutingAssembly().Location, enabled);
            SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
        }

        internal static void Configure(RegistryKey shell, string executable, bool enabled)
        {
            string command = "\"" + executable + "\" \"%1\"";
            bool current = IsOurs(shell);
            using (var existing = shell.OpenSubKey(Verb))
            {
                if (existing != null && !string.Equals(existing.GetValue(Owner) as string, executable, StringComparison.OrdinalIgnoreCase))
                    throw new IOException(I18n.T("Príkaz už používa iná inštalácia."));
                if (existing == null && current) throw new IOException(I18n.T("Chýba pôvodné nastavenie priečinkov."));
            }
            if (enabled)
            {
                if (current) return;
                object previous = shell.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (previous != null && !(previous is string)) throw new IOException(I18n.T("Neznámy formát nastavenia."));
                using (var verb = shell.CreateSubKey(Verb))
                {
                    verb.SetValue(Owner, executable);
                    verb.SetValue("HadPrevious", previous != null ? 1 : 0);
                    if (previous != null)
                    {
                        verb.SetValue("Previous", previous);
                        verb.SetValue("PreviousKind", (int)shell.GetValueKind(""));
                    }
                    verb.SetValue("", "FileHelm");
                    verb.SetValue("Icon", "\"" + executable + "\",0");
                    verb.SetValue("MultiSelectModel", "Single");
                    using (var action = verb.CreateSubKey("command")) action.SetValue("", command);
                }
                // Switch only once the command and restore information are complete.
                shell.SetValue("", Verb);
                return;
            }
            using (var verb = shell.OpenSubKey(Verb))
            {
                if (verb == null) return;
                if (current)
                {
                    if (object.Equals(verb.GetValue("HadPrevious"), 0)) shell.DeleteValue("");
                    else if (verb.GetValue("Previous") is string && verb.GetValue("PreviousKind") is int)
                        shell.SetValue("", verb.GetValue("Previous"), (RegistryValueKind)(int)verb.GetValue("PreviousKind"));
                    else throw new IOException(I18n.T("Chýba pôvodné nastavenie priečinkov."));
                }
            }
            shell.DeleteSubKeyTree(Verb, false);
        }
    }
}
