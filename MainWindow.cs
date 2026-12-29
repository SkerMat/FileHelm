using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;

[assembly: AssemblyTitle("FileHelm")]
[assembly: AssemblyProduct("FileHelm")]
[assembly: AssemblyVersion("1.3.1.0")]
[assembly: AssemblyFileVersion("1.3.1.0")]
[assembly: AssemblyInformationalVersion("1.3.1")]
[assembly: AssemblyDescription("Dvojpanelový správca súborov")]

namespace FileHelm
{
    internal sealed partial class Explorer
    {
        readonly Window window;
        readonly FolderSizes folderSizes = new FolderSizes();
        readonly Dictionary<string, string> programs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        readonly Pane left, right;
        readonly TreeView tree;
        readonly TextBlock status;
        readonly Button copy, move, rename, delete, zip, extract, newFolder, hiddenButton, themeButton, viewButton;
        readonly HashSet<string> expanded;
        readonly ColumnDefinition treeWidth;
        readonly Dictionary<string, Brush> darkPalette = new Dictionary<string, Brush>();
        static readonly Dictionary<string, string> LightPalette = new Dictionary<string, string>
        {
            { "Canvas", "#E9EEF4" },
            { "Surface", "#FFFFFF" },
            { "Inset", "#F3F6FB" },
            { "Line", "#CAD4E1" },
            { "Text", "#18263A" },
            { "Muted", "#52637A" },
            { "Accent", "#006F63" },
            { "Hover", "#E4ECF6" },
            { "Selected", "#D7E8FC" },
            { "Danger", "#A22336" },
            { "MenuSurface", "#FFFFFF" },
            { "MenuLine", "#C4CFDD" },
            { "MenuDividerLine", "#D9E1EA" },
            { "MenuHover", "#E0EDF9" },
            { "ButtonHover", "#E3EDF9" },
            { "SelectionFill", "#A9CBF4" },
            { "ScrollThumb", "#A1B3C9" },
            { "TableHeader", "#EAF0F7" },
            { "StripedRow", "#F5F8FC" },
            { "BadgeFill", "#DBF1EC" },
            { "BadgeLine", "#9AC7BC" },
            { "EmptyFill", "#E6EFF7" },
            { "Wordmark", "#18263A" },
            { "Footer", "#E6EDF6" },
            { "ActiveLine", "#51988F" },
            { "FolderTint", "#875003" },
            { "FileTint", "#506781" },
        };
        enum Theme { Dark, Light, Glass }
        Theme theme;
        sealed class AccentChoice
        {
            public readonly string Id, Name;
            public readonly Color Dark, Light, Glass;
            public AccentChoice(string id, string name, string dark, string light, string glass)
            {
                Id = id;
                Name = name;
                Dark = (Color)ColorConverter.ConvertFromString(dark);
                Light = (Color)ColorConverter.ConvertFromString(light);
                Glass = (Color)ColorConverter.ConvertFromString(glass);
            }
        }
        static readonly AccentChoice[] Accents =
        {
            new AccentChoice("teal", "Tyrkysová", "#7CE2CE", "#006F63", "#9EFFF0"),
            new AccentChoice("blue", "Modrá", "#74B9FF", "#125CA9", "#99CEFF"),
            new AccentChoice("green", "Zelená", "#84DB8A", "#216D36", "#A1F4A8"),
            new AccentChoice("red", "Červená", "#FF7676", "#A82434", "#FF9999"),
            new AccentChoice("purple", "Fialová", "#BEA1FF", "#6741AC", "#D5BBFF"),
            new AccentChoice("orange", "Oranžová", "#FFB65C", "#924908", "#FFCB81")
        };
        AccentChoice accent;
        readonly Grid themePanel, viewPanel;
        readonly Slider iconSize, nameSize, detailSize, rowSpacing;
        readonly Dictionary<RadioButton, FileListSettings> viewPresets = new Dictionary<RadioButton, FileListSettings>();
        bool updatingView;
        readonly Slider glassLevel, tintLevel, panelLevel;
        readonly RadioButton glassLight, glassDark;
        readonly RadioButton[] blurChoices;
        BlurMode blurMode;
        bool resettingGlass;
        bool LightAppearance { get { return theme == Theme.Light || (theme == Theme.Glass && glassLight.IsChecked == true); } }
        readonly RadioButton darkTile, lightTile, glassTile;
        readonly SolidColorBrush glassTint = new SolidColorBrush(Color.FromRgb(8, 17, 33));
        readonly SolidColorBrush glassLayers = new SolidColorBrush();
        GlassBackdrop backdrop;
        bool glassAvailable;
        Pane active;
        bool showHidden, working, closing, rebuildingTree;
        int treeGeneration;

        [STAThread]
        static void Main(string[] args)
        {
            EnableLongPaths();
            try
            {
                var app = new Application();
                var explorer = new Explorer(args);
                explorer.window.ContentRendered += delegate { explorer.StartUpdateCheck(); };
                app.Run(explorer.window);
            }
            catch (Exception error)
            {
                MessageBox.Show(error.GetBaseException().Message, "FileHelm", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        internal static void EnableLongPaths()
        {
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false);
            AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
        }

        Explorer(string[] args) : this(args, SessionSettings.Read()) { }

        Explorer(string[] args, SessionSettings session)
        {
            I18n.Select(session.Language);
            folderSizes.UseStorage(SessionSettings.SizeDirectory);
            foreach (var path in session.Favorites ?? new string[0])
                if (!string.IsNullOrWhiteSpace(path) && !favorites.Contains(path, StringComparer.OrdinalIgnoreCase))
                    favorites.Add(path);
            foreach (var program in session.Programs ?? new PreferredProgram[0])
                if (program != null && !string.IsNullOrEmpty(program.Extension) && !string.IsNullOrEmpty(program.Key))
                    programs[program.Extension] = program.Key;
            showHidden = session.ShowHidden;
            expanded = new HashSet<string>(session.Expanded ?? new string[0], StringComparer.OrdinalIgnoreCase);
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("FileHelm.MainWindow.xaml"))
                window = I18n.LoadWindow(stream);
            foreach (var color in LightPalette.Keys) darkPalette.Add(color, Brush(color));
            treeWidth = (ColumnDefinition)window.FindName("TreeWidth");
            if (session.TreeWidth >= treeWidth.MinWidth && session.TreeWidth <= treeWidth.MaxWidth)
                treeWidth.Width = new GridLength(session.TreeWidth);
            if (session.WindowWidth >= window.MinWidth && session.WindowWidth <= SystemParameters.VirtualScreenWidth)
                window.Width = session.WindowWidth;
            if (session.WindowHeight >= window.MinHeight && session.WindowHeight <= SystemParameters.VirtualScreenHeight)
                window.Height = session.WindowHeight;
            if (session.Maximized) window.WindowState = WindowState.Maximized;
            window.Language = XmlLanguage.GetLanguage(I18n.Culture.Name);
            window.SourceInitialized += delegate
            {
                backdrop = new GlassBackdrop(window);
                ConfigureTitleBar();
                UpdateBackdrop();
                HwndSource.FromHwnd(new WindowInteropHelper(window).Handle).AddHook(WindowMessage);
            };
            window.PreviewKeyDown += Shortcuts;
            window.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e)
            {
                if (working) { e.Cancel = true; Status(I18n.T("Počkajte na dokončenie operácie.")); return; }
                if (!changingLanguage) CaptureSession().Save();
            };
            window.Closed += delegate { closing = true; RefreshPreview(); left.Stop(); right.Stop(); folderSizes.Dispose(); };

            var toolbar = Find<StackPanel>("Toolbar");
            var commands = Find<StackPanel>("Commands");
            zip = AddButton(toolbar, "ZipIcon", I18n.T("Komprimovať"), null, Compress);
            extract = AddButton(toolbar, "ExtractIcon", I18n.T("Rozbaliť"), null, Extract);
            extract.ToolTip = I18n.T("Rozbaliť archívy ZIP, RAR a 7z");
            hiddenButton = AddButton(toolbar, "EyeIcon", I18n.T("Skryté"), null, ToggleHidden);
            hiddenButton.ToolTip = I18n.T("Zobraziť skryté a systémové položky (Ctrl + H)");
            viewButton = AddButton(toolbar, "ListIcon", I18n.T("Zobrazenie"), null, ToggleViewPanel);
            viewButton.ToolTip = I18n.T("Rozloženie")+"  ·  "+I18n.T("Zobrazenie súborov");
            viewPanel = Find<Grid>("ViewPanel");
            iconSize = Find<Slider>("IconSize");
            nameSize = Find<Slider>("NameSize");
            detailSize = Find<Slider>("DetailSize");
            rowSpacing = Find<Slider>("RowSpacing");
            themeButton = AddButton(toolbar, "MoonIcon", I18n.T("Téma"), null, ToggleThemePanel);
            SetupPreferences(toolbar);
            themePanel = Find<Grid>("ThemePanel");
            WindowChrome.SetIsHitTestVisibleInChrome(toolbar, true);
            WindowChrome.SetIsHitTestVisibleInChrome(Find<StackPanel>("CaptionCommands"), true);
            Find<Button>("MinimizeWindow").Click += delegate { SystemCommands.MinimizeWindow(window); };
            Find<Button>("MaximizeWindow").Click += delegate
            {
                if (window.WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(window);
                else SystemCommands.MaximizeWindow(window);
            };
            Find<Button>("CloseWindow").Click += delegate { window.Close(); };
            window.StateChanged += delegate { UpdateCaptionLayout(); };
            glassLevel = Find<Slider>("GlassLevel");
            tintLevel = Find<Slider>("GlassTint");
            panelLevel = Find<Slider>("GlassPanels");
            glassLight = Find<RadioButton>("GlassLight");
            glassDark = Find<RadioButton>("GlassDark");
            blurChoices = new[] { Find<RadioButton>("BlurNone"), Find<RadioButton>("BlurSoft"), Find<RadioButton>("BlurFrosted") };
            glassLevel.Value = session.GlassTransparency;
            tintLevel.Value = session.GlassTint;
            panelLevel.Value = session.GlassPanels;
            (session.LightGlass ? glassLight : glassDark).IsChecked = true;
            blurMode = Enum.IsDefined(typeof(BlurMode), session.GlassBlur) ? (BlurMode)session.GlassBlur
                : glassLevel.Value == glassLevel.Maximum ? BlurMode.None : BlurMode.Frosted;
            blurChoices[(int)blurMode].IsChecked = true;
            foreach (var slider in new[] { glassLevel, tintLevel, panelLevel })
                slider.ValueChanged += delegate { if (!resettingGlass) UpdateTransparency(); };
            foreach (var option in new[] { glassLight, glassDark })
                option.Checked += delegate { if (!resettingGlass) { ApplyPalette(); UpdateBackdrop(); } };
            foreach (var option in blurChoices)
                option.Checked += delegate
                {
                    blurMode = (BlurMode)Array.IndexOf(blurChoices, option);
                    if (!resettingGlass) UpdateBackdrop();
                };
            Find<Button>("ResetGlass").Click += delegate
            {
                resettingGlass = true;
                try
                {
                    glassDark.IsChecked = true;
                    glassLevel.Value = 65;
                    tintLevel.Value = panelLevel.Value = 0;
                    blurChoices[(int)BlurMode.Frosted].IsChecked = true;
                }
                finally { resettingGlass = false; }
                ApplyPalette();
                UpdateBackdrop();
            };
            darkTile = Find<RadioButton>("DarkTile");
            lightTile = Find<RadioButton>("LightTile");
            glassTile = Find<RadioButton>("GlassTile");
            darkTile.Click += delegate { ApplyTheme(Theme.Dark); };
            lightTile.Click += delegate { ApplyTheme(Theme.Light); };
            glassTile.Click += delegate { ApplyTheme(Theme.Glass); };
            SetupAccents(session.Accent);
            window.PreviewMouseDown += delegate
            {
                if (!preferences.IsMouseOver && !settingsButton.IsMouseOver) preferences.Visibility = Visibility.Collapsed;
                if (!themePanel.IsMouseOver && !themeButton.IsMouseOver) themePanel.Visibility = Visibility.Collapsed;
                if (!viewPanel.IsMouseOver && !viewButton.IsMouseOver) viewPanel.Visibility = Visibility.Collapsed;
            };
            window.Deactivated += delegate { preferences.Visibility = themePanel.Visibility = viewPanel.Visibility = Visibility.Collapsed; };
            ApplyTheme(session.Glass ? Theme.Glass : session.Light ? Theme.Light : Theme.Dark);
            UpdateHiddenButton();
            switchPanel = AddButton(commands, "SwapIcon", null, null, SwitchPane);
            switchPanel.ToolTip = I18n.T("Prepnúť aktívny panel (Ctrl + Tab)");
            AutomationProperties.SetName(switchPanel, I18n.T("Prepnúť aktívny panel"));
            rename = AddButton(commands, null, I18n.T("Premenovať"), "F2", Rename);
            copy = AddButton(commands, "CopyIcon", I18n.T("Kopírovať"), "F5", delegate { Transfer(false); });
            move = AddButton(commands, "MoveIcon", I18n.T("Presunúť"), "F6", delegate { Transfer(true); });
            newFolder = AddButton(commands, "NewIcon", I18n.T("Nový priečinok"), "F7", CreateFolder);
            delete = AddButton(commands, "TrashIcon", I18n.T("Do Koša"), "Del", Delete);
            delete.SetResourceReference(Control.ForegroundProperty, "Danger");
            permanent = AddButton(commands, "EraseIcon", I18n.T("Trvalo vymazať"), "Shift+Del", DeletePermanently);
            permanent.ToolTip = I18n.T("Trvalo vymazať bez použitia Koša");
            permanent.SetResourceReference(Control.ForegroundProperty, "Danger");

            var undoButton=AddButton(commands,"BackIcon",null,null,()=>Replay(false));
            var redoButton=AddButton(commands,"ForwardIcon",null,null,()=>Replay(true));
            undoButton.ToolTip=I18n.T("Vrátiť späť")+"  Ctrl+Z";
            redoButton.ToolTip=I18n.T("Znova")+"  Ctrl+Y";
            tree = Find<TreeView>("Tree");
            status = Find<TextBlock>("Status");
            left = new Pane(this, Find<ContentPresenter>("LeftHost"), I18n.T("Ľavý panel"));
            right = new Pane(this, Find<ContentPresenter>("RightHost"), I18n.T("Pravý panel"));
            viewPresets.Add(Find<RadioButton>("CompactView"), new FileListSettings(14, 11, 10, 4));
            viewPresets.Add(Find<RadioButton>("DefaultView"), new FileListSettings());
            viewPresets.Add(Find<RadioButton>("LargeView"), new FileListSettings(28, 16, 15, 12));
            foreach (var preset in viewPresets)
                preset.Key.Checked += delegate { if (!updatingView) ApplyFileView(preset.Value); };
            foreach (var slider in new[] { iconSize, nameSize, detailSize, rowSpacing })
                slider.ValueChanged += delegate { if (!updatingView) ApplyFileView(CurrentFileView()); };
            ApplyFileView(session.FileList ?? new FileListSettings());
            Activate(session.RightActive ? right : left);
            SetupUpdates(session);
            SetupTransferBar();
            Find<ToggleButton>("SinglePane").Click += delegate { SetSinglePane(!singlePane); };

            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            AddQuickLink("HomeIcon", I18n.T("Domov"), home);
            AddQuickLink("DesktopIcon", I18n.T("Pracovná plocha"), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
            AddQuickLink("FileIcon", I18n.T("Dokumenty"), documents);
            AddQuickLink("DownloadIcon", I18n.T("Stiahnuté súbory"), Downloads(home));
            AddQuickLink("PictureIcon", I18n.T("Obrázky"), Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            SetupTools(session);
            SetupLayout(session);
            RenderFavorites();
            tree.SelectedItemChanged += delegate
            {
                var node = tree.SelectedItem as TreeViewItem;
                if (!rebuildingTree && node != null && node.Tag is string) active.Go((string)node.Tag);
            };
            PopulateTree();

            window.Loaded += delegate
            {
                left.RestoreTabs(session.LeftTabs, session.LeftTab);
                right.RestoreTabs(session.RightTabs, session.RightTab);
                left.Restore(args.Length > 0 ? args[0] : null, session.Left, Directory.Exists(home) ? home : Environment.CurrentDirectory);
                right.Restore(args.Length > 1 ? args[1] : null, session.Right, Directory.Exists(documents) ? documents : Environment.CurrentDirectory);
                if (args.Length != 0) Activate(left);
                SetSinglePane(session.SinglePane);
                active.Files.Focus();
            };
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        void DarkCaption(Window target)
        {
            var handle = new WindowInteropHelper(target).Handle;
            if (handle == IntPtr.Zero) return;
            int enabled = LightAppearance ? 0 : 1;
            if (DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int)) != 0)
                DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
        }

        RadioButton SelectedThemeTile()
        {
            return theme == Theme.Glass ? glassTile : theme == Theme.Light ? lightTile : darkTile;
        }

        void ToggleThemePanel()
        {
            preferences.Visibility = Visibility.Collapsed;
            viewPanel.Visibility = Visibility.Collapsed;
            bool open = themePanel.Visibility != Visibility.Visible;
            themePanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open) SelectedThemeTile().Focus();
        }

        void ToggleViewPanel()
        {
            preferences.Visibility = Visibility.Collapsed;
            themePanel.Visibility = Visibility.Collapsed;
            bool open = viewPanel.Visibility != Visibility.Visible;
            viewPanel.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            if (open)
            {
                MarkMode();MarkPreset();
                var layout=Find<RadioButton>("LayoutPage");
                layout.IsChecked=true;
                Find<ScrollViewer>("ViewScroll").ScrollToTop();
                layout.Focus();
            }
        }

        FileListSettings CurrentFileView()
        {
            return new FileListSettings((int)iconSize.Value, (int)nameSize.Value, (int)detailSize.Value, (int)rowSpacing.Value);
        }

        void ApplyFileView(FileListSettings settings)
        {
            updatingView = true;
            try
            {
                iconSize.Value = settings.IconSize;
                nameSize.Value = settings.NameSize;
                detailSize.Value = settings.DetailSize;
                rowSpacing.Value = settings.RowSpacing;
                // Use the slider bounds even if the saved values are out of range.
                foreach (var preset in viewPresets)
                {
                    var p = preset.Value;
                    preset.Key.IsChecked = p.IconSize == iconSize.Value && p.NameSize == nameSize.Value
                        && p.DetailSize == detailSize.Value && p.RowSpacing == rowSpacing.Value;
                }
                double lineHeight = Math.Ceiling(Math.Max(nameSize.Value, detailSize.Value) * 1.45);
                double height = Math.Max(iconSize.Value, lineHeight) + rowSpacing.Value;
                SetViewSize("FileIconSize", iconSize.Value);
                SetViewSize("FileNameSize", nameSize.Value);
                SetViewSize("FileDetailSize", detailSize.Value);
                SetViewSize("FileRowHeight", height);
                SetViewSize("FileHeaderSize", Math.Max(9, detailSize.Value - 1));
                SetViewSize("FileHeaderHeight", Math.Max(1.5 * detailSize.Value + 7, Math.Min(33, height)));
                Find<TextBlock>("RowHeightLabel").Text = I18n.T("Výška riadka ") + height + " px";
                left.LayoutColumns();
                right.LayoutColumns();
            }
            finally { updatingView = false; }
        }

        void SetViewSize(string key, double value)
        {
            if (!value.Equals(window.Resources[key])) window.Resources[key] = value;
        }

        void SetupAccents(string saved)
        {
            accent = Accents.FirstOrDefault(a => a.Id == saved) ?? Accents[0];
            var choices = Find<UniformGrid>("AccentChoices");
            foreach (var choice in Accents)
            {
                string label = I18n.T(choice.Name) + (choice == Accents[0] ? I18n.T(" (predvolená)") : "");
                var button = new RadioButton
                {
                    Style = Style("AccentChoice"), GroupName = "Accent",
                    ToolTip = label, Background = new SolidColorBrush(choice.Dark),
                    IsChecked = choice == accent
                };
                AutomationProperties.SetName(button, label);
                button.Checked += delegate
                {
                    accent = choice;
                    ApplyPalette();
                    UpdateTransparency();
                };
                choices.Children.Add(button);
            }
        }

        static Color Mix(Color background, Color ink, double amount, byte alpha = 255)
        {
            return Color.FromArgb(alpha,
                (byte)(background.R + (ink.R - background.R) * amount),
                (byte)(background.G + (ink.G - background.G) * amount),
                (byte)(background.B + (ink.B - background.B) * amount));
        }

        static SolidColorBrush Tint(Color background, Color ink, double amount, byte alpha = 255)
        {
            return new SolidColorBrush(Mix(background, ink, amount, alpha));
        }

        void ApplyPalette()
        {
            bool glass = theme == Theme.Glass;
            bool light = LightAppearance;
            var converter = new BrushConverter();
            foreach (var color in LightPalette)
                window.Resources[color.Key] = light ? (Brush)converter.ConvertFromString(color.Value) : darkPalette[color.Key];
            if (glass)
            {
                foreach (var color in light ? LightGlassPalette : GlassPalette)
                    window.Resources[color.Key] = (Brush)converter.ConvertFromString(color.Value);
                foreach (string key in GlassFills)
                {
                    // A binding keeps resource brushes live when WPF freezes the other colors.
                    var fill = new SolidColorBrush(((SolidColorBrush)Brush(key)).Color);
                    BindingOperations.SetBinding(fill, SolidColorBrush.OpacityProperty, new Binding("Opacity") { Source = glassLayers });
                    window.Resources[key] = fill;
                }
            }
            Color ink = light ? accent.Light : glass ? accent.Glass : accent.Dark;
            window.Resources["Accent"] = new SolidColorBrush(ink);
            // Keep the original turquoise theme intact, including its custom glass opacity.
            if (accent != Accents[0])
            {
                var surface = ((SolidColorBrush)Brush("Surface")).Color;
                window.Resources["Selected"] = Tint(surface, ink, light ? .14 : .21, glass ? (byte)205 : (byte)255);
                window.Resources["SelectionFill"] = Tint(surface, ink, light ? .32 : .45);
                window.Resources["ActiveLine"] = Tint(surface, ink, glass ? .78 : .67);
                window.Resources["BadgeFill"] = Tint(surface, ink, .10, glass ? (byte)195 : (byte)255);
                window.Resources["BadgeLine"] = Tint(surface, ink, .43);
                if (glass)
                {
                    window.Resources["Hover"] = new SolidColorBrush(Color.FromArgb(48, ink.R, ink.G, ink.B));
                    window.Resources["ButtonHover"] = new SolidColorBrush(Color.FromArgb(66, ink.R, ink.G, ink.B));
                }
            }
            Find<TextBlock>("AccentName").Text = I18n.T(accent.Name);
            // The dark icon tile keeps the same bright hue in all three themes.
            Find<Image>("BrandLogo").Source = FileHelmLogo.Create(accent.Dark, false);
        }

        void ApplyTheme(Theme selected)
        {
            theme = selected;
            ApplyPalette();
            bool glass = theme == Theme.Glass;
            SelectedThemeTile().IsChecked = true;
            Find<StackPanel>("GlassOptions").Visibility = glass ? Visibility.Visible : Visibility.Collapsed;
            Find<Button>("ResetGlass").Visibility = glass ? Visibility.Visible : Visibility.Collapsed;
            var label = (StackPanel)LabeledIcon(glass ? "GlassIcon" : theme == Theme.Light ? "SunIcon" : "MoonIcon", I18n.T("Téma"), null, "Accent");
            var arrow = Icon("DownIcon", 10, "Muted");
            arrow.Height = 5;
            arrow.Stretch = Stretch.Fill;
            arrow.Margin = new Thickness(9, 0, 0, 0);
            label.Children.Add(arrow);
            themeButton.Content = label;
            themeButton.ToolTip = I18n.T("Téma · ") + SelectedThemeTile().Content;
            UpdateBackdrop();
        }

        static readonly string[] GlassFills = { "Surface", "Footer", "Inset", "TableHeader", "StripedRow" };

        static readonly Dictionary<string, string> LightGlassPalette = new Dictionary<string, string>
        {
            { "Line", "#59436280" }, { "Muted", "#30445C" }, { "Text", "#0E1E31" },
            { "StripedRow", "#190D497E" }, { "Hover", "#48488EBB" }, { "ButtonHover", "#4A529EB0" },
            { "Selected", "#E0CCE6FF" }, { "ScrollThumb", "#97506985" }
        };

        static readonly Dictionary<string, string> GlassPalette = new Dictionary<string, string>
        {
            { "Surface", "#152338" }, { "Footer", "#0C192B" }, { "Inset", "#071427" },
            { "TableHeader", "#102136" }, { "StripedRow", "#18FFFFFF" },
            { "Line", "#42DBF4FF" }, { "ActiveLine", "#B490F6E6" }, { "Text", "#FAFDFF" },
            { "Muted", "#DFEAF6" }, { "Accent", "#9EFFF0" }, { "Selected", "#BF194C60" },
            { "Hover", "#333FB7CE" }, { "ButtonHover", "#5045ACBC" },
            { "MenuSurface", "#192637" }, { "MenuLine", "#50677E" }, { "MenuHover", "#2B4156" },
            { "BadgeFill", "#A3194951" }, { "BadgeLine", "#668AE6D8" },
            { "FolderTint", "#FFDC92" }, { "FileTint", "#DCEDFF" }, { "ScrollThumb", "#82CDE4F0" }
        };

        IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wparam, IntPtr lparam, ref bool handled)
        {
            const int SettingsChanged = 0x001A, CompositionChanged = 0x031E;
            const int DeviceChange = 0x0219, DeviceArrival = 0x8000, DeviceRemoval = 0x8004;
            if (message == DeviceChange && (wparam.ToInt64() == DeviceArrival || wparam.ToInt64() == DeviceRemoval))
                window.Dispatcher.BeginInvoke(new Action(delegate { if (!closing) PopulateTree(true); }));
            if (theme == Theme.Glass && (message == SettingsChanged || message == CompositionChanged))
                window.Dispatcher.BeginInvoke(new Action(delegate { if (!closing) UpdateBackdrop(); }));
            return IntPtr.Zero;
        }

        void UpdateBackdrop()
        {
            if (backdrop == null) return;
            DarkCaption(window);
            bool glass = theme == Theme.Glass;
            glassAvailable = backdrop.Apply(glass && TransparencyEnabled(), blurMode);
            var workspace = Find<Grid>("Workspace");
            if (glassAvailable)
            {
                window.Background = Brushes.Transparent;
                workspace.Background = glassTint;
            }
            else
            {
                window.SetResourceReference(Control.BackgroundProperty, "Canvas");
                workspace.SetResourceReference(Panel.BackgroundProperty, "Canvas");
            }
            glassLevel.IsEnabled = glassAvailable;
            Find<UniformGrid>("BlurChoices").IsEnabled = glassAvailable;
            Find<TextBlock>("GlassWarning").Visibility = glass && !glassAvailable ? Visibility.Visible : Visibility.Collapsed;
            UpdateTransparency();
        }

        [DllImport("user32.dll")]
        static extern int GetSystemMetrics(int index);

        void UpdateCaptionLayout()
        {
            bool maximized = window.WindowState == WindowState.Maximized;
            var chrome = WindowChrome.GetWindowChrome(window);
            Find<Grid>("Workspace").Margin = maximized && chrome != null ? chrome.ResizeBorderThickness : new Thickness(0);
            var button = Find<Button>("MaximizeWindow");
            string label = maximized ? I18n.T("Obnoviť") : I18n.T("Maximalizovať");
            button.ToolTip = label;
            AutomationProperties.SetName(button, label);
            Find<System.Windows.Shapes.Path>("MaximizeGlyph").Data = System.Windows.Media.Geometry.Parse(maximized
                ? "M.5,2.5 H8.5 V10.5 H.5 Z M2.5,2.5 V.5 H10.5 V8.5 H8.5" : "M.5,.5 H10.5 V10.5 H.5 Z");
        }

        void ConfigureTitleBar()
        {
            // The maximized window extends beyond the work area by the resize frame.
            const int SizeFrame = 32, PaddedBorder = 92;
            double frame = (GetSystemMetrics(SizeFrame) + GetSystemMetrics(PaddedBorder)) / VisualTreeHelper.GetDpi(window).DpiScaleX;
            WindowChrome.SetWindowChrome(window, new WindowChrome
            {
                UseAeroCaptionButtons = false,
                GlassFrameThickness = new Thickness(0),
                CaptionHeight = Math.Max(0, Find<Border>("TitleBar").Height - frame),
                ResizeBorderThickness = new Thickness(frame)
            });
            UpdateCaptionLayout();
        }

        static bool TransparencyEnabled()
        {
            try
            {
                return !object.Equals(Microsoft.Win32.Registry.GetValue(
                    @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                    "EnableTransparency", 1), 0);
            }
            catch (UnauthorizedAccessException) { return true; }
            catch (System.Security.SecurityException) { return true; }
            catch (IOException) { return true; }
        }

        void UpdateTransparency()
        {
            double level = glassLevel.Value / glassLevel.Maximum;
            double tint = tintLevel.Value / tintLevel.Maximum;
            double panels = panelLevel.Value / panelLevel.Maximum;
            bool light = LightAppearance;
            var baseColor = light ? Color.FromRgb(238, 245, 255) : Color.FromRgb(8, 17, 33);
            // Tint the backdrop separately so the panel slider never dims the text or icons.
            glassTint.Color = Mix(baseColor, accent.Dark, tint * (light ? .66 : .36));
            glassTint.Opacity = 1 - level * (.98 - tint * .34);
            glassLayers.Opacity = 1 - (1 - panels) * (.98 * level + .55 * tint * (1 - level));

            var workspace = Find<Grid>("Workspace");
            double shadowStrength = Math.Min(1, (level - .78) / .18) * (1 - panels);
            if (glassAvailable && shadowStrength > 0)
            {
                var shadow = workspace.Effect as DropShadowEffect;
                if (shadow == null)
                    workspace.Effect = shadow = new DropShadowEffect { BlurRadius = 2.5, ShadowDepth = .6, Direction = 270 };
                shadow.Color = light ? Colors.White : Colors.Black;
                shadow.Opacity = shadowStrength;
            }
            else workspace.Effect = null;
            Find<TextBlock>("TransparencyValue").Text = ((int)glassLevel.Value) + " %";
            Find<TextBlock>("TintValue").Text = ((int)tintLevel.Value) + " %";
            Find<TextBlock>("PanelsValue").Text = ((int)panelLevel.Value) + " %";
        }

        [DllImport("shell32.dll")]
        static extern int SHGetKnownFolderPath(ref Guid folderId, uint flags, IntPtr token, out IntPtr path);

        static string Downloads(string home)
        {
            Guid id = new Guid("374DE290-123F-4565-9164-39C4925E467B");
            IntPtr path;
            int result = SHGetKnownFolderPath(ref id, 0x4000, IntPtr.Zero, out path);
            try { return result == 0 ? Marshal.PtrToStringUni(path) : System.IO.Path.Combine(home, "Downloads"); }
            finally { Marshal.FreeCoTaskMem(path); }
        }

        T Find<T>(string name) where T : FrameworkElement { return (T)window.FindName(name); }
        Brush Brush(string name) { return (Brush)window.Resources[name]; }
        Geometry Geometry(string name) { return (Geometry)window.Resources[name]; }
        Style Style(string name) { return (Style)window.Resources[name]; }
        DataTemplate Template(string name) { return (DataTemplate)window.Resources[name]; }
        Pane Other(Pane pane) { return pane == left ? right : left; }

        System.Windows.Shapes.Path Icon(string name, double size, string color)
        {
            var icon = new System.Windows.Shapes.Path
            {
                Data = Geometry(name), Width = size, Height = size, Stretch = Stretch.Uniform,
                StrokeThickness = 1.6, StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
                VerticalAlignment = VerticalAlignment.Center
            };
            icon.SetResourceReference(Shape.StrokeProperty, color);
            return icon;
        }

        object LabeledIcon(string icon, string label, string key, string iconColor)
        {
            if (label == null) return Icon(icon, 16, iconColor);
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            if (key != null)
            {
                var tag = new Border
                {
                    CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 1, 5, 2),
                    Margin = new Thickness(0, 0, 7, 0),
                    Child = new TextBlock { Text = key, FontSize = 10, FontWeight = FontWeights.SemiBold }
                };
                tag.SetResourceReference(Border.BackgroundProperty, "Inset");
                ((TextBlock)tag.Child).SetResourceReference(TextBlock.ForegroundProperty, "Muted");
                row.Children.Add(tag);
            }
            if (icon != null)
            {
                var glyph = Icon(icon, 15, iconColor);
                glyph.Margin = new Thickness(0, 0, 7, 0);
                row.Children.Add(glyph);
            }
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        Button AddButton(Panel panel, string icon, string label, string key, Action action)
        {
            var button = new Button
            {
                Style = Style("Action"), Margin = new Thickness(0, 0, 7, 0), FontSize = 12,
                Content = LabeledIcon(icon, label, key, icon == "TrashIcon" || icon == "EraseIcon" ? "Danger" : "Accent")
            };
            if (label != null) AutomationProperties.SetName(button, label);
            button.Click += delegate { action(); };
            panel.Children.Add(button);
            return button;
        }

        void AddQuickLink(string icon, string label, string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            var button = new Button { Style = Style("Side"), MinHeight=27, Content = LabeledIcon(icon, label, null, "Accent"), ToolTip = path };
            AutomationProperties.SetName(button, label);
            button.Click += delegate { active.Go(path); };
            Find<StackPanel>("QuickLinks").Children.Add(button);
        }

        string[] driveRoots = new string[0];

        void PopulateTree(bool onlyIfDrivesChanged = false)
        {
            try
            {
                // Read drive letters only, without waiting for removable or network volumes.
                var roots = Environment.GetLogicalDrives();
                bool changed = !driveRoots.SequenceEqual(roots, StringComparer.OrdinalIgnoreCase);
                if (!changed && onlyIfDrivesChanged) return;
                if (changed)
                {
                    left.SetDrives(roots);
                    right.SetDrives(roots);
                    driveRoots = roots;
                }
                rebuildingTree = true;
                treeGeneration++;
                tree.Items.Clear();
                foreach (var drive in roots)
                    tree.Items.Add(TreeNode(drive, drive.TrimEnd('\\'), true));
            }
            catch (IOException error) { Status(error.Message); }
            finally { rebuildingTree = false; }
        }

        TreeViewItem TreeNode(string path, string name, bool drive)
        {
            var node = new TreeViewItem { Tag = path, ToolTip = path };
            int generation = treeGeneration;
            var header = (StackPanel)LabeledIcon(drive ? "DriveIcon" : "FolderIcon", name, null, drive ? "Accent" : "FolderTint");
            node.Header = header;
            AutomationProperties.SetName(node, name);
            header.PreviewMouseLeftButtonDown += delegate
            {
                if (node.IsSelected) active.Go(path);
            };
            node.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler(delegate(object sender, RoutedEventArgs e)
            {
                if (node.Template == null || e.OriginalSource != node.Template.FindName("Expander", node)) return;
                node.IsExpanded = !node.IsExpanded;
                e.Handled = true;
            }));
            node.Items.Add(new TreeViewItem { Header = I18n.T("Načítavam…"), IsEnabled = false });
            bool loaded = false;
            bool loadingBranch = false;
            node.Collapsed += delegate(object sender, RoutedEventArgs e)
            {
                if (e.OriginalSource == node && generation == treeGeneration) expanded.Remove(path);
            };
            node.Expanded += async delegate(object sender, RoutedEventArgs e)
            {
                if (e.OriginalSource != node || generation != treeGeneration) return;
                expanded.Add(path);
                if (loaded || loadingBranch) return;
                loadingBranch = true;
                bool hidden = showHidden;
                node.Items.Clear();
                node.Items.Add(new TreeViewItem { Header = I18n.T("Načítavam…"), IsEnabled = false });
                var dispatcher = node.Dispatcher;
                DirectoryInfo[] entries = null;
                string errorMessage = null;
                try
                {
                    entries = await Task.Run(() => FileOperations.Subfolders(path, hidden)).ConfigureAwait(false);
                }
                catch (IOException error) { errorMessage = error.Message; }
                catch (UnauthorizedAccessException error) { errorMessage = error.Message; }

                // Restored nodes can expand before Application.Run establishes a dispatcher context.
                try
                {
                    await dispatcher.InvokeAsync(() =>
                    {
                        loadingBranch = false;
                        if (generation != treeGeneration || closing) return;
                        node.Items.Clear();
                        if (entries == null)
                        {
                            node.Items.Add(new TreeViewItem { Header = I18n.T("Priečinok nie je dostupný"), IsEnabled = false, ToolTip = errorMessage });
                            return;
                        }
                        foreach (var entry in entries) node.Items.Add(TreeNode(entry.FullName, entry.Name, false));
                        if (entries.Length == 0) node.Items.Add(new TreeViewItem { Header = I18n.T("Bez podpriečinkov"), IsEnabled = false });
                        loaded = true;
                    }).Task.ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
            };
            if (expanded.Contains(path)) node.IsExpanded = true;
            return node;
        }

        void Activate(Pane pane)
        {
            active = pane;
            RefreshPreview();
            left.SetActive(pane == left);
            right.SetActive(pane == right);
            UpdateActions();
        }

        void SwitchPane()
        {
            if (singlePane) return;
            Activate(Other(active));
            active.Files.Focus();
        }

        void UpdateActions()
        {
            if (active == null) return;
            var selected = active.Selected();
            bool ready = !working && active.Ready;
            copy.IsEnabled = move.IsEnabled = !singlePane && ready && Other(active).Ready && selected.Length > 0;
            newFolder.IsEnabled = ready;
            permanent.IsEnabled = delete.IsEnabled = zip.IsEnabled = ready && selected.Length > 0;
            rename.IsEnabled = ready && selected.Length > 0;
            extract.IsEnabled = ready && selected.Length > 0 && selected.All(row => row.IsArchive);
        }

        void Status(string message)
        {
            status.Text = message;
            status.ToolTip = message;
            if(!Shown("CommandButtons") && !closing)
            {
                Find<Border>("Notice").Visibility=Visibility.Visible;
                noticeTimer.Stop();noticeTimer.Start();
            }
        }

        void ToggleHidden()
        {
            showHidden = !showHidden;
            UpdateHiddenButton();
            PopulateTree();
            left.Refresh();
            right.Refresh();
            Status(showHidden ? I18n.T("Zobrazujú sa aj skryté položky.") : I18n.T("Skryté položky sa nezobrazujú."));
        }

        void UpdateHiddenButton()
        {
            hiddenButton.SetResourceReference(Control.BackgroundProperty, showHidden ? "Selected" : "Surface");
            hiddenButton.SetResourceReference(Control.BorderBrushProperty, showHidden ? "Accent" : "Line");
        }

        void Shortcuts(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (themePanel.IsVisible || viewPanel.IsVisible || preferences.IsVisible)
            {
                if (key == Key.Escape)
                {
                    var button = preferences.IsVisible ? settingsButton : viewPanel.IsVisible ? viewButton : themeButton;
                    preferences.Visibility = themePanel.Visibility = viewPanel.Visibility = Visibility.Collapsed;
                    button.Focus();
                    e.Handled = true;
                }
                return;
            }
            var modifiers = Keyboard.Modifiers;
            bool editing = Keyboard.FocusedElement is TextBox;
            if (modifiers == ModifierKeys.Alt && key == Key.P && !e.IsRepeat) TogglePreview(!previewOn);
            else if (!editing && modifiers == ModifierKeys.Control && (key==Key.Z || key==Key.Y) && !e.IsRepeat) Replay(key==Key.Y);
            else if (modifiers == ModifierKeys.None && key == Key.F11 && !e.IsRepeat) SetSinglePane(!singlePane);
            else if (modifiers == ModifierKeys.Control && key == Key.T) active.NewTab(null);
            else if (modifiers == ModifierKeys.Control && key == Key.W) active.CloseTab(active.TabIndex);
            else if (modifiers == ModifierKeys.Control && (key == Key.PageDown || key == Key.PageUp)) active.NextTab(key == Key.PageDown ? 1 : -1);
            else if (modifiers == ModifierKeys.None && key == Key.Space && !e.IsRepeat && active.Files.IsKeyboardFocusWithin) active.PreviewSelection();
            else if (modifiers == ModifierKeys.Alt && key == Key.Left) active.Back();
            else if (modifiers == ModifierKeys.Alt && key == Key.Right) active.Forward();
            else if (modifiers == ModifierKeys.Alt && key == Key.Up) active.Up();
            else if (!editing && modifiers == ModifierKeys.Alt && key == Key.Enter) active.ShowProperties();
            else if (modifiers == ModifierKeys.Control && key == Key.Tab) SwitchPane();
            else if (modifiers == ModifierKeys.Control && key == Key.L) active.FocusLocation();
            else if (modifiers == ModifierKeys.Control && key == Key.F) active.FocusQuery(false);
            else if (modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.F) active.FocusQuery(true);
            else if (modifiers == ModifierKeys.Control && key == Key.H) ToggleHidden();
            else if (modifiers == ModifierKeys.Control && key == Key.R) RefreshSizes();
            else if (!editing && modifiers == ModifierKeys.Control && key == Key.C) PutClipboard(false);
            else if (!editing && modifiers == ModifierKeys.Control && key == Key.X) PutClipboard(true);
            else if (!editing && modifiers == ModifierKeys.Control && key == Key.V) Paste();
            else if (!editing && modifiers == ModifierKeys.None && key == Key.F2) Rename();
            else if (!editing && modifiers == ModifierKeys.None && key == Key.F5) Transfer(false);
            else if (!editing && modifiers == ModifierKeys.None && key == Key.F6) Transfer(true);
            else if (!editing && modifiers == ModifierKeys.None && key == Key.F7) CreateFolder();
            else if (!editing && modifiers == ModifierKeys.None && key == Key.Delete) Delete();
            else if (!editing && modifiers == ModifierKeys.Shift && key == Key.Delete && !e.IsRepeat) DeletePermanently();
            else if (!editing && modifiers == ModifierKeys.None && key == Key.Back && active.Files.IsKeyboardFocusWithin) active.Up();
            else if (modifiers == ModifierKeys.None && key == Key.Enter && active.Files.IsKeyboardFocusWithin) active.OpenSelection();
            else return;
            e.Handled = true;
        }

        void RefreshSizes()
        {
            PopulateTree(true);
            folderSizes.Clear();
            left.Refresh();
            right.Refresh();
        }

        async void Run(string activity, Func<string> action, Action finished = null)
        {
            if (working) return;
            working = true;
            UpdateActions();
            Status(activity);
            try
            {
                journal.Begin();
                var completion = new TaskCompletionSource<string>();
                var worker = new Thread(delegate()
                {
                    try { completion.SetResult(action()); }
                    catch (Exception error) { completion.SetException(error); }
                }) { IsBackground = true };
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
                string message = await completion.Task;
                Status(message);
            }
            catch (OperationCanceledException) { Status(I18n.T("Prenos bol zrušený.")); }
            catch (Exception error)
            {
                Status(I18n.T("Operácia sa nedokončila."));
                Dialog(I18n.T("Operácia sa nedokončila"), error.Message, I18n.T("Zavrieť"));
            }
            finally
            {
                journal.End();
                working = false;
                if (finished != null) finished();
                left.Refresh();
                right.Refresh();
                UpdateActions();
            }
        }

        bool TransferItem(string source, string destination, bool move, Action<FileOperations.TransferConflict> resolve)
        {
            string target = System.IO.Path.Combine(destination, System.IO.Path.GetFileName(source));
            try
            {
                bool replaced=false;
                target = FileOperations.TransferTracked(source, destination, move,c=>{resolve(c);replaced=c.Overwrite;}, progress);
                if (target == null) return false;
                if (!replaced && source!=target) journal.Transferred(source,target,move);
                else if(replaced) journal.Barrier();
                if (move) UpdateFavorites(source, target);
                return true;
            }
            finally
            {
                if (target != null)
                {
                    folderSizes.Invalidate(target, true);
                    if (move) folderSizes.Invalidate(source, true);
                }
            }
        }

        static string PerItem<T>(IEnumerable<T> items, Func<T, string> name, Action<T> operation, string summary)
        {
            return ProcessItems(items, name, item => { operation(item); return true; }, summary);
        }

        static string ProcessItems<T>(IEnumerable<T> items, Func<T, string> name, Func<T, bool> operation, string summary)
        {
            var errors = new List<string>();
            int complete = 0, skipped = 0;
            foreach (var item in items)
            {
                try { if (operation(item)) complete++; else skipped++; }
                catch (OperationCanceledException) { throw; }
                catch (Exception error) { errors.Add(name(item) + "  ·  " + error.Message); }
            }
            string result = summary + " " + complete;
            if (skipped > 0) result += "  ·  " + I18n.T("Preskočené:") + " " + skipped;
            if (errors.Count != 0)
                throw new IOException(result + Environment.NewLine + Environment.NewLine +
                    string.Join(Environment.NewLine, errors.Take(7)) + (errors.Count > 7 ? Environment.NewLine + I18n.T("Ďalšie chyby: ") + (errors.Count - 7) : ""));
            return result;
        }

        void Transfer(bool moving)
        {
            var items = active.Selected();
            var destination = Other(active);
            if (singlePane || working || !active.Ready || !destination.Ready || items.Length == 0) return;
            string folder = destination.Folder;
            string action = moving ? I18n.T("Presunúť") : I18n.T("Kopírovať");
            if (!Dialog(action + I18n.T(" do druhého panela"), I18n.T("Počet položiek: ") + items.Length + Environment.NewLine + folder, action)) return;
            StartTransfer(items.Select(row=>row.FullPath).ToArray(),folder,moving,null);
        }

        void CreateFolder()
        {
            if (working || !active.Ready) return;
            string folder = active.Folder;
            string name = Prompt(I18n.T("Nový priečinok"), folder, I18n.T("Nový priečinok"), I18n.T("Vytvoriť"));
            if (name == null) return;
            Run(I18n.T("Vytváram priečinok…"), delegate
            {
                string path = FileOperations.CreateFolder(folder, name);
                journal.ForgetRedo();
                folderSizes.Invalidate(path, true);
                return I18n.T("Vytvorený priečinok: ") + System.IO.Path.GetFileName(path);
            });
        }

        void Rename()
        {
            var items = active.Selected();
            if (working || !active.Ready || items.Length == 0) return;
            if (items.Length > 1) { BatchRename(items); return; }
            var item = items[0];
            string name = Prompt(I18n.T("Premenovať položku"), item.FullPath, item.Name, I18n.T("Premenovať"));
            if (name == null || name == item.Name) return;
            Run(I18n.T("Premenúvam položku…"), delegate
            {
                string target = FileOperations.ChildPath(System.IO.Path.GetDirectoryName(item.FullPath), name);
                FileOperations.Rename(item, target);
                journal.Transferred(item.FullPath,target,true);
                UpdateFavorites(item.FullPath, target);
                folderSizes.Invalidate(item.FullPath, true);
                folderSizes.Invalidate(target, true);
                return I18n.T("Premenované na: ") + name;
            });
        }

        void Delete()
        {
            var items = active.Selected();
            if (working || !active.Ready || items.Length == 0) return;
            if (!Dialog(I18n.T("Presunúť do Koša"), items.Length == 1 ? items[0].FullPath : I18n.T("Počet vybraných položiek: ") + items.Length, I18n.T("Presunúť"))) return;
            Run(I18n.T("Presúvam do Koša…"), () => PerItem(items, row => row.Name, row =>
            {
                RecycleTracked(row.FullPath);
            }, I18n.T("Položky presunuté do Koša:")));
        }

        void Compress()
        {
            var items = active.Selected();
            if (working || !active.Ready || items.Length == 0) return;
            string folder = active.Folder;
            string stem = items.Length == 1 ? (items[0].IsDirectory ? items[0].Name :
                System.IO.Path.GetFileNameWithoutExtension(items[0].Name)) : I18n.T("Archív");
            string suggested = (stem.Length == 0 ? items[0].Name : stem) + ".zip";
            suggested = System.IO.Path.GetFileName(FileOperations.AvailablePath(System.IO.Path.Combine(folder, suggested), true));
            string name = Prompt(I18n.T("Vytvoriť ZIP archív"), I18n.T("Uložiť do ") + folder, suggested, I18n.T("Komprimovať"));
            if (name == null) return;
            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) name += ".zip";
            Run(I18n.T("Komprimujem položky…"), delegate
            {
                string path = FileOperations.Compress(items, folder, name);
                journal.ForgetRedo();
                folderSizes.Invalidate(path, false);
                return I18n.T("Vytvorený archív: ") + System.IO.Path.GetFileName(path);
            });
        }

        void Extract()
        {
            var items = active.Selected();
            if (working || !active.Ready || items.Length == 0 || !items.All(item => item.IsArchive)) return;
            string folder = active.Folder;
            string title = items.Length == 1 ? I18n.T("Rozbaliť archív") : I18n.T("Rozbaliť archívy");
            string target = Prompt(title, I18n.T("Každý archív sa rozbalí do vlastného priečinka."), folder, I18n.T("Rozbaliť"));
            if (target == null) return;
            Run(I18n.T("Rozbaľujem archív…"), delegate
            {
                string destination = Resolve(target, folder);
                if (!Directory.Exists(destination)) throw new DirectoryNotFoundException(I18n.T("Cieľový priečinok neexistuje: ") + destination);
                Func<FileRow, string> unpack = row =>
                {
                    string path = FileOperations.Extract(row.FullPath, destination);
                    journal.ForgetRedo();
                    folderSizes.Invalidate(path, true);
                    return path;
                };
                if (items.Length == 1) return I18n.T("Rozbalené do: ") + unpack(items[0]);
                return PerItem(items, row => row.Name, row => unpack(row), I18n.T("Rozbalené archívy:"));
            });
        }

        void PutClipboard(bool cut)
        {
            var items = active.Selected();
            if (working || !active.Ready || items.Length == 0) return;
            try
            {
                Clipboard.SetDataObject(TransferClipboard.Create(items.Select(item => item.FullPath), cut), true);
                Status((cut ? I18n.T("Vystrihnuté položky: ") : I18n.T("Položky v schránke: ")) + items.Length);
            }
            catch (ExternalException) { Status(I18n.T("Schránka je momentálne nedostupná. Skús to znova.")); }
        }

        void Paste()
        {
            if (working || !active.Ready) return;
            try
            {
                var transfer = TransferClipboard.FromClipboard();
                if (transfer == null) { Status(I18n.T("Schránka neobsahuje súbory.")); return; }
                StartTransfer(transfer.Paths,active.Folder,transfer.Move,transfer);
            }
            catch (Exception error) { Status(error.Message); }
        }

        string PasteItems(TransferClipboard transfer, string folder)
        {
            return TransferBatch(transfer.Paths,folder,transfer.Move,transfer);
        }

        static string ConflictDetails(string path)
        {
            var file = new FileInfo(path);
            return file.Exists ? FileRow.FormatSize(file.Length) + "   ·   " + file.LastWriteTime.ToString("g", I18n.Culture)
                : I18n.T("Priečinok");
        }

        enum ConflictChoice { Ask, Skip, Replace, SaveCopy, Rename }

        // Each transfer owns its resolver. No decision survives into another paste or panel operation.
        Action<FileOperations.TransferConflict> BatchResolver(int count)
        {
            var repeat = ConflictChoice.Ask;
            string stem = null;
            int number = 2;
            return conflict =>
            {
                switch (repeat)
                {
                    case ConflictChoice.Skip: return;
                    case ConflictChoice.SaveCopy: conflict.SaveCopy(); return;
                    case ConflictChoice.Replace:
                        if (conflict.CanOverwrite) { conflict.Replace(); return; }
                        break;
                    case ConflictChoice.Rename:
                        conflict.RenameNumbered(stem, ref number);
                        return;
                }

                string sourceInfo = ConflictDetails(conflict.Source), targetInfo = ConflictDetails(conflict.Target);
                string copyName = System.IO.Path.GetFileName(conflict.CopyPath);
                var choice = window.Dispatcher.Invoke(() => ShowConflict(conflict, sourceInfo, targetInfo, copyName, count > 1));
                if (choice == ConflictChoice.Ask) return;
                repeat = choice;
                if (choice == ConflictChoice.Rename) stem = conflict.RenamedStem;
            };
        }

        ConflictChoice ShowConflict(FileOperations.TransferConflict conflict, string sourceInfo, string targetInfo, string copyName, bool multiple)
        {
            var view = (FrameworkElement)Template("ConflictView").LoadContent();
            var dialog = new Window {
                Owner = window, Title = I18n.T("Položka už existuje"), Content = view, Width = 524,
                SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, FontFamily = window.FontFamily, FontSize = 13,
                Background = Brush(theme == Theme.Glass ? "MenuSurface" : "Surface"), Foreground = Brush("Text")
            };
            dialog.Resources.MergedDictionaries.Add(window.Resources);
            dialog.SourceInitialized += delegate { DarkCaption(dialog); };
            Action<string,string> display = (key, text) =>
            {
                var label = (TextBlock)view.FindName(key);
                label.Text = text;
                label.ToolTip = text;
            };
            string name = System.IO.Path.GetFileName(conflict.Source);
            display("ItemName", name);
            display("SourcePath", System.IO.Path.GetDirectoryName(conflict.Source));
            display("TargetPath", System.IO.Path.GetDirectoryName(conflict.Target));
            display("SourceInfo", sourceInfo);
            display("TargetInfo", targetInfo);
            display("Preview", copyName);
            var hint = (TextBlock)view.FindName("Hint");
            if (!conflict.CanOverwrite) hint.Text = I18n.T("Túto položku nemožno prepísať.");
            else if (conflict.IsDirectory) hint.Text = I18n.T("Prepísaním sa priečinky zlúčia. Nahradia sa iba súbory s rovnakým názvom.");
            else hint.Visibility = Visibility.Collapsed;

            Func<string,string,string,Button> option = (key, icon, label) =>
            {
                var button = (Button)view.FindName(key);
                button.Content = LabeledIcon(icon, label, null, key == "Overwrite" ? "Danger" : "Accent");
                AutomationProperties.SetName(button, label);
                return button;
            };
            var replace = option("Overwrite", "SwapIcon", I18n.T("Prepísať"));
            var skip = option("Skip", "ForwardIcon", I18n.T("Preskočiť"));
            var rename = option("Rename", "RenameIcon", I18n.T("Premenovať"));
            var copy = option("SaveCopy", "CopyIcon", I18n.T("Uložiť kópiu"));
            var applyAll = (CheckBox)view.FindName("ApplyAll");
            if (!multiple) applyAll.Visibility = Visibility.Collapsed;
            var choice = ConflictChoice.Ask;
            replace.IsEnabled = conflict.CanOverwrite;
            replace.Click += delegate { conflict.Replace(); choice = ConflictChoice.Replace; dialog.DialogResult = true; };
            copy.Click += delegate { conflict.SaveCopy(); choice = ConflictChoice.SaveCopy; dialog.DialogResult = true; };
            skip.Click += delegate { choice = ConflictChoice.Skip; };
            dialog.PreviewKeyDown += (sender, e) =>
            {
                if (e.Key == Key.Escape) { e.Handled = true; dialog.Close(); }
            };
            dialog.Loaded += delegate { skip.Focus(); };
            var input = (TextBox)view.FindName("NewName");
            var confirm = (Button)view.FindName("ConfirmName");
            var error = (TextBlock)view.FindName("Error");
            input.Text = name;
            rename.Click += delegate
            {
                ((StackPanel)view.FindName("RenamePanel")).Visibility = Visibility.Visible;
                confirm.IsDefault = true;
                input.Focus();
                input.Select(0, Math.Min(input.Text.Length, conflict.StemLength));
            };
            input.TextChanged += delegate { error.Text = ""; };
            confirm.Click += delegate
            {
                try { conflict.Rename(input.Text); }
                catch (IOException ex) { error.Text = ex.Message; input.Focus(); return; }
                choice = ConflictChoice.Rename;
                dialog.DialogResult = true;
            };
            dialog.ShowDialog();
            return multiple && applyAll.IsChecked == true ? choice : ConflictChoice.Ask;
        }

        bool Dialog(string title, string description, string accept)
        {
            return ShowDialog(title, description, null, accept) != null;
        }

        string Prompt(string title, string description, string value, string accept)
        {
            return ShowDialog(title, description, value, accept);
        }

        string ShowDialog(string title, string description, string value, string accept, FileRow properties = null, bool destructive = false)
        {
            var dialog = new Window
            {
                Owner = window, Title = title, Width = 480, MaxHeight = 620, SizeToContent = SizeToContent.Height,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
                Background = Brush(theme == Theme.Glass ? "MenuSurface" : "Surface"), Foreground = Brush("Text"), FontFamily = window.FontFamily, FontSize = 13, ShowInTaskbar = false
            };
            dialog.Resources.MergedDictionaries.Add(window.Resources);
            dialog.SourceInitialized += delegate { DarkCaption(dialog); };
            var content = new StackPanel { Margin = new Thickness(20) };
            content.Children.Add(new TextBlock { Text = title, FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            var detail = new TextBlock
            {
                Text = description, Foreground = Brush("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 9, 0, 13)
            };
            content.Children.Add(new ScrollViewer { MaxHeight = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = detail });
            TextBox input = null;
            if (value != null)
            {
                input = new TextBox { Style = Style("Input"), Text = value, Height = 36 };
                AutomationProperties.SetName(input, title);
                content.Children.Add(input);
                dialog.Loaded += delegate { input.Focus(); input.SelectAll(); };
            }
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 15, 0, 0) };
            if (properties != null)
            {
                if (properties.IsDirectory)
                {
                    var sizeLine = new TextBlock { Foreground = Brush("Text"), TextWrapping = TextWrapping.Wrap };
                    sizeLine.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("SizeDetail")
                    {
                        Source = properties, StringFormat = I18n.T("Veľkosť   {0}")
                    });
                    content.Children.Add(sizeLine);
                }
                var feedback = new TextBlock { Foreground = Brush("Muted"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
                content.Children.Add(feedback);
                AddButton(buttons, "CopyIcon", I18n.T("Kopírovať cestu"), null, delegate
                {
                    try
                    {
                        Clipboard.SetText(properties.FullPath);
                        feedback.Text = I18n.T("Cesta bola skopírovaná do schránky.");
                    }
                    catch (ExternalException)
                    {
                        feedback.Text = I18n.T("Schránka je momentálne nedostupná. Skús to znova.");
                    }
                    feedback.Visibility = Visibility.Visible;
                });
                AutomationProperties.SetLiveSetting(feedback, AutomationLiveSetting.Polite);
            }
            if (accept != I18n.T("Zavrieť"))
                buttons.Children.Add(new Button { Content = I18n.T("Zrušiť"), IsCancel = true, Style = Style("Action"), Margin = new Thickness(0, 0, 8, 0) });
            var approve = new Button { Content = accept, IsDefault = !destructive, IsCancel = accept == I18n.T("Zavrieť"),
                Style = Style("Action"), Background = Brush("Selected"), BorderBrush = Brush("Accent") };
            if (destructive)
            {
                approve.Background = Brushes.Firebrick;
                approve.Foreground = Brushes.White;
                approve.BorderBrush = Brushes.Firebrick;
                dialog.Loaded += delegate { buttons.Children[0].Focus(); };
            }
            approve.Click += delegate
            {
                if (input == null || !string.IsNullOrWhiteSpace(input.Text)) dialog.DialogResult = true;
            };
            buttons.Children.Add(approve);
            content.Children.Add(buttons);
            dialog.Content = content;
            return dialog.ShowDialog() == true ? input == null ? "" : input.Text.Trim().Trim('"') : null;
        }

        void OpenFile(FileRow file)
        {
            string key;
            if (!programs.TryGetValue(file.Extension, out key))
            {
                Process.Start(new ProcessStartInfo(file.FullPath) { UseShellExecute = true });
                Remember(file.FullPath,false);
                return;
            }
            OpenWithProgram program;
            try { program = OpenWithProgram.Find(file.Extension, key); }
            catch (FileNotFoundException) { ChooseProgram(file); return; }
            program.Open(file.FullPath);
            Remember(file.FullPath,false);
        }

        void ChooseProgram(FileRow file)
        {
            string extension = file.Extension, preferred;
            programs.TryGetValue(extension, out preferred);
            var view = (FrameworkElement)Template("OpenWithView").LoadContent();
            var dialog = new Window {
                Title = I18n.T("Otvoriť v programe"), Owner = window, Content = view, Width = 610,
                Height = Math.Min(590, SystemParameters.WorkArea.Height - 24), ShowInTaskbar = false,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize,
                Background = Brush(theme == Theme.Glass ? "MenuSurface" : "Surface"), Foreground = Brush("Text"), FontFamily = window.FontFamily, FontSize = 13
            };
            dialog.Resources.MergedDictionaries.Add(window.Resources);
            dialog.SourceInitialized += delegate { DarkCaption(dialog); };
            ((TextBlock)view.FindName("Heading")).Text = extension.Length == 0 ? I18n.T("Vyberte aplikáciu") : I18n.T("Vyberte aplikáciu pre súbory ") + extension;
            var name = (TextBlock)view.FindName("FileName");
            name.Text = file.Name;
            name.ToolTip = file.FullPath;
            var list = (ListBox)view.FindName("Programs");
            var always = (Button)view.FindName("Always");
            var once = (Button)view.FindName("Once");
            var hint = (TextBlock)view.FindName("Hint");
            var options = OpenWithProgram.Choices(extension, preferred).ToList();
            var current = options.FirstOrDefault(p => string.Equals(p.Key, preferred, StringComparison.OrdinalIgnoreCase));
            if (current != null) current.IsPreferred = true;
            foreach (var option in options) list.Items.Add(option);
            list.SelectedItem = current ?? options[0];
            dialog.Loaded += delegate { list.ScrollIntoView(list.SelectedItem); list.Focus(); };
            hint.Text = extension.Length == 0 ? I18n.T("Súbor nemá príponu. Aplikáciu môžete použiť len raz.")
                : current == null ? I18n.T("Uložená aplikácia už nie je dostupná. Vyberte novú alebo použite nastavenia Windowsu.")
                : I18n.T("Voľba „Vždy vo FileHelm“ platí pre všetky súbory ") + extension + I18n.T(" v oboch paneloch. Nastavenia Windowsu sa nezmenia.");
            always.IsEnabled = extension.Length > 0;
            bool remember = false;
            once.Click += delegate { dialog.DialogResult = true; };
            always.Click += delegate { remember = true; dialog.DialogResult = true; };
            ((Button)view.FindName("Browse")).Click += delegate
            {
                var picker = new Microsoft.Win32.OpenFileDialog {
                    Title = I18n.T("Vybrať aplikáciu"), Filter = I18n.T("Aplikácie (*.exe)|*.exe"), CheckFileExists = true
                };
                if (picker.ShowDialog(dialog) != true) return;
                try
                {
                    var choice = OpenWithProgram.FromExecutable(picker.FileName);
                    var existing = list.Items.Cast<OpenWithProgram>().FirstOrDefault(p => string.Equals(p.Key, choice.Key, StringComparison.OrdinalIgnoreCase));
                    if (existing == null) list.Items.Insert(1, choice);
                    list.SelectedItem = existing ?? choice;
                    list.ScrollIntoView(list.SelectedItem);
                    list.Focus();
                }
                catch (Exception error) { hint.Text = error.Message; }
            };
            ((Button)view.FindName("Settings")).Click += delegate
            {
                try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); }
                catch (Exception error) { hint.Text = error.Message; }
            };
            if (dialog.ShowDialog() != true) return;
            var selected = list.SelectedItem as OpenWithProgram;
            if (selected == null) return;
            selected.Open(file.FullPath);
            Remember(file.FullPath,false);
            if (!remember) return;
            if (selected.SystemDefault) programs.Remove(extension);
            else programs[extension] = selected.Key;
        }

        static string Resolve(string path, string folder)
        {
            path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
            if (path.Length == 0) throw new IOException(I18n.T("Zadajte cestu k priečinku."));
            if (path == "~") path = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            else if (path.StartsWith("~\\", StringComparison.Ordinal) || path.StartsWith("~/", StringComparison.Ordinal))
                path = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), path.Substring(2));
            if (path.Length == 2 && path[1] == ':') path += "\\";
            return FileOperations.Normalize(System.IO.Path.Combine(folder ?? Environment.CurrentDirectory, path));
        }

        sealed partial class Pane
        {
            const double BreadcrumbArrowWidth = 19;
            readonly Explorer app;
            readonly FrameworkElement root;
            readonly Border card, activeTag, emptyCard;
            readonly WrapPanel driveButtons;
            readonly TextBlock emptyText, placeholder, itemsInfo, selectionInfo, usageInfo;
            readonly StackPanel usage;
            readonly Grid diskBar;
            readonly Border diskFill;
            readonly TextBox location, query;
            readonly Border addressBar;
            readonly StackPanel breadcrumbs;
            readonly Grid addressEditor;
            ContextMenu addressMenu;
            readonly Button back, forward, up, recursive, filterButton;
            readonly GridView grid;
            readonly double[] widths = new double[4];
            readonly List<string> history = new List<string>();
            readonly DispatcherTimer debounce;
            readonly DispatcherTimer sizeTimer;
            CancellationTokenSource sizeRequest;
            readonly Dictionary<string, CancellationTokenSource> backgroundScans =
                new Dictionary<string, CancellationTokenSource>(StringComparer.OrdinalIgnoreCase);
            ConcurrentQueue<KeyValuePair<FileRow, FolderSize>> measurements;
            int sizesPending;
            FileOperations.Listing listing;
            CancellationTokenSource pending;
            int historyIndex = -1, sortColumn;
            bool ascending = true, deep, suppressQuery, loading;
            string typeFilter;

            internal readonly ListView Files;
            internal string Folder { get; private set; }
            internal bool Ready { get { return Folder != null && !loading; } }

            internal Pane(Explorer owner, ContentPresenter host, string title)
            {
                app = owner;
                root = (FrameworkElement)app.Template("Pane").LoadContent();
                host.Content = root;
                card = Find<Border>("Card");
                activeTag = Find<Border>("ActiveTag");
                emptyCard = Find<Border>("EmptyCard");
                emptyText = Find<TextBlock>("EmptyText");
                placeholder = Find<TextBlock>("Placeholder");
                itemsInfo = Find<TextBlock>("ItemsInfo");
                selectionInfo = Find<TextBlock>("SelectionInfo");
                usage = Find<StackPanel>("Usage");
                usageInfo = Find<TextBlock>("UsageInfo");
                diskBar = Find<Grid>("DiskBar");
                diskFill = Find<Border>("DiskFill");
                location = Find<TextBox>("Location");
                addressBar = Find<Border>("AddressBar");
                breadcrumbs = Find<StackPanel>("Breadcrumbs");
                addressEditor = Find<Grid>("AddressEditor");
                query = Find<TextBox>("Query");
                query.ToolTip = "*.pdf   ·   *.mp4 size:>500MB\next:jpg,png   ·   date:today\ndate:>=2025-01-01   ·   content:\"FileHelm\"";
                Files = Find<ListView>("Files");
                AutomationProperties.SetName(Files, title + I18n.T(" – súbory"));
                Find<TextBlock>("PanelTitle").Text = title;
                driveButtons = Find<WrapPanel>("DriveButtons");
                AutomationProperties.SetName(driveButtons, title);
                Find<DockPanel>("DriveHeader").SizeChanged += delegate { LayoutDriveHeader(); };
                back = Wire("Back", "BackIcon", Back);
                forward = Wire("Forward", "ForwardIcon", Forward);
                up = Wire("Up", "UpIcon", Up);
                Wire("Refresh", "RefreshIcon", app.RefreshSizes);
                recursive = Wire("Recursive", "TreeSearchIcon", delegate { FocusQuery(!deep); });
                recursive.Width = 35;
                recursive.Padding = new Thickness(0);
                filterButton = Wire("FilterType", "FilterIcon", OpenTypeFilter);

                grid = (GridView)Files.View;
                grid.Columns.Add(new GridViewColumn { CellTemplate = app.Template("NameCell") });
                grid.Columns.Add(new GridViewColumn { CellTemplate = app.Template("SizeCell") });
                grid.Columns.Add(new GridViewColumn { CellTemplate = app.Template("DateCell") });
                grid.Columns.Add(new GridViewColumn { CellTemplate = app.Template("TypeCell") });
                Headers();
                Files.SizeChanged += delegate { LayoutColumns(); };
                Files.AddHandler(Thumb.DragDeltaEvent, new DragDeltaEventHandler(ResizeColumn));
                Files.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler(ResetColumn), true);
                Files.AddHandler(GridViewColumnHeader.ClickEvent, new RoutedEventHandler(Sort));
                Files.SelectionChanged += delegate { Selection(); };
                Files.MouseDoubleClick += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (e.ChangedButton == MouseButton.Left && FromRow(e.OriginalSource)) OpenSelection();
                };
                Files.ContextMenu = ContextMenu();
                Files.PreviewMouseRightButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    var source = e.OriginalSource as DependencyObject;
                    var row = source == null ? null : ItemsControl.ContainerFromElement(Files, source) as ListViewItem;
                    if (row != null && !row.IsSelected) Files.SelectedItem = row.Content;
                };
                root.PreviewMouseDown += delegate { app.Activate(this); };
                root.GotKeyboardFocus += delegate { app.Activate(this); };
                SetupWorkspace();
                SetupModes();

                addressBar.SizeChanged += delegate { BuildBreadcrumbs(); };
                addressBar.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    FocusLocation();
                };
                var submit = Find<Button>("GoToLocation");
                submit.Content = app.Icon("ForwardIcon", 14, "Accent");
                submit.Click += delegate { Go(location.Text); };
                location.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) { Go(location.Text); e.Handled = true; }
                    else if (e.Key == Key.Escape) { DisplayLocation(); e.Handled = true; }
                };
                location.LostFocus += delegate
                {
                    if (addressEditor.Visibility == Visibility.Visible) DisplayLocation();
                };

                sizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(20) };
                sizeTimer.Tick += delegate { ApplySizes(); };
                debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(225) };
                debounce.Tick += delegate { debounce.Stop(); Refresh(); };
                query.TextChanged += delegate
                {
                    placeholder.Visibility = query.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
                    if (suppressQuery) return;
                    debounce.Stop();
                    debounce.Start();
                };
                Find<Grid>("SearchRow").LostKeyboardFocus+=delegate{
                    query.Dispatcher.BeginInvoke(new Action(HideTemporarySearch),DispatcherPriority.Background);
                };
                query.KeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter) { Refresh(); e.Handled = true; }
                    else if (e.Key == Key.Escape) { ClearSearch(); Files.Focus(); HideTemporarySearch(); e.Handled = true; }
                };
                UpdateNavigation();
            }

            T Find<T>(string name) where T : FrameworkElement { return (T)root.FindName(name); }

            internal void SetDrives(string[] roots)
            {
                driveButtons.Children.Clear();
                foreach (string drive in roots)
                {
                    var button = new Button
                    {
                        Style = app.Style("DriveShortcut"), Tag = drive, ToolTip = drive,
                        Content = drive.Substring(0, 1).ToLowerInvariant()
                    };
                    AutomationProperties.SetName(button, drive);
                    button.Click += delegate
                    {
                        app.Activate(this);
                        Go(drive);
                        Files.Focus();
                    };
                    driveButtons.Children.Add(button);
                }
                LayoutDriveHeader();
                HighlightDrive();
            }

            void LayoutDriveHeader()
            {
                var header = Find<DockPanel>("DriveHeader");
                if (header.ActualWidth <= 0) return;
                var title = Find<TextBlock>("PanelTitle");
                var available = new Size(double.PositiveInfinity, double.PositiveInfinity);
                title.Visibility = Visibility.Visible;
                title.Measure(available);
                driveButtons.Measure(available);
                if (title.DesiredSize.Width + driveButtons.DesiredSize.Width > header.ActualWidth)
                    title.Visibility = Visibility.Collapsed;
            }

            void HighlightDrive()
            {
                string current = Folder == null ? null : System.IO.Path.GetPathRoot(Folder);
                foreach (Button button in driveButtons.Children)
                    Selector.SetIsSelected(button, string.Equals((string)button.Tag, current, StringComparison.OrdinalIgnoreCase));
            }

            internal void LayoutColumns()
            {
                double scale = app.detailSize.Value / 12;
                grid.Columns[1].Width = widths[1] > 0 ? widths[1] : Math.Ceiling(89 * scale);
                grid.Columns[2].Width = widths[2] > 0 ? widths[2] : Math.Ceiling(128 * scale);
                grid.Columns[3].Width = widths[3] > 0 ? widths[3] : Math.Ceiling(82 * scale);
                // Reserve the vertical scrollbar and the GridView presenter's margins.
                double available = Files.ActualWidth - grid.Columns.Skip(1).Sum(column => column.Width) - 26;
                double minimum = app.iconSize.Value + 12 + 6 * app.nameSize.Value;
                grid.Columns[0].Width = widths[0] > 0 ? widths[0] : Math.Max(minimum, available);
            }

            static int GripIndex(Thumb grip)
            {
                var header = grip != null && grip.Name == "ResizeGrip" ? grip.TemplatedParent as GridViewColumnHeader : null;
                return header != null && header.Tag is int ? (int)header.Tag : -1;
            }

            void ResizeColumn(object sender, DragDeltaEventArgs e)
            {
                int index = GripIndex(e.OriginalSource as Thumb);
                if (index < 0) return;
                // Keep the dragged edge under the pointer instead of letting the
                // automatic name column absorb the change on its left.
                if (index != 0 && widths[0] == 0) widths[0] = grid.Columns[0].ActualWidth;
                widths[index] = Math.Max(42, Math.Min(2400, grid.Columns[index].ActualWidth + e.HorizontalChange));
                LayoutColumns();
                e.Handled = true;
            }

            void ResetColumn(object sender, MouseButtonEventArgs e)
            {
                if (e.ClickCount != 2) return;
                var element = e.OriginalSource as FrameworkElement;
                int index = GripIndex(element as Thumb ?? (element == null ? null : element.TemplatedParent as Thumb));
                if (index < 0) return;
                widths[index] = 0;
                LayoutColumns();
                e.Handled = true;
            }

            Button Wire(string name, string icon, Action action)
            {
                var button = Find<Button>(name);
                button.Content = app.Icon(icon, 15, "Accent");
                button.Click += delegate { action(); };
                return button;
            }

            internal void SetActive(bool value)
            {
                activeTag.Visibility = value ? Visibility.Visible : Visibility.Hidden;
                card.SetResourceReference(Border.BorderBrushProperty, value ? "ActiveLine" : "Line");
            }

            internal FileRow[] Selected() { return Files.SelectedItems.Cast<FileRow>().ToArray(); }

            void OpenTypeFilter()
            {
                var menu = new ContextMenu { Style = app.Style("FileMenu"), PlacementTarget = filterButton,
                    Placement = PlacementMode.Bottom, MaxHeight = 440 };
                menu.Resources.MergedDictionaries.Add(app.window.Resources);
                AddTypeOption(menu, null, I18n.T("Všetky typy"));
                var types = listing == null ? Enumerable.Empty<string>() : listing.Rows.Select(row => row.TypeText);
                if (typeFilter != null) types = types.Concat(new[] { typeFilter });
                foreach (string type in types.Distinct().OrderBy(value => value, StringComparer.CurrentCultureIgnoreCase))
                    AddTypeOption(menu, type, type);
                menu.IsOpen = true;
            }

            void AddTypeOption(ContextMenu menu, string type, string label)
            {
                Menu(menu, type == typeFilter ? "CheckIcon" : "FileIcon", label, null, delegate
                {
                    typeFilter = type;
                    UpdateTypeFilter();
                    Render(Selected().Select(row => row.FullPath).ToArray());
                    if (Ready && sizeRequest == null) StartSizes();
                });
            }

            void UpdateTypeFilter()
            {
                bool enabled = typeFilter != null;
                filterButton.ToolTip = enabled ? I18n.T("Typ: ") + typeFilter : I18n.T("Filtrovať podľa typu");
                filterButton.SetResourceReference(Control.BackgroundProperty, enabled ? "Selected" : "Surface");
                filterButton.SetResourceReference(Control.BorderBrushProperty, enabled ? "Accent" : "Line");
            }

            internal void ShowProperties()
            {
                var items = Selected();
                if (!Ready || items.Length != 1) return;
                var row = items[0];
                try
                {
                    app.ShowDialog(I18n.T("Vlastnosti"), FileOperations.Describe(row), null, I18n.T("Zavrieť"), row);
                }
                catch (IOException error) { app.Dialog(I18n.T("Vlastnosti sa nedajú načítať"), error.Message, I18n.T("Zavrieť")); }
                catch (UnauthorizedAccessException error) { app.Dialog(I18n.T("Vlastnosti sa nedajú načítať"), error.Message, I18n.T("Zavrieť")); }
            }
            void Selection()
            {
                var selected = Selected();
                string total = "";
                if (selected.Length == 1) total = selected[0].SizeText;
                else if (selected.Length > 1)
                {
                    bool waiting = selected.Any(row => !row.SizeReady);
                    bool partial = selected.Any(row => row.SizeIncomplete || row.IsDirectoryLink);
                    total = (partial ? "≥ " : "") + FileRow.FormatSize(selected.Sum(row => row.Length)) + (waiting ? " …" : "");
                }
                if(app.active==this) app.RefreshPreview();
                selectionInfo.Text = selected.Length == 0 ? "" : I18n.T("Výber: ") + selected.Length + "  ·  " + total;
                app.UpdateActions();
            }

            bool FromRow(object source)
            {
                var element = source as DependencyObject;
                return element != null && ItemsControl.ContainerFromElement(Files, element) is ListViewItem;
            }

            ContextMenu ContextMenu()
            {
                var menu = new ContextMenu { Style = app.Style("FileMenu") };
                menu.Resources.MergedDictionaries.Add(app.window.Resources);
                MenuItem open = Menu(menu, "OpenIcon", I18n.T("Otvoriť"), "Enter", OpenSelection, "Accent");
                open.FontWeight = FontWeights.SemiBold;
                var tab = Menu(menu, "NewIcon", I18n.T("Otvoriť na novej karte"), null, delegate { NewTab(Selected()[0].FullPath); });
                var preview = Menu(menu, "EyeIcon", I18n.T("Náhľad"), I18n.T("Medzerník"), PreviewSelection);
                MenuItem openWith = Menu(menu, "OpenWithIcon", I18n.T("Otvoriť v programe…"), null, OpenWith);
                MenuItem favorite = Menu(menu, "StarIcon", I18n.T("Pridať medzi obľúbené"), null, app.ToggleFavorites);
                menu.Items.Add(new Separator { Style = app.Style("MenuDivider") });
                MenuItem clip = Menu(menu, "CopyIcon", I18n.T("Kopírovať do schránky"), "Ctrl+C", delegate { app.PutClipboard(false); });
                MenuItem cut = Menu(menu, "CutIcon", I18n.T("Vystrihnúť"), "Ctrl+X", delegate { app.PutClipboard(true); });
                MenuItem paste = Menu(menu, "PasteIcon", I18n.T("Prilepiť"), "Ctrl+V", app.Paste);
                MenuItem rename = Menu(menu, "RenameIcon", I18n.T("Premenovať"), "F2", app.Rename);
                menu.Items.Add(new Separator { Style = app.Style("MenuDivider") });
                MenuItem pack = Menu(menu, "ZipIcon", I18n.T("Komprimovať do ZIP"), null, app.Compress);
                MenuItem unpack = Menu(menu, "ExtractIcon", I18n.T("Rozbaliť archív…"), null, app.Extract);
                menu.Items.Add(new Separator { Style = app.Style("MenuDivider") });
                MenuItem delete = Menu(menu, "TrashIcon", I18n.T("Presunúť do Koša"), "Del", app.Delete, "Danger");
                delete.SetResourceReference(Control.ForegroundProperty, "Danger");
                MenuItem erase = Menu(menu, "EraseIcon", I18n.T("Trvalo vymazať"), "Shift+Del", app.DeletePermanently, "Danger");
                erase.SetResourceReference(Control.ForegroundProperty, "Danger");
                MenuItem properties = Menu(menu, "InfoIcon", I18n.T("Vlastnosti"), "Alt+Enter", ShowProperties);
                menu.Opened += delegate
                {
                    app.Activate(this);
                    var items = Selected();
                    paste.IsEnabled = Ready && !app.working;
                    open.IsEnabled = clip.IsEnabled = cut.IsEnabled = delete.IsEnabled = pack.IsEnabled = paste.IsEnabled && items.Length > 0;
                    rename.IsEnabled = open.IsEnabled;
                    rename.Header = items.Length > 1 ? I18n.T("Hromadné premenovanie") : I18n.T("Premenovať");
                    tab.Visibility = items.Length == 1 && items[0].IsDirectory ? Visibility.Visible : Visibility.Collapsed;
                    preview.Visibility = items.Length == 1 && !items[0].IsDirectory ? Visibility.Visible : Visibility.Collapsed;
                    tab.IsEnabled = preview.IsEnabled = open.IsEnabled;
                    erase.IsEnabled = favorite.IsEnabled = open.IsEnabled;
                    favorite.Header = items.Length > 0 && items.All(i => app.IsFavorite(i.FullPath))
                        ? I18n.T("Odobrať z obľúbených") : I18n.T("Pridať medzi obľúbené");
                    openWith.Visibility = items.Length == 1 && !items[0].IsDirectory ? Visibility.Visible : Visibility.Collapsed;
                    openWith.IsEnabled = rename.IsEnabled && openWith.Visibility == Visibility.Visible;
                    properties.IsEnabled = rename.IsEnabled && items.Length == 1;
                    unpack.IsEnabled = open.IsEnabled && items.All(item => item.IsArchive);
                    unpack.Header = items.Length > 1 ? I18n.T("Rozbaliť archívy…") : I18n.T("Rozbaliť archív…");
                };
                return menu;
            }

            MenuItem Menu(ContextMenu menu, string icon, string title, string key, Action action, string color = "Accent")
            {
                var item = new MenuItem
                {
                    Style = app.Style("FileCommand"), Icon = app.Icon(icon, 15, color),
                    Header = title, InputGestureText = key
                };
                item.Click += delegate { action(); };
                menu.Items.Add(item);
                return item;
            }

            internal void FocusLocation()
            {
                Find<DockPanel>("AddressRow").Visibility=Visibility.Visible;
                Header();
                CloseAddressMenu();
                if (addressEditor.Visibility != Visibility.Visible)
                {
                    location.Text = Folder ?? "";
                    addressEditor.Visibility = Visibility.Visible;
                    addressBar.Visibility = Visibility.Hidden;
                }
                location.Focus();
                location.SelectAll();
            }

            void DisplayLocation()
            {
                bool returnFocus = location.IsKeyboardFocusWithin;
                addressEditor.Visibility = Visibility.Collapsed;
                addressBar.Visibility = Visibility.Visible;
                location.Text = Folder ?? "";
                if (returnFocus) Files.Focus();
                Find<DockPanel>("AddressRow").Visibility=Show(app.Shown("AddressRow"));
                Header();
            }

            Button Crumb(string label, string path)
            {
                var button = new Button
                {
                    Style = app.Style("Crumb"), ToolTip = path,
                    Content = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis }
                };
                AutomationProperties.SetName(button, label);
                button.Click += delegate { Go(path); };
                return button;
            }

            void BuildBreadcrumbs()
            {
                CloseAddressMenu();
                breadcrumbs.Children.Clear();
                double available = addressBar.ActualWidth - addressBar.Padding.Left - addressBar.Padding.Right - 2 - BreadcrumbArrowWidth;
                if (Folder == null || available < 1) return;
                var current = new DirectoryInfo(Folder);
                var leaf = current;
                var drive = current.Root;
                var measure = new Size(double.PositiveInfinity, 26);
                const double overflowWidth = 26;
                var driveButton = Crumb(drive.FullName.TrimEnd('\\'), drive.FullName);
                driveButton.Measure(measure);
                double driveWidth = Math.Ceiling(driveButton.DesiredSize.Width) + BreadcrumbArrowWidth;
                bool showDrive = available >= driveWidth + overflowWidth + BreadcrumbArrowWidth + 95;
                string childPath = null;
                while (current != null)
                {
                    var parent = current.Parent;
                    var button = parent == null ? driveButton : Crumb(current.Name, current.FullName);
                    bool last = breadcrumbs.Children.Count == 0;
                    if (last) button.FontWeight = FontWeights.SemiBold;
                    button.Measure(measure);
                    double width = Math.Ceiling(button.DesiredSize.Width);
                    double reserve = parent == null ? 0 : overflowWidth + BreadcrumbArrowWidth;
                    if (showDrive && parent != null)
                        reserve = parent.Parent == null ? driveWidth : driveWidth + overflowWidth + BreadcrumbArrowWidth;
                    if (!last && width + BreadcrumbArrowWidth + reserve > available) break;
                    if (last) button.MaxWidth = Math.Max(1, available - reserve);
                    else
                    {
                        breadcrumbs.Children.Insert(0, SubfolderArrow(current, childPath));
                        available -= BreadcrumbArrowWidth;
                    }
                    breadcrumbs.Children.Insert(0, button);
                    available -= width;
                    childPath = current.FullName;
                    current = parent;
                }
                breadcrumbs.Children.Add(SubfolderArrow(leaf, null));
                if (current == null) return;
                var overflow = new Button
                {
                    Style = app.Style("Crumb"), Content = "…", Width = overflowWidth,
                    ToolTip = I18n.T("Nadradené priečinky")
                };
                AutomationProperties.SetName(overflow, I18n.T("Nadradené priečinky"));
                overflow.Click += delegate { OpenAncestors(overflow, current, showDrive); };
                breadcrumbs.Children.Insert(0, BreadcrumbArrow(I18n.T("Nadradené priečinky"),
                    button => OpenAncestors(button, current, showDrive)));
                breadcrumbs.Children.Insert(0, overflow);
                if (showDrive)
                {
                    var driveChild = current;
                    while (driveChild.Parent != null && driveChild.Parent.Parent != null)
                        driveChild = driveChild.Parent;
                    breadcrumbs.Children.Insert(0, SubfolderArrow(drive, driveChild.FullName));
                    breadcrumbs.Children.Insert(0, driveButton);
                }
            }

            void CloseAddressMenu()
            {
                var menu = addressMenu;
                addressMenu = null;
                if (menu != null) menu.IsOpen = false;
            }

            ContextMenu CreateAddressMenu(Button anchor)
            {
                CloseAddressMenu();
                var menu = new ContextMenu { Style = app.Style("FileMenu"), PlacementTarget = anchor,
                    Placement = PlacementMode.Bottom, MaxHeight = 440, MaxWidth = 440 };
                menu.Resources.MergedDictionaries.Add(app.window.Resources);
                addressMenu = menu;
                anchor.SetResourceReference(Control.BackgroundProperty, "Selected");
                var chevron = anchor.Content as System.Windows.Shapes.Path;
                if (chevron != null)
                {
                    chevron.RenderTransformOrigin = new Point(.5, .5);
                    chevron.RenderTransform = new RotateTransform(90);
                }
                menu.Closed += delegate
                {
                    if (addressMenu != null && addressMenu != menu && addressMenu.PlacementTarget == anchor) return;
                    anchor.ClearValue(Control.BackgroundProperty);
                    if (chevron != null) chevron.ClearValue(UIElement.RenderTransformProperty);
                    if (addressMenu == menu) addressMenu = null;
                };
                return menu;
            }

            void OpenAncestors(Button anchor, DirectoryInfo current, bool showDrive)
            {
                var menu = CreateAddressMenu(anchor);
                for (var folder = current; folder != null; folder = folder.Parent)
                {
                    if (showDrive && folder.Parent == null) break;
                    AddAddressChoice(menu, folder, false);
                }
                menu.IsOpen = true;
            }

            Button SubfolderArrow(DirectoryInfo folder, string childPath)
            {
                string label = folder.Parent == null ? folder.FullName.TrimEnd('\\') : folder.Name;
                return BreadcrumbArrow(I18n.T("Podpriečinky · ") + label,
                    button => OpenSubfolders(button, folder.FullName, childPath));
            }

            Button BreadcrumbArrow(string label, Action<Button> open)
            {
                var chevron = app.Icon("ChevronIcon", 9, "Muted");
                chevron.Width = 6;
                var button = new Button { Style = app.Style("Crumb"), Width = BreadcrumbArrowWidth,
                    Padding = new Thickness(0), Content = chevron, ToolTip = label };
                AutomationProperties.SetName(button, label);
                button.Click += delegate { open(button); };
                return button;
            }

            async void OpenSubfolders(Button anchor, string folder, string childPath)
            {
                if (addressMenu != null && addressMenu.PlacementTarget == anchor)
                {
                    CloseAddressMenu();
                    return;
                }
                var menu = CreateAddressMenu(anchor);
                var notice = Menu(menu, "FolderIcon", I18n.T("Načítavam…"), null, delegate { });
                notice.IsEnabled = false;
                menu.IsOpen = true;
                try
                {
                    bool hidden = app.showHidden;
                    var entries = await Task.Run(() => FileOperations.Subfolders(folder, hidden));
                    if (!menu.IsOpen || app.closing) return;
                    if (entries.Length == 0) notice.Header = I18n.T("Žiadne podpriečinky");
                    else
                    {
                        menu.Items.Clear();
                        foreach (var entry in entries)
                            AddAddressChoice(menu, entry, string.Equals(entry.FullName, childPath, StringComparison.OrdinalIgnoreCase));
                    }
                }
                catch (Exception error)
                {
                    if (!(error is IOException) && !(error is UnauthorizedAccessException) && !(error is System.Security.SecurityException)) throw;
                    if (!menu.IsOpen || app.closing) return;
                    notice.Header = I18n.T("Podpriečinky sa nepodarilo načítať");
                    notice.ToolTip = error.Message;
                    ToolTipService.SetShowOnDisabled(notice, true);
                }
            }

            void AddAddressChoice(ContextMenu menu, DirectoryInfo folder, bool selected)
            {
                string path = folder.FullName;
                string label = folder.Parent == null ? path.TrimEnd('\\') : folder.Name;
                string icon = selected ? "CheckIcon" : folder.Parent == null ? "DriveIcon" : "FolderIcon";
                var item = Menu(menu, icon, label, null, delegate { Go(path); }, selected ? "Accent" : "Muted");
                item.Header = new TextBlock { Text = label, TextTrimming = TextTrimming.CharacterEllipsis };
                item.ToolTip = path;
                AutomationProperties.SetName(item, label);
            }
            internal void FocusQuery(bool recursiveSearch)
            {
                Find<Grid>("SearchRow").Visibility=Visibility.Visible;
                Header();
                bool changed = deep != recursiveSearch;
                deep = recursiveSearch;
                UpdateSearchMode();
                query.Focus();
                query.SelectAll();
                if (changed) Refresh();
            }

            void UpdateSearchMode()
            {
                recursive.SetResourceReference(Control.BackgroundProperty, deep ? "Selected" : "Surface");
                recursive.SetResourceReference(Control.BorderBrushProperty, deep ? "Accent" : "Line");
                placeholder.Text = deep ? I18n.T("Hľadať aj v podpriečinkoch…") : I18n.T("Filtrovať podľa názvu…");
            }

            internal void OpenSelection()
            {
                var selected = Files.SelectedItem as FileRow;
                if (!Ready || selected == null) return;
                if (selected.IsDirectory) Go(selected.FullPath);
                else if (selected.IsArchive) { app.Remember(selected.FullPath,false); app.BrowseArchive(selected.FullPath); }
                else
                {
                    try { app.OpenFile(selected); }
                    catch (Exception error) { app.Dialog(I18n.T("Súbor sa nepodarilo otvoriť"), error.Message, I18n.T("Zavrieť")); }
                }
            }

            void OpenWith()
            {
                var items = Selected();
                if (!Ready || app.working || items.Length != 1 || items[0].IsDirectory) return;

                try { app.ChooseProgram(items[0]); }
                catch (Exception error) { app.Dialog(I18n.T("Súbor sa nepodarilo otvoriť"), error.Message, I18n.T("Zavrieť")); }
            }

            void UpdateNavigation()
            {
                back.IsEnabled = historyIndex > 0;
                forward.IsEnabled = historyIndex + 1 < history.Count;
                up.IsEnabled = Folder != null && Directory.GetParent(Folder) != null;
                app.UpdateActions();
            }

            internal void Back() { if (historyIndex > 0) Go(history[historyIndex - 1], historyIndex - 1); }
            internal void Forward() { if (historyIndex + 1 < history.Count) Go(history[historyIndex + 1], historyIndex + 1); }
            internal void Up()
            {
                if (Folder == null) return;
                var parent = Directory.GetParent(Folder);
                if (parent != null) Go(parent.FullName);
            }

            internal void Go(string path, int historyDestination = -1)
            {
                CloseAddressMenu();
                try
                {
                    string folder = Resolve(path, Folder);
                    if (string.Equals(folder, Folder, StringComparison.OrdinalIgnoreCase))
                    {
                        DisplayLocation();
                        Refresh();
                        return;
                    }
                    Load(folder, historyDestination, true);
                }
                catch (Exception error) { app.Status(error.Message); }
            }

            internal void Refresh()
            {
                if (Folder != null && (!loading || loadingDestination == Folder)) Load(Folder, historyIndex, false);
            }

            internal void Stop(string nextFolder = null)
            {
                debounce.Stop();
                if (pending != null) pending.Cancel();
                sizeTimer.Stop();
                bool changingDrive = nextFolder != null && Folder != null &&
                    !string.Equals(System.IO.Path.GetPathRoot(Folder), System.IO.Path.GetPathRoot(nextFolder), StringComparison.OrdinalIgnoreCase);
                if (nextFolder == null)
                {
                    foreach (var scan in backgroundScans.Values) CancelScan(scan);
                    backgroundScans.Clear();
                }
                if (changingDrive && sizesPending > 0)
                {
                    string drive = System.IO.Path.GetPathRoot(Folder);
                    ReleaseBackgroundScan(drive);
                    backgroundScans[drive] = sizeRequest;
                }
                else if (sizeRequest != null) CancelScan(sizeRequest);
                sizeRequest = null;
                measurements = null;
                sizesPending = 0;
            }

            static void CancelScan(CancellationTokenSource scan)
            {
                scan.Cancel();
                scan.Dispose();
            }

            void ReleaseBackgroundScan(string drive)
            {
                CancellationTokenSource scan;
                if (!backgroundScans.TryGetValue(drive, out scan)) return;
                backgroundScans.Remove(drive);
                CancelScan(scan);
            }

            void ShowUsage()
            {
                usage.Visibility = Visibility.Visible;
                diskBar.Visibility = Visibility.Collapsed;
                if (listing.IsDrive)
                {
                    usageInfo.Text = listing.Drive.Summary;
                    usage.ToolTip = listing.Drive.Detail;
                    SetDriveBar(listing.Drive, diskBar, diskFill);
                    return;
                }
                bool waiting = listing.PendingTotal.Count > 0;
                var total = listing.Total;
                bool estimated = waiting && !total.Incomplete && listing.PendingTotal.All(r => r.SizeEstimate.HasValue);
                if (estimated) total.Bytes += listing.PendingTotal.Sum(r => r.SizeEstimate.Value);
                string size = total.Incomplete && total.Bytes == 0 && !waiting ? I18n.T("nedostupná")
                    : (estimated ? "≈ " : total.Incomplete ? "≥ " : "") + FileRow.FormatSize(total.Bytes) + (waiting ? " …" : "");
                usageInfo.Text = I18n.T("Veľkosť priečinka: ") + size;
                usage.ToolTip = I18n.T("Celý priečinok vrátane skrytých položiek a podpriečinkov, bez odkazov na priečinky.") +
                    "\n" + (estimated ? "≈ " : "") + total.Bytes.ToString("N0") + " B" + (waiting ? I18n.T(" · Počítam…") : "") +
                    (total.Incomplete ? I18n.T("\nČasť obsahu je nedostupná.") : "");
            }

            void StartSizes()
            {
                var source = listing.IsDrive ? Files.Items.Cast<FileRow>() : listing.SizeRows;
                var rows = source.Where(row => !row.SizeReady).ToArray();
                if (rows.Length == 0) return;
                sizesPending = rows.Length;
                sizeRequest = new CancellationTokenSource();
                // A new queue per listing keeps late results out of the next folder.
                var results = new ConcurrentQueue<KeyValuePair<FileRow, FolderSize>>();
                measurements = results;
                app.folderSizes.Request(rows, sizeRequest.Token, (row, size) =>
                    results.Enqueue(new KeyValuePair<FileRow, FolderSize>(row, size)));
                sizeTimer.Start();
                ApplySizes();
            }

            void ApplySizes()
            {
                if (measurements == null || measurements.IsEmpty) return;
                KeyValuePair<FileRow, FolderSize> result;
                while (measurements.TryDequeue(out result))
                {
                    result.Key.SetSize(result.Value);
                    listing.IncludeSize(result.Key);
                    sizesPending--;
                }
                if (!listing.IsDrive) ShowUsage();
                if (sizesPending == 0)
                {
                    sizeTimer.Stop();
                    if (sortColumn == 1)
                    {
                        Render(Selected().Select(row => row.FullPath).ToArray());
                        return;
                    }
                }
                if (Files.SelectedItems.Count != 0) Selection();
            }

            string loadingDestination;
            internal PanelSettings SaveState()
            {
                return new PanelSettings { Folder = Folder, Query = query.Text, Deep = deep, Type = I18n.SaveFilter(typeFilter), ColumnWidths = (double[])widths.Clone(),
                    SortColumn = sortColumn, Ascending = ascending };
            }

            internal void Restore(string argument, PanelSettings settings, string fallback)
            {
                if (settings != null && settings.ColumnWidths != null)
                {
                    for (int i = 0; i < Math.Min(widths.Length, settings.ColumnWidths.Length); ++i)
                    {
                        double size = settings.ColumnWidths[i];
                        if (size >= 42 && size <= 2400) widths[i] = size;
                    }
                    LayoutColumns();
                }
                if (argument != null) { Go(argument); return; }
                if (settings == null || string.IsNullOrEmpty(settings.Folder)) { Go(fallback); return; }
                try
                {
                    sortColumn = Math.Max(0, Math.Min(grid.Columns.Count - 1, settings.SortColumn));
                    ascending = settings.Ascending;
                    Headers();
                    Load(Resolve(settings.Folder, null), -1, true, settings, fallback);
                }
                catch (ArgumentException) { Go(fallback); }
                catch (IOException) { Go(fallback); }
            }

            async void Load(string folder, int historyDestination, bool navigating, PanelSettings restore = null, string fallback = null)
            {
                Stop(folder);
                var request = new CancellationTokenSource();
                pending = request;
                loading = true;
                loadingDestination = folder;
                app.UpdateActions();
                string filter = restore != null ? (app.Shown("SearchRow") ? restore.Query ?? "" : "").Trim() : navigating ? "" : query.Text.Trim();
                bool hidden = app.showHidden;
                bool search = filter.Length > 0 && (restore != null ? restore.Deep : !navigating && deep);
                var keep = !navigating ? Selected().Select(row => row.FullPath).ToArray() :
                    restore != null && tabs.Count > 0 ? tabs[TabIndex].Selection : new string[0];
                itemsInfo.Text = search ? I18n.T("Vyhľadávam…") : I18n.T("Načítavam…");
                usage.Visibility = Visibility.Collapsed;
                if (listing == null) ShowEmpty(I18n.T("Načítavam priečinok…"));
                try
                {
                    var result = await Task.Run(() =>
                    {
                        var entries = FileOperations.List(folder, hidden, filter, search, request.Token);
                        request.Token.ThrowIfCancellationRequested();
                        app.folderSizes.RestoreCachedSizes(folder, entries.SizeRows);
                        foreach (var row in entries.SizeRows)
                            if (row.SizeReady) entries.IncludeSize(row);
                        return entries;
                    });
                    if (pending != request || app.closing) return;
                    if (navigating)
                    {
                        Folder = folder;
                        if (restore == null) app.Remember(folder,true);
                        ApplyMode();
                        RenderTabs();
                        HighlightDrive();
                        addressBar.ToolTip = Folder;
                        BuildBreadcrumbs();
                        DisplayLocation();
                        suppressQuery = true;
                        query.Text = restore == null || !app.Shown("SearchRow") ? "" : restore.Query ?? "";
                        suppressQuery = false;
                        if (restore != null) deep = restore.Deep;
                        typeFilter = restore == null || !app.Shown("SearchRow") ? null : I18n.LoadFilter(restore.Type);
                        HideTemporarySearch();
                        UpdateSearchMode();
                        UpdateTypeFilter();
                        if (historyDestination < 0)
                        {
                            history.RemoveRange(historyIndex + 1, history.Count - historyIndex - 1);
                            history.Add(folder);
                            historyIndex = history.Count - 1;
                        }
                        else historyIndex = historyDestination;
                    }
                    listing = result;
                    Render(keep);
                    StartSizes();
                    // Subscribe to any running work before releasing the old listing.
                    ReleaseBackgroundScan(System.IO.Path.GetPathRoot(folder));
                    if (hidden != app.showHidden)
                    {
                        loading = false;
                        Refresh();
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception error)
                {
                    if (pending != request || app.closing) return;
                    if (fallback != null && !string.Equals(folder, fallback, StringComparison.OrdinalIgnoreCase))
                    {
                        Go(fallback);
                        return;
                    }
                    app.Status(I18n.T("Priečinok sa nedá načítať: ") + error.Message);
                    if (navigating && listing != null)
                    {
                        DisplayLocation();
                        Render(keep);
                        StartSizes();
                    }
                    else
                    {
                        listing = null;
                        Files.ItemsSource = null;
                        itemsInfo.Text = I18n.T("Priečinok nie je dostupný");
                        ShowEmpty(I18n.T("Priečinok sa nedá načítať."));
                    }
                }
                finally
                {
                    if (pending == request)
                    {
                        pending = null;
                        loading = false;
                        if (!app.closing) UpdateNavigation();
                    }
                    request.Dispose();
                }
            }

            void Headers()
            {
                string[] titles = { I18n.T("Názov"), I18n.T("Veľkosť"), I18n.T("Zmenené"), I18n.T("Typ") };
                for (int i = 0; i < titles.Length; i++)
                {
                    string title = titles[i] + (i == sortColumn ? ascending ? "  ↑" : "  ↓" : "");
                    grid.Columns[i].Header = new GridViewColumnHeader { Content = title, Tag = i, ToolTip = I18n.T("Zoradiť podľa stĺpca ") + titles[i] };
                }
            }

            void Sort(object sender, RoutedEventArgs e)
            {
                var header = e.OriginalSource as GridViewColumnHeader;
                if (header == null || !(header.Tag is int)) return;
                var keep = Selected().Select(row => row.FullPath).ToArray();
                int column = (int)header.Tag;
                ascending = sortColumn == column ? !ascending : column == 0 || column == 3;
                sortColumn = column;
                Headers();
                Render(keep);
            }

            void ShowEmpty(string text)
            {
                emptyText.Text = text;
                emptyCard.Visibility = Visibility.Visible;
            }

            void Render(string[] keep)
            {
                if (listing == null) return;
                var rows = listing.Rows;
                rows.Sort(delegate(FileRow a, FileRow b)
                {
                    if (a.IsDirectory != b.IsDirectory) return a.IsDirectory ? -1 : 1;
                    int compare = sortColumn == 1 ? a.Length.CompareTo(b.Length) : sortColumn == 2 ? a.Modified.CompareTo(b.Modified) : 0;
                    if (sortColumn == 3) compare = FileOperations.StrCmpLogicalW(a.TypeText, b.TypeText);
                    if (compare == 0) compare = FileOperations.StrCmpLogicalW(a.Name, b.Name);
                    if (compare == 0) compare = StringComparer.OrdinalIgnoreCase.Compare(a.FullPath, b.FullPath);
                    return ascending ? compare : -compare;
                });
                var snapshot = (typeFilter == null ? rows : rows.Where(row => row.TypeText == typeFilter)).ToArray();
                Files.ItemsSource = snapshot;
                if (keep.Length > 0)
                {
                    var selected = new HashSet<string>(keep, StringComparer.OrdinalIgnoreCase);
                    foreach (var row in snapshot)
                        if (selected.Contains(row.FullPath)) Files.SelectedItems.Add(row);
                }
                if (snapshot.Length == 0) ShowEmpty(query.Text.Trim().Length > 0 || typeFilter != null ? I18n.T("Nenašli sa žiadne výsledky.") : I18n.T("V tomto priečinku nie sú žiadne viditeľné položky."));
                else emptyCard.Visibility = Visibility.Collapsed;
                int folders = snapshot.Count(row => row.IsDirectory);
                string summary = I18n.T("Priečinky: ") + folders + I18n.T("  ·  Súbory: ") + (snapshot.Length - folders);
                if (listing.Limited) summary += I18n.T("  ·  Prvých ") + rows.Count + I18n.T(" výsledkov");
                if (listing.Skipped > 0) summary += I18n.T("  ·  Nedostupné: ") + listing.Skipped;
                itemsInfo.Text = summary;
                itemsInfo.ToolTip = summary;
                ShowUsage();
                Selection();
            }
        }
    }
}
