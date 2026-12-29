using System;
using System.IO;
using System.Xml;
using System.Xml.Serialization;

namespace FileHelm
{
    public sealed class PanelSettings
    {
        public string Folder { get; set; }
        public string Query { get; set; }
        public string Type { get; set; }
        public bool Deep { get; set; }
        public bool Ascending { get; set; }
        public int SortColumn { get; set; }
        public double[] ColumnWidths { get; set; }
    }

    public sealed class PreferredProgram
    {
        public string Extension { get; set; }
        public string Key { get; set; }
    }

    public sealed class FileListSettings
    {
        public int IconSize { get; set; }
        public int NameSize { get; set; }
        public int DetailSize { get; set; }
        public int RowSpacing { get; set; }

        public FileListSettings() : this(20, 13, 12, 14) { }

        internal FileListSettings(int icons, int names, int details, int spacing)
        {
            IconSize = icons;
            NameSize = names;
            DetailSize = details;
            RowSpacing = spacing;
        }
    }

    public sealed class PreferredView
    {
        public string Folder { get; set; }
        public int Mode { get; set; }
    }

    public sealed class Visit
    {
        public string Path { get; set; }
        public bool Folder { get; set; }
        public int Count { get; set; }
    }

    public sealed class SessionSettings
    {
        static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FileHelm", "session.xml");
        internal static string SizeDirectory { get { return Path.Combine(Path.GetDirectoryName(SettingsPath),"Cache"); } }
        static readonly string LegacyPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Priecinok", "session.xml");
        static readonly XmlSerializer Serializer = new XmlSerializer(typeof(SessionSettings));

        public PanelSettings Left { get; set; }
        public PanelSettings Right { get; set; }
        public PanelSettings[] LeftTabs { get; set; }
        public PanelSettings[] RightTabs { get; set; }
        public int LeftTab { get; set; }
        public int RightTab { get; set; }
        public bool SinglePane { get; set; }
        public string[] HiddenSections { get; set; }
        public bool NoHistory { get; set; }
        public Visit[] Recent { get; set; }
        public bool SidePreview { get; set; }
        public double PreviewWidth { get; set; }
        public PreferredView[] Views { get; set; }
        public bool CheckUpdates { get; set; }
        public string[] Expanded { get; set; }
        public PreferredProgram[] Programs { get; set; }
        public bool Light { get; set; }
        public bool Glass { get; set; }
        public string Accent { get; set; }
        public string Language { get; set; }
        public string[] Favorites { get; set; }
        public FileListSettings FileList { get; set; }
        public int GlassTransparency { get; set; }
        public bool LightGlass { get; set; }
        public int GlassBlur { get; set; }
        public int GlassTint { get; set; }
        public int GlassPanels { get; set; }

        public SessionSettings()
        {
            GlassTransparency = 65;
            CheckUpdates = true;
            GlassBlur = -1; // Older sessions used clear glass only at maximum transparency.
        }
        public bool ShowHidden { get; set; }
        public bool RightActive { get; set; }
        public bool Maximized { get; set; }
        public double TreeWidth { get; set; }
        public double WindowWidth { get; set; }
        public double WindowHeight { get; set; }

        internal static SessionSettings Read()
        {
            try
            {
                string path = File.Exists(SettingsPath) ? SettingsPath : LegacyPath;
                if (File.Exists(path))
                    using (var reader = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                        return (SessionSettings)Serializer.Deserialize(reader);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidOperationException) { }
            catch (XmlException) { }
            return new SessionSettings();
        }

        internal void Save()
        {
            string staging = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath));
                using (var stream = File.Create(staging)) Serializer.Serialize(stream, this);
                if (File.Exists(SettingsPath)) File.Replace(staging, SettingsPath, null);
                else File.Move(staging, SettingsPath);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally
            {
                try { File.Delete(staging); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
