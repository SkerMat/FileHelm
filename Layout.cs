using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;

namespace FileHelm
{
    internal sealed partial class Explorer
    {
        static readonly string[] SideSections={"QuickGroup","ToolsGroup","FavoritesGroup","TreeGroup"};
        static readonly string[] MinimalHidden=SideSections.Concat(new[]{"TabRow","AddressRow","SearchRow","CommandButtons"}).ToArray();
        readonly HashSet<string> hiddenSections=new HashSet<string>();
        readonly Dictionary<string,ToggleButton> switches=new Dictionary<string,ToggleButton>();
        readonly DispatcherTimer noticeTimer=new DispatcherTimer {Interval=TimeSpan.FromSeconds(3)};
        bool sidebarVisible=true;
        double savedTreeWidth;
        bool Shown(string section){return !hiddenSections.Contains(section);}
        static Visibility Show(bool on){return on?Visibility.Visible:Visibility.Collapsed;}

        void SetupLayout(SessionSettings session)
        {
            savedTreeWidth=treeWidth.Width.Value;
            var side=Find<UniformGrid>("SidebarOptions");
            var panes=Find<UniformGrid>("PaneOptions");
            AddSwitch(side,"QuickGroup","HomeIcon","Rýchly prístup");
            AddSwitch(side,"ToolsGroup","GearIcon","Nástroje");
            AddSwitch(side,"FavoritesGroup","StarIcon","Obľúbené");
            AddSwitch(side,"TreeGroup","FolderIcon","Strom priečinkov");
            AddSwitch(panes,"TabRow","TabsIcon","Karty","Ctrl + T");
            AddSwitch(panes,"DriveRow","DriveIcon","Disky");
            AddSwitch(panes,"AddressRow","AddressIcon","Adresný riadok","Ctrl + L");
            AddSwitch(panes,"SearchRow","SearchIcon","Vyhľadávanie","Ctrl + F");
            AddSwitch(panes,"SummaryRow","SummaryIcon","Súhrn položiek");
            AddSwitch(panes,"CommandButtons","KeysIcon","Spodná lišta");

            hiddenSections.UnionWith((session.HiddenSections??new string[0]).Where(s=>s!=null && switches.ContainsKey(s)));
            Find<Button>("ToggleSidebar").Click+=delegate{
                if(sidebarVisible)hiddenSections.UnionWith(SideSections);
                else hiddenSections.ExceptWith(SideSections);
                ApplyLayout();
            };
            Find<Button>("FullLayout").Click+=delegate{Preset(false);};
            Find<Button>("MinimalLayout").Click+=delegate{Preset(true);};
            Find<Button>("CloseView").Click+=delegate{viewPanel.Visibility=Visibility.Collapsed;active.Files.Focus();};
            Find<RadioButton>("LayoutPage").Checked+=delegate{SelectViewPage(false);};
            Find<RadioButton>("FilesPage").Checked+=delegate{SelectViewPage(true);};
            Find<Grid>("WorkspaceGrid").SizeChanged+=delegate{SizeSidebar();};
            noticeTimer.Tick+=delegate{noticeTimer.Stop();Find<Border>("Notice").Visibility=Visibility.Collapsed;};
            window.Closed+=delegate{noticeTimer.Stop();};
            ApplyLayout();
        }

        void SelectViewPage(bool files)
        {
            Find<StackPanel>("LayoutOptions").Visibility=Show(!files);
            Find<StackPanel>("FileOptions").Visibility=Show(files);
            Find<ScrollViewer>("ViewScroll").ScrollToTop();
            if(files)MarkMode();
        }

        void AddSwitch(Panel host,string key,string icon,string label,string shortcut=null)
        {
            string title=I18n.T(label);
            var button=new ToggleButton{Style=Style("LayoutSwitch"),Content=title,Tag=Geometry(icon)};
            if(shortcut!=null)button.ToolTip=shortcut;
            switches.Add(key,button);
            host.Children.Add(button);
            button.Click+=delegate{
                if(button.IsChecked==true)hiddenSections.Remove(key);
                else hiddenSections.Add(key);
                ApplyLayout();
            };
        }

        void Preset(bool minimal)
        {
            hiddenSections.Clear();
            if(minimal)hiddenSections.UnionWith(MinimalHidden);
            SetSinglePane(false);
            TogglePreview(false);
            ApplyLayout();
        }

        void MarkPreset()
        {
            bool two=!singlePane && !previewOn;
            foreach(string name in new[]{"FullLayout","MinimalLayout"})
            {
                bool on=two && (name=="FullLayout"?hiddenSections.Count==0:hiddenSections.SetEquals(MinimalHidden));
                var button=Find<Button>(name);
                button.SetResourceReference(Control.BorderBrushProperty,on?"Accent":"MenuLine");
                button.SetResourceReference(Control.BackgroundProperty,on?"Selected":"Surface");
                button.SetResourceReference(Control.ForegroundProperty,on?"Accent":"Text");
            }
        }

        void ApplyLayout()
        {
            foreach(var pair in switches)pair.Value.IsChecked=Shown(pair.Key);
            foreach(string name in SideSections)Find<FrameworkElement>(name).Visibility=Show(Shown(name));
            bool sidebar=SideSections.Any(Shown);
            if(sidebar!=sidebarVisible)
            {
                if(!sidebar)savedTreeWidth=treeWidth.Width.Value;
                sidebarVisible=sidebar;
                treeWidth.MinWidth=sidebar?155:0;
                treeWidth.Width=new GridLength(sidebar?savedTreeWidth:0);
                Find<Grid>("WorkspaceGrid").ColumnDefinitions[1].Width=new GridLength(sidebar?12:0);
                Find<Border>("Sidebar").Visibility=Find<GridSplitter>("TreeGrip").Visibility=Show(sidebar);
            }
            Find<Button>("ToggleSidebar").Content=I18n.T(sidebar?"Skryť všetko":"Zobraziť všetko");
            SizeSidebar();
            left.UpdateRows();right.UpdateRows();
            FitPreview();
            UpdateFooter();
            MarkPreset();
        }

        void SizeSidebar()
        {
            var links=(RowDefinition)window.FindName("LinkHeight");
            var treeRow=(RowDefinition)window.FindName("TreeHeight");
            treeRow.MinHeight=Shown("TreeGroup")?90:0;
            treeRow.Height=Shown("TreeGroup")?new GridLength(1,GridUnitType.Star):new GridLength(0);
            links.MaxHeight=Shown("TreeGroup")?Math.Max(110,Math.Min(450,Find<Grid>("WorkspaceGrid").ActualHeight-116)):double.PositiveInfinity;
            links.Height=Shown("TreeGroup")?GridLength.Auto:new GridLength(1,GridUnitType.Star);
        }

        void UpdateFooter()
        {
            bool commands=Shown("CommandButtons");
            var bar=Find<DockPanel>("TransferBar");
            bar.Margin=new Thickness(0,0,0,commands?9:0);
            Find<Viewbox>("CommandButtons").Visibility=status.Visibility=Show(commands);
            Find<Border>("CommandFooter").Visibility=Show(commands || bar.Visibility==Visibility.Visible);
            if(commands)Find<Border>("Notice").Visibility=Visibility.Collapsed;
        }

        sealed partial class Pane
        {
            void Header()
            {
                var address=Find<DockPanel>("AddressRow");
                var search=Find<Grid>("SearchRow");
                bool tabs=app.Shown("TabRow"),drives=app.Shown("DriveRow");
                bool navigation=address.Visibility==Visibility.Visible;
                bool searching=search.Visibility==Visibility.Visible;
                var header=Find<StackPanel>("PaneHeader");
                header.Visibility=Show(tabs||drives||navigation||searching);
                search.Margin=new Thickness(0,navigation?8:0,0,0);
                Find<DockPanel>("DriveRow").Margin=new Thickness(0,-2,2,navigation||searching?6:0);
            }

            internal void UpdateRows()
            {
                foreach(string key in new[]{"TabRow","DriveRow","AddressRow","SearchRow","SummaryRow"})
                    Find<FrameworkElement>(key).Visibility=Show(app.Shown(key));
                Header();
                if(!app.Shown("SearchRow") && (query.Text.Length>0 || typeFilter!=null))ClearSearch();
            }

            void ClearSearch()
            {
                suppressQuery=true;
                query.Clear();
                suppressQuery=false;
                typeFilter=null;
                UpdateTypeFilter();
                Refresh();
            }

            void HideTemporarySearch()
            {
                if(app.Shown("SearchRow") || query.Text.Length!=0 || typeFilter!=null || Find<Grid>("SearchRow").IsKeyboardFocusWithin)return;
                Find<Grid>("SearchRow").Visibility=Visibility.Collapsed;
                Header();
            }
        }
    }
}
