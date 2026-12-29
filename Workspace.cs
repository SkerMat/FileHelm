using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace FileHelm
{
    internal sealed partial class Explorer
    {
        bool singlePane;
        Button switchPanel;

        void SetSinglePane(bool single)
        {
            singlePane = single;
            switchPanel.IsEnabled=!single;
            Find<System.Windows.Controls.Primitives.ToggleButton>("SinglePane").IsChecked = single;
            MarkPreset();
            var l = Find<ContentPresenter>("LeftHost");
            var r = Find<ContentPresenter>("RightHost");
            l.Visibility = single && active == right ? Visibility.Collapsed : Visibility.Visible;
            r.Visibility = single && active == left ? Visibility.Collapsed : Visibility.Visible;
            Find<GridSplitter>("PaneDivider").Visibility = single ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumn(r, single ? 2 : 4);
            Grid.SetColumnSpan(l, single ? 3 : 1);
            Grid.SetColumnSpan(r, single ? 3 : 1);
            UpdateActions();
        }

        Window ToolWindow(string title, double width, double height)
        {
            var d = new Window {
                Title = title, Owner = window, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = Math.Min(width, SystemParameters.WorkArea.Width - 16), Height = Math.Min(height, SystemParameters.WorkArea.Height - 16),
                Background = Brush(theme == Theme.Glass ? "MenuSurface" : "Surface"), Foreground = Brush("Text"),
                FontFamily = window.FontFamily, FontSize = 13, MinWidth = 350, MinHeight = 210
            };
            d.Resources.MergedDictionaries.Add(window.Resources);
            d.SourceInitialized += delegate { DarkCaption(d); };
            d.PreviewKeyDown += (s,e) => { if (e.Key == Key.Escape) { e.Handled = true; d.Close(); } };
            return d;
        }

        Button ActionButton(string key, Action click)
        {
            var b = new Button { Style = Style("Action"), Content = I18n.T(key), Margin = new Thickness(4,0,0,0) };
            b.Click += delegate { click(); };
            return b;
        }

        sealed partial class Pane
        {
            sealed class Tab
            {
                internal PanelSettings State;
                internal string[] History = new string[0];
                internal int Index = -1;
                internal string[] Selection = new string[0];
            }
            readonly List<Tab> tabs = new List<Tab>();
            internal int TabIndex { get; private set; }

            internal void RestoreTabs(PanelSettings[] saved, int index)
            {
                tabs.Clear();
                if (saved != null)
                    foreach (var state in saved)
                        if (state != null && !string.IsNullOrEmpty(state.Folder)) tabs.Add(new Tab { State = state });
                if (tabs.Count == 0) tabs.Add(new Tab());
                TabIndex = Math.Max(0, Math.Min(index, tabs.Count-1));
            }

            void RememberTab()
            {
                if (tabs.Count == 0 || Folder == null) return;
                var tab = tabs[TabIndex];
                tab.State = SaveState();
                tab.History = history.ToArray();
                tab.Index = historyIndex;
                tab.Selection = Selected().Select(f => f.FullPath).ToArray();
            }

            internal PanelSettings[] SaveTabs()
            {
                if (!loading) RememberTab();
                return tabs.Select(t=>t.State).ToArray();
            }

            internal void NewTab(string path)
            {
                if (!Ready) return;
                var state = SaveState();
                state.Folder = path ?? Folder;
                if (path != null) { state.Query = ""; state.Type = null; state.Deep = false; }
                tabs.Insert(TabIndex + 1, new Tab { State = state });
                SelectTab(TabIndex + 1);
            }
            internal void NextTab(int delta)
            {
                if (tabs.Count > 1) SelectTab((TabIndex + tabs.Count + delta) % tabs.Count);
            }
            internal void CloseTab(int index)
            {
                if (loading || tabs.Count <= 1) return;
                if (index == TabIndex) SelectTab(index == 0 ? 1 : index - 1);
                tabs.RemoveAt(index);
                if (index < TabIndex) TabIndex--;
                RenderTabs();
            }
            void SelectTab(int index)
            {
                if (index == TabIndex || loading) return;
                RememberTab();
                TabIndex = index;
                var next = tabs[index];
                history.Clear();
                history.AddRange(next.History);
                historyIndex = next.Index;
                string fallback = Folder ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                var state = next.State;
                CloseAddressMenu();
                DisplayLocation();
                sortColumn = Math.Max(0, Math.Min(3, state.SortColumn));
                ascending = state.Ascending;
                Headers();
                Load(state.Folder, historyIndex, true, state, fallback);
                Files.Focus();
            }

            void RenderTabs()
            {
                if (tabs.Count == 0) return;
                var strip = Find<StackPanel>("Tabs");
                strip.Children.Clear();
                for (int i=0; i<tabs.Count; ++i)
                {
                    int index = i;
                    bool current = i == TabIndex;
                    var path = current ? Folder : tabs[i].State == null ? null : tabs[i].State.Folder;
                    if (string.IsNullOrEmpty(path)) path = Folder ?? "";
                    string name = Path.GetFileName(path);
                    if (string.IsNullOrEmpty(name)) name = path;
                    var tile = new StackPanel { Orientation = Orientation.Horizontal };
                    var label = new TextBlock { Text = name, MaxWidth = 128, TextTrimming = TextTrimming.CharacterEllipsis,
                        VerticalAlignment = VerticalAlignment.Center, FontSize = 12, FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal };
                    var open = new Button { Style = app.Style("Crumb"), Content = label, ToolTip = path, Padding = new Thickness(9,0,8,0) };
                    AutomationProperties.SetName(open,path);
                    open.SetResourceReference(Control.ForegroundProperty, current ? "Accent" : "Muted");
                    open.Click += delegate { SelectTab(index); };
                    tile.Children.Add(open);
                    if (tabs.Count > 1)
                    {
                        var close = new Button { Content = "×", Style = app.Style("Crumb"), FontSize = 15, Width=22,
                            ToolTip = I18n.T("Zavrieť kartu (Ctrl+W)") };
                        close.Click += delegate { CloseTab(index); };
                        tile.Children.Add(close);
                    }
                    var box = new Border { Child = tile, CornerRadius = new CornerRadius(6), Margin = new Thickness(0,0,4,0) };
                    box.SetResourceReference(Border.BackgroundProperty, current ? "BadgeFill" : "Inset");
                    box.MouseDown += (s,e) => { if (e.ChangedButton == MouseButton.Middle) { e.Handled = true; CloseTab(index); } };
                    strip.Children.Add(box);
                    if (current) box.Loaded += delegate { box.BringIntoView(); };
                }
            }

            Point dragStart;
            FileRow dragRow;
            bool deferSelection;
            ListViewItem hover;
            void SetHover(ListViewItem item)
            {
                if (hover==item) return;
                if (hover!=null) hover.ClearValue(FrameworkElement.TagProperty);
                hover=item;
                if (item!=null) item.Tag="DropTarget";
            }

            void SetupWorkspace()
            {
                Find<Button>("AddTab").Click += delegate { NewTab(null); };
                var scroll = Find<ScrollViewer>("TabScroll");
                scroll.PreviewMouseWheel += (s,e) => {scroll.ScrollToHorizontalOffset(scroll.HorizontalOffset - e.Delta); e.Handled=true;};
                Files.PreviewMouseLeftButtonDown += (s,e) =>
                {
                    var item = ItemsControl.ContainerFromElement(Files,e.OriginalSource as DependencyObject) as ListViewItem;
                    dragRow = item == null ? null : item.Content as FileRow;
                    dragStart = e.GetPosition(Files);
                    deferSelection = item!=null && item.IsSelected && Files.SelectedItems.Count>1 &&
                        Keyboard.Modifiers==ModifierKeys.None && e.ClickCount==1;
                    if(deferSelection)e.Handled=true;
                };
                Files.PreviewMouseLeftButtonUp += delegate
                {
                    if(deferSelection && dragRow!=null) Files.SelectedItem=dragRow;
                    deferSelection=false;
                    dragRow=null;
                };
                Files.PreviewMouseMove += (s,e) =>
                {
                    if (e.LeftButton!=MouseButtonState.Pressed) { dragRow=null; return; }
                    if (dragRow==null || !Ready || app.working) return;
                    var delta=e.GetPosition(Files)-dragStart;
                    if (Math.Abs(delta.X)<SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y)<SystemParameters.MinimumVerticalDragDistance) return;
                    var selected=Selected();
                    if (!selected.Contains(dragRow)) selected=new[]{dragRow};
                    dragRow=null; deferSelection=false;
                    var paths=selected.Select(f=>f.FullPath).ToArray();
                    var data=new DataObject(DataFormats.FileDrop,paths);
                    try
                    {
                        var effect=DragDrop.DoDragDrop(Files,data,DragDropEffects.Copy|DragDropEffects.Move);
                        if (effect==DragDropEffects.Move && !app.working) Refresh();
                    }
                    catch (System.Runtime.InteropServices.ExternalException ex) { app.Status(ex.Message); }
                };
                var area = (Grid)Files.Parent;
                area.AllowDrop = true;
                area.Background = Brushes.Transparent;
                area.PreviewDragOver += (s,e) => HandleDrag(e,false);
                area.PreviewDragLeave += delegate { SetHover(null); };
                area.PreviewDrop += (s,e) => HandleDrag(e,true);
            }

            void HandleDrag(DragEventArgs e, bool drop)
            {
                e.Handled=true;
                e.Effects=DragDropEffects.None;
                try
                {
                    if (!Ready || app.working || !e.Data.GetDataPresent(DataFormats.FileDrop,false)) { SetHover(null);return; }
                    var paths=e.Data.GetData(DataFormats.FileDrop,false) as string[];
                    if (paths==null || paths.Length==0) return;
                    var item=ItemsControl.ContainerFromElement(Files,e.OriginalSource as DependencyObject) as ListViewItem;
                    var row=item==null?null:item.Content as FileRow;
                    bool folder=row!=null && row.IsDirectory;
                    string target=folder?row.FullPath:Folder;
                    var effect=DropEffect(paths,target,e.KeyStates,e.AllowedEffects);
                    SetHover(!drop && folder && effect!=DragDropEffects.None ? item : null);
                    if (!drop) {e.Effects=effect;return;}
                    if (effect==DragDropEffects.None) return;
                    // FileHelm performs the transfer. Never ask an external source to delete
                    // its data before the background operation has actually succeeded.
                    app.Activate(this);
                    app.StartTransfer(paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),target,effect==DragDropEffects.Move,null);
                    e.Effects=e.AllowedEffects & DragDropEffects.Copy;
                }
                catch(Exception ex){ app.Status(ex.Message); }
                finally { if(drop) SetHover(null); }
            }

            internal static DragDropEffects DropEffect(string[] paths,string target,DragDropKeyStates keys,DragDropEffects allowed)
            {
                if (paths.Length==0 || paths.Any(p=>string.IsNullOrWhiteSpace(p) || !Path.IsPathRooted(p) ||
                    string.Equals(p,target,StringComparison.OrdinalIgnoreCase) || target.StartsWith(p.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)))
                    return DragDropEffects.None;
                bool copy=(keys & DragDropKeyStates.ControlKey)!=0;
                bool move=(keys & DragDropKeyStates.ShiftKey)!=0;
                if (copy && move) return DragDropEffects.None;
                if (!copy && !move) move=(allowed & DragDropEffects.Move)!=0 && paths.All(p=>string.Equals(Path.GetPathRoot(p),Path.GetPathRoot(target),StringComparison.OrdinalIgnoreCase));
                if (move && paths.All(p=>string.Equals(Path.GetDirectoryName(p),target,StringComparison.OrdinalIgnoreCase))) return DragDropEffects.None;
                return allowed & (move?DragDropEffects.Move:DragDropEffects.Copy);
            }
        }
    }
}
