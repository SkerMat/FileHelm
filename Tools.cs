using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading;
using System.Threading.Tasks;

namespace FileHelm
{
    internal sealed partial class Explorer
    {
        readonly List<Visit> recent = new List<Visit>();
        bool noHistory;

        void SetupTools(SessionSettings session)
        {
            noHistory=session.NoHistory;
            if(!noHistory && session.Recent!=null)
                recent.AddRange(session.Recent.Where(v=>v!=null && !string.IsNullOrEmpty(v.Path)).Take(150));
            ToolLink("HistoryIcon","História",ShowVisits);
            ToolLink("SwapIcon","Porovnať panely",ComparePanels);
            ToolLink("CopyIcon","Duplikáty",FindDuplicates);
            ToolLink("SpaceIcon","Analýza miesta",AnalyzeSpace);
            SetupPreview(session);
        }

        void ToolLink(string icon,string title,Action click)
        {
            var button=new Button {Style=Style("Side"),MinHeight=27,Content=LabeledIcon(icon,I18n.T(title),null,"Accent"),ToolTip=I18n.T(title)};
            button.Click+=delegate { if(!working) click(); };
            Find<StackPanel>("Tools").Children.Add(button);
        }

        void Remember(string path,bool folder)
        {
            if(noHistory)return;
            var visit=recent.FirstOrDefault(v=>string.Equals(v.Path,path,StringComparison.OrdinalIgnoreCase));
            if(visit==null)visit=new Visit{Path=path};
            else recent.Remove(visit);
            visit.Folder=folder;
            visit.Count++;
            recent.Insert(0,visit);
            if(recent.Count>150) recent.RemoveAt(150);
        }

        TextBlock LabelText(string title,bool large=false)
        {
            return new TextBlock {Text=title,FontSize=large?16:12,FontWeight=large?FontWeights.SemiBold:FontWeights.Normal,
                Foreground=Brush(large?"Text":"Muted"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(4,5,4,8)};
        }

        void ShowVisits()
        {
            var d=ToolWindow(I18n.T("História"),740,560);
            var root=new DockPanel{Margin=new Thickness(16)};
            var top=new WrapPanel();
            DockPanel.SetDock(top,Dock.Top); root.Children.Add(top);
            var bottom=new WrapPanel{Margin=new Thickness(0,12,0,0)};
            DockPanel.SetDock(bottom,Dock.Bottom);root.Children.Add(bottom);
            var list=new StackPanel();
            root.Children.Add(new ScrollViewer{Content=list,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
            var enabled=new CheckBox{Content=I18n.T("Ukladať históriu"),IsChecked=!noHistory,Foreground=Brush("Text"),Margin=new Thickness(6,7,12,5)};
            enabled.Click+=delegate{noHistory=enabled.IsChecked!=true;};
            bottom.Children.Add(enabled);
            int mode=0;
            Action draw=delegate{
                list.Children.Clear();
                if(mode==3)
                {
                    foreach(var description in journal.History())list.Children.Add(LabelText(description));
                    if(list.Children.Count==0)list.Children.Add(LabelText(I18n.T("Žiadne položky")));
                    return;
                }
                IEnumerable<Visit> entries=recent;
                if(mode==1) entries=recent.Where(v=>v.Folder).OrderByDescending(v=>v.Count);
                if(mode==2) entries=recent.Where(v=>!v.Folder);
                foreach(var visit in entries)
                {
                    var row=new Button{Style=Style("Side"),ToolTip=visit.Path,
                        Content=LabeledIcon(visit.Folder?"FolderIcon":"FileIcon",(mode==1?visit.Count+"×   ":"")+visit.Path,null,"Accent")};
                    row.Click+=delegate{
                        d.Close();
                        try{
                            if(visit.Folder) active.Go(visit.Path);
                            else if(FileOperations.CanExtract(Path.GetExtension(visit.Path).ToLowerInvariant())){Remember(visit.Path,false);BrowseArchive(visit.Path);}
                            else OpenFile(new FileRow(new FileInfo(visit.Path)));
                        }catch(Exception ex){Status(ex.Message);}
                    };
                    list.Children.Add(row);
                }
                if(list.Children.Count==0)list.Children.Add(LabelText(I18n.T("Žiadne položky")));
            };
            foreach(string key in new[]{"Nedávne","Časté priečinky","Súbory","Operácie"})
            {
                int index=top.Children.Count;
                var b=ActionButton(key,delegate{mode=index;draw();});
                b.Margin=new Thickness(4,0,0,9);
                top.Children.Add(b);
            }
            bottom.Children.Add(ActionButton("Vymazať históriu",delegate{recent.Clear();journal.Barrier();draw();}));
            bottom.Children.Add(ActionButton("Zavrieť",()=>d.Close()));
            d.Content=root;draw();d.ShowDialog();
        }

        // All analysis windows run their scans off the UI thread and cancel on close.
        sealed class Report
        {
            internal Window Dialog;
            internal WrapPanel Actions=new WrapPanel(), Options=new WrapPanel();
            internal DockPanel Layout=new DockPanel {Margin=new Thickness(15)};
            internal TextBlock Summary;
            internal ContentControl Body=new ContentControl{HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
            internal CancellationTokenSource Request;
            internal bool Scanning;
            internal Report(Explorer app,string key)
            {
                Dialog=app.ToolWindow(I18n.T(key),1020,680);
                Dialog.Content=Layout;
                Summary=app.LabelText("");
                DockPanel.SetDock(Options,Dock.Top); Layout.Children.Add(Options);
                DockPanel.SetDock(Summary,Dock.Top); Layout.Children.Add(Summary);
                Actions.Margin=new Thickness(0,12,0,0);
                DockPanel.SetDock(Actions,Dock.Bottom); Layout.Children.Add(Actions);
                Actions.Children.Add(app.ActionButton("Zavrieť",()=>Dialog.Close()));
                Layout.Children.Add(Body);
                Dialog.Closed+=delegate {if(Request!=null)Request.Cancel();};
            }

            internal async void Scan<T>(Func<CancellationToken,T> scan,Action<T> show)
            {
                if(Request!=null)Request.Cancel();
                var source=Request=new CancellationTokenSource();
                Scanning=true;
                Summary.Text=I18n.T("Vyhľadávam…");
                Body.Content=null;
                try
                {
                    var result=await Task.Run(()=>scan(source.Token));
                    if(!source.IsCancellationRequested)show(result);
                }
                catch(OperationCanceledException){}
                catch(Exception error){if(!source.IsCancellationRequested)Summary.Text=error.Message;}
                finally{if(Request==source)Scanning=false;}
            }
        }

        ListView Table(params string[] columns)
        {
            var grid=new GridView();
            var items=new ListView{View=grid,Background=Brush("Inset"),Foreground=Brush("Text"),BorderThickness=new Thickness(0),
                ItemContainerStyle=Style("FileRowStyle"),AlternationCount=2};
            grid.ColumnHeaderContainerStyle=Style("FileHeader");
            foreach(string column in columns)
            {
                var parts=column.Split('|');
                grid.Columns.Add(new GridViewColumn{Header=I18n.T(parts[0]),Width=int.Parse(parts[1]),
                    DisplayMemberBinding=new System.Windows.Data.Binding(parts[2])});
            }
            return items;
        }
    }
}
