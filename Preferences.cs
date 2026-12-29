using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace FileHelm
{
    internal sealed partial class Explorer
    {
        Grid preferences;
        Button settingsButton, permanent;
        bool changingLanguage;
        readonly List<string> favorites = new List<string>();

        SessionSettings CaptureSession()
        {
            var bounds = window.RestoreBounds;
            return new SessionSettings
            {
                Left = left.SaveState(), Right = right.SaveState(), Expanded = expanded.ToArray(),
                LeftTabs = left.SaveTabs(), RightTabs = right.SaveTabs(),
                LeftTab = left.TabIndex, RightTab = right.TabIndex, SinglePane = singlePane,
                CheckUpdates = Find<CheckBox>("AutoUpdates").IsChecked == true,
                Programs = programs.Select(p => new PreferredProgram { Extension = p.Key, Key = p.Value }).ToArray(),
                RightActive = active == right, Light = theme == Theme.Light, Glass = theme == Theme.Glass,
                Accent = accent.Id, Language = I18n.Code, Favorites = favorites.ToArray(),
                FileList = CurrentFileView(), NoHistory = noHistory, Recent = recent.ToArray(),
                SidePreview = previewOn, PreviewWidth = previewWidth, Views = views.ToArray(),
                GlassTransparency = (int)glassLevel.Value, ShowHidden = showHidden,
                LightGlass = glassLight.IsChecked == true, GlassBlur = (int)blurMode,
                GlassTint = (int)tintLevel.Value, GlassPanels = (int)panelLevel.Value,
                HiddenSections = hiddenSections.ToArray(),
                TreeWidth = sidebarVisible ? treeWidth.Width.Value : savedTreeWidth, WindowWidth = bounds.Width, WindowHeight = bounds.Height,
                Maximized = window.WindowState == WindowState.Maximized
            };
        }

        void ChangeLanguage(string language)
        {
            if (working || changingLanguage || language == I18n.Code) return;
            var state = CaptureSession();
            state.Language = language;
            string previous = I18n.Code;
            try
            {
                var replacement = new Explorer(new string[0], state);
                if (window.WindowState == WindowState.Normal)
                {
                    replacement.window.WindowStartupLocation = WindowStartupLocation.Manual;
                    replacement.window.Left = window.Left;
                    replacement.window.Top = window.Top;
                }
                replacement.window.Show();
                Application.Current.MainWindow = replacement.window;
                changingLanguage = true;
                state.Save();
                window.Close();
            }
            catch (Exception error)
            {
                I18n.Select(previous);
                Dialog(I18n.T("Operácia sa nedokončila"), error.Message, I18n.T("Zavrieť"));
            }
        }

        void SetupPreferences(StackPanel toolbar)
        {
            preferences = Find<Grid>("Preferences");
            settingsButton = AddButton(toolbar, "GearIcon", null, null, TogglePreferences);
            settingsButton.Margin = new Thickness(0);
            settingsButton.ToolTip = I18n.T("Nastavenia");
            AutomationProperties.SetName(settingsButton, I18n.T("Nastavenia"));
            foreach (var language in I18n.Languages)
            {
                var row = new DockPanel();
                var flag = new Image { Width = 24, Height = 16, Source = I18n.Flag(language.Key), Margin = new Thickness(0,0,12,0) };
                row.Children.Add(flag);
                if (language.Key == I18n.Code)
                {
                    var check = Icon("CheckIcon", 14, "Accent");
                    DockPanel.SetDock(check, Dock.Right);
                    row.Children.Add(check);
                }
                row.Children.Add(new TextBlock { Text = language.Value, VerticalAlignment = VerticalAlignment.Center });
                var choice = new Button { Style = Style("Side"), Content = row, Tag = language.Key,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(choice, language.Value);
                if (language.Key == I18n.Code) choice.SetResourceReference(Control.BackgroundProperty, "Selected");
                choice.Click += delegate { ChangeLanguage(language.Key); };
                Find<StackPanel>("Languages").Children.Add(choice);
            }
            Find<Button>("FolderHandler").Click += delegate
            {
                try
                {
                    bool enable = !FolderHandler.Enabled;
                    if (!Dialog(I18n.T("Otváranie priečinkov"), enable
                        ? I18n.T("Otvárať priečinky vo FileHelme? Pred presunutím alebo odstránením programu túto voľbu vypnite.")
                        : I18n.T("Obnoviť pôvodný spôsob otvárania priečinkov?"), enable ? I18n.T("Zapnúť") : I18n.T("Obnoviť"))) return;
                    FolderHandler.Set(enable);
                    Status(enable ? I18n.T("Priečinky sa otvárajú vo FileHelme.") : I18n.T("Pôvodné nastavenie bolo obnovené."));
                }
                catch (Exception error) { Dialog(I18n.T("Operácia sa nedokončila"), error.Message, I18n.T("Zavrieť")); }
            };
        }

        void TogglePreferences()
        {
            if (preferences.IsVisible) { preferences.Visibility = Visibility.Collapsed; return; }
            themePanel.Visibility = viewPanel.Visibility = Visibility.Collapsed;
            var handler = Find<Button>("FolderHandler");
            try
            {
                handler.Content = FolderHandler.Enabled ? I18n.T("Obnoviť pôvodné nastavenie") : I18n.T("Nastaviť FileHelm ako predvolený");
                handler.IsEnabled = true;
            }
            catch (Exception error) { handler.IsEnabled = false; Status(error.Message); }
            foreach (Button choice in Find<StackPanel>("Languages").Children) choice.IsEnabled = !working;
            preferences.Visibility = Visibility.Visible;
        }

        bool IsFavorite(string path) { return favorites.Contains(path, StringComparer.OrdinalIgnoreCase); }

        void ToggleFavorites()
        {
            var selection = active.Selected();
            if (working || !active.Ready || selection.Length == 0) return;
            bool remove = selection.All(item => IsFavorite(item.FullPath));
            foreach (var item in selection)
            {
                if (remove) favorites.RemoveAll(p => string.Equals(p, item.FullPath, StringComparison.OrdinalIgnoreCase));
                else if (!IsFavorite(item.FullPath)) favorites.Add(item.FullPath);
            }
            RenderFavorites();
            Status(remove ? I18n.T("Odstránené z obľúbených.") : I18n.T("Pridané medzi obľúbené."));
        }

        void UpdateFavorites(string oldPath, string newPath)
        {
            window.Dispatcher.BeginInvoke(new Action(delegate
            {
                if (closing) return;
                bool changed = false;
                for (int i = favorites.Count - 1; i >= 0; i--)
                {
                    string path = favorites[i];
                    if (!path.Equals(oldPath, StringComparison.OrdinalIgnoreCase) &&
                        !path.StartsWith(oldPath + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                    if (newPath == null) favorites.RemoveAt(i);
                    else favorites[i] = newPath + path.Substring(oldPath.Length);
                    changed = true;
                }
                if (changed) RenderFavorites();
            }));
        }

        void RenderFavorites()
        {
            var list = Find<StackPanel>("Favorites");
            list.Children.Clear();
            if (favorites.Count == 0)
                list.Children.Add(new TextBlock { Text = I18n.T("Pridajte položku pravým kliknutím."), FontSize = 11,
                    Foreground = Brush("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(7,3,3,3) });
            foreach (string path in favorites)
            {
                string name = Path.GetFileName(path);
                var row = new DockPanel();
                var remove = new Button { Style = Style("Crumb"), Content = "×", FontSize = 16, Width = 25,
                    ToolTip = I18n.T("Odobrať z obľúbených") };
                AutomationProperties.SetName(remove, I18n.T("Odobrať z obľúbených") + " " + name);
                remove.Click += delegate { favorites.Remove(path); RenderFavorites(); };
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                var label = new DockPanel();
                var star = Icon("StarIcon", 14, "FolderTint");
                star.Margin = new Thickness(0,0,7,0);
                label.Children.Add(star);
                label.Children.Add(new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
                var link = new Button { Style = Style("Side"), ToolTip = path, Content = label,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(link, name);
                link.Click += delegate
                {
                    try
                    {
                        if (Directory.Exists(path)) active.Go(path);
                        else if (File.Exists(path)) OpenFile(new FileRow(new FileInfo(path)));
                        else Dialog(I18n.T("Položka už nie je dostupná."), path, I18n.T("Zavrieť"));
                    }
                    catch (Exception error) { Dialog(I18n.T("Súbor sa nepodarilo otvoriť"), error.Message, I18n.T("Zavrieť")); }
                };
                row.Children.Add(link);
                list.Children.Add(row);
            }
        }

        void DeletePermanently()
        {
            var items = active.Selected();
            if (working || !active.Ready || items.Length == 0) return;
            string warning = I18n.T("Položky sa nepresunú do Koša. Túto akciu nemožno vrátiť späť.")
                + Environment.NewLine + I18n.T("Počet vybraných položiek: ") + items.Length + Environment.NewLine
                + string.Join(Environment.NewLine, items.Select(i => i.FullPath));
            if (ShowDialog(I18n.T("Trvalo vymazať"), warning, null, I18n.T("Trvalo vymazať"), null, true) == null) return;
            Run(I18n.T("Trvalo odstraňujem položky…"), () => PerItem(items.OrderByDescending(i => i.FullPath.Length), i => i.Name, row =>
            {
                try { FileOperations.DeletePermanently(row.FullPath); journal.Barrier(); UpdateFavorites(row.FullPath, null); }
                finally { folderSizes.Invalidate(row.FullPath, true); }
            }, I18n.T("Trvalo odstránené položky:")));
        }
    }
}
