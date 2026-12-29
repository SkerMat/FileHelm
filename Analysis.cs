using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Data;
using System.Windows.Documents;

namespace FileHelm
{
    internal sealed partial class Inventory
    {
        internal int Skipped;
        internal string Notes { get{return Skipped==0?"":"   ·   "+I18n.T("Preskočené:")+" "+Skipped;} }
        internal static readonly StringComparer Paths=StringComparer.OrdinalIgnoreCase;

        internal void Walk(string root,bool hidden,CancellationToken cancel,Action<FileSystemInfo> visit)
        {
            var stack=new Stack<DirectoryInfo>();
            stack.Push(new DirectoryInfo(root));
            while(stack.Count>0)
            {
                cancel.ThrowIfCancellationRequested();
                var dir=stack.Pop();
                try
                {
                    foreach(var item in dir.EnumerateFileSystemInfos())
                    {
                        cancel.ThrowIfCancellationRequested();
                        if(!hidden && (item.Attributes&(FileAttributes.Hidden|FileAttributes.System))!=0)continue;
                        if(item.Attributes.HasFlag(FileAttributes.ReparsePoint)){Skipped++;continue;}
                        if(item is DirectoryInfo)stack.Push((DirectoryInfo)item);
                        visit(item);
                    }
                }
                catch(IOException){if(Paths.Equals(root,dir.FullName))throw;Skipped++;}
                catch(UnauthorizedAccessException){if(Paths.Equals(root,dir.FullName))throw;Skipped++;}
            }
        }

        internal static string Hash(string path,CancellationToken token)
        {
            using(var h=SHA256.Create())
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,FileOptions.SequentialScan))
            {
                var bytes=new byte[131072];int n;
                while((n=stream.Read(bytes,0,bytes.Length))!=0){
                    token.ThrowIfCancellationRequested();
                    h.TransformBlock(bytes,0,n,null,0);
                }
                h.TransformFinalBlock(bytes,0,0);
                return Convert.ToBase64String(h.Hash);
            }
        }

        internal sealed class Difference
        {
            internal FileSystemInfo Left,Right;
            internal string LeftHash,RightHash;
            public string Relative {get;set;}
            public string State {get;set;}
            public string Color {get;set;}
            public string A {get{return Info(Left);}}
            public string B {get{return Info(Right);}}
            static string Info(FileSystemInfo f)
            {
                return f==null?"—":f is DirectoryInfo?I18n.T("Priečinok"):
                    FileRow.FormatSize(((FileInfo)f).Length)+"  ·  "+f.LastWriteTime.ToString("yyyy-MM-dd HH:mm");
            }
            internal bool Eligible(bool reverse)
            {
                return (reverse?Right:Left)!=null && (Right==null || Left==null || (Left is FileInfo && Right is FileInfo));
            }
        }

        internal List<Difference> Compare(string left,string right,bool hidden,CancellationToken token)
        {
            var map=new Dictionary<string,Difference>(Paths);
            foreach(string root in new[]{left,right})
            {
                string prefix=root.TrimEnd('\\')+"\\";
                Walk(root,hidden,token,item=>{
                    string relative=item.FullName.Substring(prefix.Length);
                    Difference entry;
                    if(!map.TryGetValue(relative,out entry))map.Add(relative,entry=new Difference{Relative=relative});
                    if(root==left)entry.Left=item;else entry.Right=item;
                });
            }
            var result=new List<Difference>();
            foreach(var pair in map.Values)
            {
                token.ThrowIfCancellationRequested();
                var a=pair.Left;var b=pair.Right;
                if(a==null || b==null){pair.Color="#159A66";pair.State=I18n.T(a==null?"Iba vpravo":"Iba vľavo");}
                else if(a is DirectoryInfo && b is DirectoryInfo)continue;
                else if(!(a is FileInfo && b is FileInfo)){pair.Color="#D35252";pair.State=I18n.T("Konflikt typu");}
                else
                {
                    bool sizes=((FileInfo)a).Length!=((FileInfo)b).Length;
                    if(!sizes)
                    {
                        try{pair.LeftHash=Hash(a.FullName,token);pair.RightHash=Hash(b.FullName,token);}
                        catch(IOException){Skipped++;continue;}
                        catch(UnauthorizedAccessException){Skipped++;continue;}
                        if(pair.LeftHash==pair.RightHash && a.LastWriteTimeUtc==b.LastWriteTimeUtc)continue;
                    }
                    bool diff=!sizes && pair.LeftHash!=pair.RightHash;
                    pair.Color=diff?"#E05A56":"#CA9516";
                    pair.State=I18n.T(diff?"Odlišný obsah":sizes?"Veľkosť":"Zmenené");
                }
                result.Add(pair);
            }
            return result.OrderBy(p=>p.Relative,Paths).ToList();
        }

        internal static void RequireUnchanged(FileSystemInfo item,string hash)
        {
            var current=new FileInfo(item.FullName);
            if(!current.Exists || current.Attributes.HasFlag(FileAttributes.ReparsePoint) ||
                current.LastWriteTimeUtc!=item.LastWriteTimeUtc || current.Length!=((FileInfo)item).Length ||
                (hash!=null && Hash(item.FullName,CancellationToken.None)!=hash))
                throw new IOException(I18n.T("Položka sa zmenila: ")+item.FullName);
        }

        internal static void SafeFolder(string path)
        {
            for(var p=new DirectoryInfo(path);p!=null;p=p.Parent)
                if(!p.Exists || p.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    throw new IOException(I18n.T("Skontrolujte položky:")+" "+p.FullName);
        }

        internal static void Sync(Difference entry,string destination,bool reverse)
        {
            var source=reverse?entry.Right:entry.Left;
            var target=reverse?entry.Left:entry.Right;
            string output=Path.Combine(destination,entry.Relative);
            string parent=Path.GetDirectoryName(output);
            SafeFolder(parent);
            SafeFolder(Path.GetDirectoryName(source.FullName));
            if(source is DirectoryInfo)
            {
                if(!Directory.Exists(source.FullName) || File.Exists(output) || Directory.Exists(output))throw new IOException(output);
                Directory.CreateDirectory(output);return;
            }
            RequireUnchanged(source,reverse?entry.RightHash:entry.LeftHash);
            if(target!=null)RequireUnchanged(target,null);
            FileOperations.SyncFile(source.FullName,output,target!=null,delegate{
                SafeFolder(parent);
                RequireUnchanged(source,null);
                if(target!=null)RequireUnchanged(target,reverse?entry.LeftHash:entry.RightHash);
            });
        }

        internal sealed class Match
        {
            internal FileInfo File;
            internal string Digest;
            public int Group {get;set;}
            public string Location {get{return File.FullName;}}
            public string Size {get{return FileRow.FormatSize(File.Length);}}
            public string Date {get{return File.LastWriteTime.ToString("g",I18n.Culture);}}
        }

        internal List<Match> Duplicates(string[] roots,int mode,bool hidden,CancellationToken token)
        {
            var files=new Dictionary<string,FileInfo>(Paths);
            foreach(var root in roots)Walk(root,hidden,token,f=>{if(f is FileInfo)files[f.FullName]=(FileInfo)f;});
            var sets=files.Values.GroupBy(f=>mode==1?f.Name:f.Length.ToString(),Paths).Where(g=>g.Count()>1);
            var results=new List<Match>();
            int group=0;
            foreach(var set in sets)
            {
                token.ThrowIfCancellationRequested();
                var candidates=new List<Match>();
                foreach(var f in set)
                {
                    try{candidates.Add(new Match{File=f,Digest=mode==0?Hash(f.FullName,token):null});}
                    catch(IOException){Skipped++;}
                    catch(UnauthorizedAccessException){Skipped++;}
                }
                foreach(var matches in candidates.GroupBy(m=>m.Digest).Where(g=>g.Count()>1))
                {
                    group++;
                    foreach(var match in matches.OrderBy(m=>m.Location,Paths)){match.Group=group;results.Add(match);}
                }
            }
            return results;
        }

        internal static void VerifyCopies(Match keep,Match remove)
        {
            if(keep.Digest==null || keep.Digest!=remove.Digest || Paths.Equals(keep.Location,remove.Location))
                throw new IOException(I18n.T("Skontrolujte položky:")+" "+remove.Location);
            SafeFolder(keep.File.DirectoryName);SafeFolder(remove.File.DirectoryName);
            RequireUnchanged(keep.File,keep.Digest);RequireUnchanged(remove.File,remove.Digest);
        }

        internal sealed class Usage
        {
            public string Name {get;set;}
            public string Location {get;set;}
            public bool Folder {get;set;}
            public long Bytes {get;set;}
            public string Size {get{return FileRow.FormatSize(Bytes);}}
        }
        internal readonly Dictionary<string,Usage> Children=new Dictionary<string,Usage>(Paths);
        internal readonly Dictionary<string,Usage> Types=new Dictionary<string,Usage>(Paths);
        internal readonly List<Usage> Top=new List<Usage>();
        internal long Bytes;
    }

    internal sealed partial class Explorer
    {
        void ComparePanels()
        {
            if(singlePane || !left.Ready || !right.Ready){Status(I18n.T("Otvorte dva rôzne priečinky."));return;}
            string a=left.Folder,b=right.Folder;
            if((a.TrimEnd('\\')+"\\").StartsWith(b.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase) ||
                (b.TrimEnd('\\')+"\\").StartsWith(a.TrimEnd('\\')+"\\",StringComparison.OrdinalIgnoreCase)){
                Status(I18n.T("Otvorte dva rôzne priečinky."));return;
            }
            var view=new Report(this,"Porovnať panely");
            view.Options.Children.Add(LabelText(a+"    ⇄    "+b,true));
            var inventory=new Inventory();
            var table=Table("Rozdiel|160|State","Cesta|330|Relative","Ľavý panel|226|A","Pravý panel|226|B");
            var column=((GridView)table.View).Columns[0];column.DisplayMemberBinding=null;
            var cell=new FrameworkElementFactory(typeof(TextBlock));
            cell.SetBinding(TextBlock.ForegroundProperty,new Binding("Color"));
            cell.SetBinding(TextBlock.TextProperty,new Binding("State"));
            cell.SetValue(TextBlock.FontWeightProperty,FontWeights.SemiBold);
            column.CellTemplate=new DataTemplate{VisualTree=cell};
            bool hidden=showHidden;
            view.Scan(t=>inventory.Compare(a,b,hidden,t),diffs=>{
                view.Body.Content=table;table.ItemsSource=diffs;
                view.Summary.Text=I18n.T("Rozdiel")+" · "+diffs.Count+inventory.Notes+"    "+I18n.T("Bez výberu sa použijú všetky rozdiely. Cieľové súbory navyše zostanú zachované.");
                foreach(bool reverse in new[]{false,true})
                {
                    string dest=reverse?a:b;
                    var button=ActionButton(reverse?"← Doľava":"Doprava →",delegate{
                        var rows=table.SelectedItems.Count==0?diffs.AsEnumerable():table.SelectedItems.Cast<Inventory.Difference>();
                        var chosen=new HashSet<Inventory.Difference>(rows.Where(p=>p.Eligible(reverse)));
                        if(table.SelectedItems.Count>0)
                        {
                            var parents=new HashSet<string>(Inventory.Paths);
                            foreach(var selected in chosen)
                                for(var path=Path.GetDirectoryName(selected.Relative);!string.IsNullOrEmpty(path);path=Path.GetDirectoryName(path))
                                    parents.Add(path);
                            foreach(var entry in diffs)
                                if(parents.Contains(entry.Relative) && entry.Eligible(reverse))chosen.Add(entry);
                        }
                        var plan=chosen.OrderBy(p=>p.Relative.Length).ToArray();
                        if(plan.Length==0)return;
                        var confirm=ToolWindow(I18n.T("Synchronizovať"),760,500);
                        confirm.Owner=view.Dialog;
                        var box=new DockPanel{Margin=new Thickness(14)};
                        var prompt=LabelText(dest+"\n"+I18n.T("Počet položiek: ")+plan.Length+"   ·   "+I18n.T("Prepísať")+" "+plan.Count(p=>p.Left!=null&&p.Right!=null),true);
                        DockPanel.SetDock(prompt,Dock.Top);box.Children.Add(prompt);
                        var actions=new WrapPanel{Margin=new Thickness(0,10,0,0)};
                        actions.Children.Add(ActionButton("Zrušiť",()=>confirm.Close()));
                        actions.Children.Add(ActionButton("Synchronizovať",()=>confirm.DialogResult=true));
                        DockPanel.SetDock(actions,Dock.Bottom);box.Children.Add(actions);
                        var changes=Table("Rozdiel|150|State","Cesta|540|Relative");changes.ItemsSource=plan;
                        box.Children.Add(changes);confirm.Content=box;
                        if(confirm.ShowDialog()!=true)return;
                        view.Dialog.Close();
                        Run(I18n.T("Synchronizovať"),delegate{
                            try{
                                journal.Barrier();
                                return PerItem(plan,p=>p.Relative,p=>Inventory.Sync(p,dest,reverse),I18n.T("Skopírované položky:"));
                            }finally{folderSizes.Invalidate(dest,true);}
                        });
                    });
                    button.IsEnabled=diffs.Any(p=>p.Eligible(reverse));
                    view.Actions.Children.Add(button);
                }
            });
            view.Dialog.ShowDialog();
        }

        void FindDuplicates()
        {
            if(!active.Ready)return;
            var report=new Report(this,"Duplikáty");
            var paths=new TextBox{Style=Style("Input"),Width=420,Height=34,Text=active.Folder,ToolTip=I18n.T("Priečinky oddeľte bodkočiarkou.")};
            report.Options.Children.Add(paths);
            report.Options.Children.Add(ActionButton("Pridať priečinok",delegate{
                using(var dialog=new System.Windows.Forms.FolderBrowserDialog{ShowNewFolderButton=false})
                    if(dialog.ShowDialog()==System.Windows.Forms.DialogResult.OK)paths.Text+="; "+dialog.SelectedPath;
            }));
            var options=new WrapPanel{Margin=new Thickness(0,10,0,8)};
            report.Options.Children.Add(options);
            int mode=0;
            var table=Table("Skupina|85|Group","Cesta|580|Location","Veľkosť|110|Size","Zmenené|166|Date");
            var select=ActionButton("Ponechať prvú kópiu",delegate{});
            var remove=ActionButton("Do Koša",delegate{});
            select.IsEnabled=remove.IsEnabled=false;
            report.Actions.Children.Add(select);report.Actions.Children.Add(remove);
            List<Inventory.Match> matches=null;
            var info=LabelText("");report.Actions.Children.Add(info);
            bool selecting=false;
            Action updateSelection=delegate{
                if(selecting || matches==null || mode!=0)return;
                var selection=new HashSet<Inventory.Match>(table.SelectedItems.Cast<Inventory.Match>());
                remove.IsEnabled=selection.Count>0 && matches.GroupBy(m=>m.Group).All(g=>g.Any(m=>!selection.Contains(m)));
                info.Text=I18n.T("Výber: ")+selection.Count+"  ·  "+FileRow.FormatSize(selection.Sum(m=>m.File.Length));
            };
            table.SelectionChanged+=delegate{updateSelection();};
            select.Click+=delegate{
                selecting=true;
                try{
                    table.UnselectAll();
                    foreach(var g in matches.GroupBy(m=>m.Group))foreach(var m in g.Skip(1))table.SelectedItems.Add(m);
                }finally{selecting=false;updateSelection();}
            };
            remove.Click+=delegate{
                var selection=new HashSet<Inventory.Match>(table.SelectedItems.Cast<Inventory.Match>());
                var retained=matches.Where(m=>!selection.Contains(m)).GroupBy(m=>m.Group).ToDictionary(g=>g.Key,g=>g.First());
                if(mode!=0 || selection.Any(m=>!retained.ContainsKey(m.Group)))return;
                if(MessageBox.Show(report.Dialog,I18n.T("Počet vybraných položiek: ")+selection.Count+"\n"+FileRow.FormatSize(selection.Sum(m=>m.File.Length)),
                    I18n.T("Presunúť do Koša"),MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
                report.Dialog.Close();
                Run(I18n.T("Presúvam do Koša…"),()=>PerItem(selection,m=>m.Location,m=>{
                    Inventory.VerifyCopies(retained[m.Group],m);
                    RecycleTracked(m.Location);
                },I18n.T("Položky presunuté do Koša:")));
            };
            foreach(string title in new[]{"Obsah","Názov","Veľkosť"})
            {
                int index=options.Children.Count;
                var option=new RadioButton{Content=I18n.T(title),Foreground=Brush("Text"),Margin=new Thickness(6),IsChecked=index==0};
                options.Children.Add(option);
            }
            report.Options.Children.Add(ActionButton("Hľadať",delegate{
                var roots=paths.Text.Split(';').Where(x=>!string.IsNullOrWhiteSpace(x)).Select(x=>x.Trim()).ToArray();
                if(roots.Length==0)return;
                mode=options.Children.Cast<RadioButton>().ToList().FindIndex(r=>r.IsChecked==true);
                bool hidden=showHidden;
                var inv=new Inventory();
                int selectedMode=mode;
                select.IsEnabled=remove.IsEnabled=false;
                matches=null;table.ItemsSource=null;info.Text="";
                report.Scan(t=>inv.Duplicates(roots.Select(FileOperations.Normalize).ToArray(),selectedMode,hidden,t),results=>{
                    report.Body.Content=table;matches=results;table.ItemsSource=matches;
                    report.Summary.Text=I18n.T("Počet položiek: ")+results.Count+inv.Notes+"    ·    "+(mode==0?
                        I18n.T("Možná úspora")+"   "+FileRow.FormatSize(matches.GroupBy(m=>m.Group).Sum(g=>g.Skip(1).Sum(m=>m.File.Length))):
                        I18n.T("Odstránenie vyžaduje kontrolu obsahu."));
                    select.IsEnabled=mode==0 && matches.Count>0;
                });
            }));
            report.Summary.Text=I18n.T("Priečinky oddeľte bodkočiarkou.");
            report.Dialog.ShowDialog();
        }

        static void SetDriveBar(FileOperations.DriveSpace drive,Grid bar,Border fill)
        {
            bar.Visibility=drive.Available?Visibility.Visible:Visibility.Collapsed;
            fill.Width=bar.Width*drive.Fraction;
            fill.SetResourceReference(Border.BackgroundProperty,drive.Fraction>=.9?"Danger":"Accent");
        }

        static void SpaceSummary(TextBlock summary,string folder,FileOperations.DriveSpace drive,string status)
        {
            summary.Text=folder+"   ·   "+(drive==null?status:"");
            summary.ToolTip=null;
            if(drive==null)return;
            var bar=new Grid{Width=48,Height=5,Margin=new Thickness(0,0,7,0)};
            var track=new Border{CornerRadius=new CornerRadius(2.5)};
            track.SetResourceReference(Border.BackgroundProperty,"Line");
            var fill=new Border{CornerRadius=track.CornerRadius,HorizontalAlignment=HorizontalAlignment.Left};
            bar.Children.Add(track);
            bar.Children.Add(fill);
            SetDriveBar(drive,bar,fill);
            summary.Inlines.Add(new InlineUIContainer(bar){BaselineAlignment=BaselineAlignment.Center});
            var label=new Run(drive.Summary){FontWeight=FontWeights.SemiBold};
            label.SetResourceReference(TextElement.ForegroundProperty,"Text");
            summary.Inlines.Add(label);
            summary.Inlines.Add(new Run("   ·   "+status));
            summary.ToolTip=drive.Detail;
        }

        void AnalyzeSpace()
        {
            if(!active.Ready)return;
            var report=new Report(this,"Analýza miesta");
            report.Dialog.MinHeight=Math.Min(440,report.Dialog.Height);
            report.Dialog.MinWidth=Math.Min(560,report.Dialog.Width);
            string folder=active.Folder;
            bool hidden=showHidden;
            var includeHidden=new CheckBox{IsChecked=hidden,Content=I18n.T("Skryté"),Foreground=Brush("Text"),Margin=new Thickness(10,6,0,0)};
            var buttons=new List<Button>();
            int mode=0,revision=0;
            Action<int> select=index=>{
                mode=index;
                for(int i=0;i<buttons.Count;i++)
                    buttons[i].SetResourceReference(Control.BackgroundProperty,i==mode?"Selected":"Surface");
            };
            Action<string,int> scan=null;
            Action<Inventory.Usage> navigate=item=>{
                if(item.Folder)scan(item.Location,0);
                else {report.Dialog.Close();active.Go(Path.GetDirectoryName(item.Location));}
            };
            Action<Inventory,int,FileOperations.DriveSpace> show=(result,pending,drive)=>{
                string size=(result.Estimated?"≈ ":pending>0?"≥ ":"")+FileRow.FormatSize(result.Bytes)+result.Notes;
                SpaceSummary(report.Summary,folder,drive,(drive==null?"":I18n.T("Analyzované:")+" ")+size+
                    (pending>0?"   ·   "+I18n.T("Počítam veľkosť…")+" ("+pending+")":""));
                if(mode==0)
                {
                    report.Body.Content=DrawMap(result,navigate);
                }
                else if(pending==0)
                {
                    var list=Table("Názov|300|Name","Veľkosť|120|Size","Cesta|515|Location");
                    list.ItemsSource=mode==1?result.Ranked:mode==2?result.Top.ToArray():result.Types.Values.OrderByDescending(k=>k.Bytes).ToArray();
                    list.MouseDoubleClick+=delegate{var selected=list.SelectedItem as Inventory.Usage;if(selected!=null && selected.Location!=null)navigate(selected);};
                    report.Body.Content=list;
                }
            };
            scan=(path,nextMode)=>{
                folder=path;select(nextMode);
                bool visibility=hidden,details=mode>=2;
                int current=++revision;
                var dispatcher=report.Dialog.Dispatcher;
                FileOperations.DriveSpace drive=null;
                string calculating=I18n.T("Počítam veľkosť…");
                Action<Inventory,int> progress=(data,pending)=>dispatcher.BeginInvoke(new Action(delegate{
                    if(revision==current && report.Scanning && report.Dialog.IsVisible)show(data,pending,drive);
                }));
                report.Scan(t=>{
                    drive=FileOperations.ReadDriveSpace(path);
                    t.ThrowIfCancellationRequested();
                    if(drive!=null)dispatcher.BeginInvoke(new Action(delegate{
                        if(revision==current && report.Scanning && report.Dialog.IsVisible)
                            SpaceSummary(report.Summary,path,drive,calculating);
                    }));
                    return folderSizes.Analyze(path,visibility,details,t,progress);
                },inventory=>show(inventory,0,drive));
                if(report.Scanning)SpaceSummary(report.Summary,path,null,calculating);
            };
            report.Options.Children.Add(ActionButton("↑",delegate{var parent=Directory.GetParent(folder);if(parent!=null)scan(parent.FullName,0);}));
            report.Options.Children.Add(ActionButton("Disk",()=>scan(Path.GetPathRoot(folder),0)));
            foreach(string key in new[]{"Mapa","Položky","Najväčšie súbory","Typ"})
            {
                int index=buttons.Count;
                var button=ActionButton(key,delegate{
                    if(report.Scanning && (mode>=2)==(index>=2))
                    {
                        select(index);
                        if(mode==1)report.Body.Content=null;
                    }
                    else scan(folder,index);
                });
                buttons.Add(button);
                report.Options.Children.Add(button);
            }
            includeHidden.Click+=delegate{hidden=includeHidden.IsChecked==true;scan(folder,mode);};
            report.Options.Children.Add(includeHidden);
            var refresh=ActionButton("Obnoviť",delegate{folderSizes.Invalidate(folder,true);scan(folder,mode);});
            refresh.Content=Icon("RefreshIcon",15,"Accent");
            refresh.ToolTip=I18n.T("Prepočítať veľkosti");
            report.Options.Children.Add(refresh);
            report.Actions.Children.Add(ActionButton("Otvoriť priečinok",delegate{report.Dialog.Close();active.Go(folder);}));
            report.Dialog.Loaded+=delegate{scan(folder,0);};
            report.Dialog.Closed+=delegate{revision++;};
            report.Dialog.ShowDialog();
        }
    }
}
