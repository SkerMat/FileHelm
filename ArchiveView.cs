using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FileHelm
{
    internal sealed class ArchiveMember
    {
        internal string Key;
        internal bool Folder;
        internal long Length;
        public string Name { get {return Path.GetFileName(Key);} }
        public string Kind { get {return Folder?I18n.T("Priečinok"):Path.GetExtension(Name).TrimStart('.').ToUpperInvariant();} }
        public string Size { get {return Folder?"":FileRow.FormatSize(Length);} }
        internal static string Clean(string key)
        {
            if(string.IsNullOrEmpty(key)) throw new InvalidDataException(I18n.T("Archív obsahuje neplatnú cestu."));
            var parts=key.Replace('\\','/').TrimEnd('/').Split('/').Where(part=>part!=".").ToArray();
            foreach(var part in parts) FileOperations.ChildPath("",part);
            return string.Join("/",parts);
        }
        internal bool Includes(string key)
        {
            string path=Clean(key);
            return path==Key || (Folder && path.StartsWith(Key+"/",StringComparison.Ordinal));
        }
        internal static ArchiveMember[] Index(string archive)
        {
            var members=new Dictionary<string,ArchiveMember>(StringComparer.Ordinal);
            Action<string,bool,long> add=(key,dir,length)=>{
                string path=Clean(key);
                if(path.Length==0 && dir) return;
                if(path.Length==0 || length<0) throw new InvalidDataException(I18n.T("Neplatná položka archívu: ")+key);
                while(path.Length>0)
                {
                    ArchiveMember old;
                    if(members.TryGetValue(path,out old))
                    {
                        if(!dir || !old.Folder) throw new InvalidDataException(I18n.T("Neplatná položka archívu: ")+key);
                        break;
                    }
                    members.Add(path,new ArchiveMember{Key=path,Folder=dir,Length=length});
                    int at=path.LastIndexOf('/');
                    if(at<0)break;
                    path=path.Substring(0,at);dir=true;length=0;
                }
            };
            if(Path.GetExtension(archive).Equals(".zip",StringComparison.OrdinalIgnoreCase))
            {
                using(var zip=ZipFile.OpenRead(archive))
                    foreach(var item in zip.Entries) add(item.FullName,item.Name.Length==0,item.Length);
            }
            else ArchiveReader.List(archive,add);
            return members.Values.ToArray();
        }
    }

    internal sealed partial class Explorer
    {
        void BrowseArchive(string archive)
        {
            if(working) return;
            var d=ToolWindow(Path.GetFileName(archive),760,560);
            var layout=new DockPanel {Margin=new Thickness(16)};
            var top=new DockPanel();DockPanel.SetDock(top,Dock.Top);layout.Children.Add(top);
            var bottom=new DockPanel();DockPanel.SetDock(bottom,Dock.Bottom);layout.Children.Add(bottom);
            var list=DetailsList();list.SelectionMode=SelectionMode.Extended;
            Column(list,"Názov","Name",405);Column(list,"Typ","Kind",140);Column(list,"Veľkosť","Size",120);
            layout.Children.Add(list);d.Content=layout;
            var location=new TextBlock {Text=I18n.T("Načítavam…"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(12,0,0,0),TextTrimming=TextTrimming.CharacterEllipsis};
            var statusLine=new TextBlock {VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
            string folder="";
            ArchiveMember[] entries=null;
            Action<string> navigate=null;
            var up=ActionButton("↑",()=>navigate(folder.Contains("/")?folder.Substring(0,folder.LastIndexOf('/')):""));
            up.IsEnabled=false;top.Children.Add(up);top.Children.Add(location);
            navigate=path=>{
                folder=path;up.IsEnabled=folder!="";
                var prefix=folder==""?"":folder+"/";
                location.Text=Path.GetFileName(archive)+"   /   "+prefix;location.ToolTip=location.Text;
                list.ItemsSource=entries.Where(x=>x.Key.StartsWith(prefix,StringComparison.Ordinal) && x.Key.IndexOf('/',prefix.Length)<0)
                    .OrderByDescending(x=>x.Folder).ThenBy(x=>x.Name,StringComparer.CurrentCultureIgnoreCase).ToArray();
                statusLine.Text=I18n.T("Počet položiek: ")+list.Items.Count;
                if(list.Items.Count>0)list.SelectedIndex=0;
                list.Focus();
            };
            bool busy=false;
            Button extract=null,preview=null;
            Action update=delegate{
                var row=list.SelectedItem as ArchiveMember;
                extract.IsEnabled=!busy && row!=null;
                preview.IsEnabled=!busy && list.SelectedItems.Count==1 && !row.Folder;
                up.IsEnabled=!busy && folder!="";
            };
            Action open=async delegate
            {
                var member=list.SelectedItem as ArchiveMember;
                if(busy || member==null)return;
                if(member.Folder){navigate(member.Key);return;}
                if(member.Length>128L*1024*1024){statusLine.Text=I18n.T("Náhľad nie je dostupný.");return;}
                string scratch=Path.Combine(Path.GetTempPath(),"FileHelm-"+Guid.NewGuid().ToString("N"));
                busy=true;update();statusLine.Text=I18n.T("Načítavam…");
                try
                {
                    Directory.CreateDirectory(scratch);
                    string root=await Task.Run(()=>FileOperations.ExtractSelected(archive,scratch,member.Includes));
                    if(d.IsVisible)PreviewFile(Path.Combine(root,member.Key.Replace('/','\\')),d);
                    statusLine.Text="";
                }
                catch(Exception ex){statusLine.Text=ex.Message;statusLine.ToolTip=ex.Message;}
                finally
                {
                    try {if(Directory.Exists(scratch))Directory.Delete(scratch,true);} catch(IOException){} catch(UnauthorizedAccessException){}
                    busy=false;update();
                }
            };
            preview=ActionButton("Náhľad",open);
            extract=ActionButton("Rozbaliť",delegate
            {
                var selected=list.SelectedItems.Cast<ArchiveMember>().ToArray();
                var targets=new HashSet<string>(selected.Select(m=>m.Key),StringComparer.Ordinal);
                var folders=new HashSet<string>(selected.Where(m=>m.Folder).Select(m=>m.Key),StringComparer.Ordinal);
                string destination=singlePane?active.Folder:Other(active).Folder??active.Folder;
                d.Close();
                string target=Prompt(I18n.T("Rozbaliť archív"),I18n.T("Každý archív sa rozbalí do vlastného priečinka."),destination,I18n.T("Rozbaliť"));
                if(target==null)return;
                Run(I18n.T("Rozbaľujem archív…"),delegate
                {
                    string parent=Resolve(target,destination);
                    if(!Directory.Exists(parent))throw new DirectoryNotFoundException(parent);
                    string output=FileOperations.ExtractSelected(archive,parent,key=>
                    {
                        var path=ArchiveMember.Clean(key);
                        if(targets.Contains(path))return true;
                        if(folders.Count==0)return false;
                        for(int i=path.IndexOf('/');i>=0;i=path.IndexOf('/',i+1))
                            if(folders.Contains(path.Substring(0,i)))return true;
                        return false;
                    });
                    folderSizes.Invalidate(output,true);return I18n.T("Rozbalené do: ")+output;
                });
            });
            foreach(var b in new[]{ActionButton("Zavrieť",()=>d.Close()),extract,preview})
            {DockPanel.SetDock(b,Dock.Right);bottom.Children.Add(b);}
            bottom.Children.Add(statusLine);update();
            list.SelectionChanged+=delegate{update();};
            list.MouseDoubleClick+=(s,e)=>{if(ItemsControl.ContainerFromElement(list,e.OriginalSource as DependencyObject) is ListViewItem)open();};
            list.PreviewKeyDown+=(s,e)=>{
                if(e.Key==Key.Back && up.IsEnabled){up.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));e.Handled=true;}
                if(e.Key==Key.Enter || e.Key==Key.Space){open();e.Handled=true;}
            };
            d.Loaded+=async delegate
            {
                try {entries=await Task.Run(()=>ArchiveMember.Index(archive));if(d.IsVisible)navigate("");}
                catch(Exception ex){location.Text=ex.Message;location.ToolTip=ex.Message;}
            };
            d.ShowDialog();
        }
    }
}
