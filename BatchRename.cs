using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace FileHelm
{
    internal sealed class RenamePlan
    {
        public string Old {get; private set;}
        public string New {get; private set;}
        internal readonly string Source, Target;
        readonly bool folder;
        string temporary;
        internal RenamePlan(FileRow item,string name)
        {
            Old=item.Name; New=name; Source=item.FullPath; folder=item.IsDirectory;
            if(name.Length>255) throw new IOException(I18n.T("Neplatný názov: ")+name);
            Target=FileOperations.ChildPath(Path.GetDirectoryName(Source),name);
        }
        internal static RenamePlan[] Create(FileRow[] items,string pattern,string find,string replace,int start)
        {
            var result=new List<RenamePlan>();
            foreach(var item in items)
            {
                var name=item.Name;
                string ext=!item.IsDirectory && name.LastIndexOf('.')>0?Path.GetExtension(name):"";
                string stem=name.Substring(0,name.Length-ext.Length);
                if(find.Length>0) stem=stem.Replace(find,replace);
                var value=Regex.Replace(pattern,@"\{(name|n|date)\}",m=>m.Value=="{name}"?stem:
                    m.Value=="{n}"?((long)start+result.Count).ToString("D3"):item.Modified.ToString("yyyy-MM-dd"));
                if(string.IsNullOrWhiteSpace(value)) throw new IOException(I18n.T("Neplatný názov: ")+value);
                result.Add(new RenamePlan(item,value+ext));
            }
            return result.ToArray();
        }

        internal static void Validate(RenamePlan[] plans)
        {
            var comparer=StringComparer.OrdinalIgnoreCase;
            var sources=new HashSet<string>(plans.Select(p=>p.Source),comparer);
            var targets=new HashSet<string>(comparer);
            foreach(var p in plans)
            {
                for(string parent=Path.GetDirectoryName(p.Source);parent!=null;parent=Path.GetDirectoryName(parent))
                    if(sources.Contains(parent)) throw new IOException(I18n.T("Vyberte priečinok alebo jeho obsah samostatne."));
                if(!targets.Add(p.Target) || (!sources.Contains(p.Target) && (File.Exists(p.Target)||Directory.Exists(p.Target))))
                    throw new IOException(I18n.T("Položka s týmto názvom už existuje: ")+p.Target);
            }
        }

        void Move(string from,string to)
        {
            if(folder) Directory.Move(from,to);
            else File.Move(from,to);
        }
        internal static void Apply(RenamePlan[] plans)
        {
            Validate(plans);
            var changes=plans.Where(p=>p.Source!=p.Target).ToArray();
            int staged=0,finished=0;
            try
            {
                foreach(var p in changes)
                {
                    p.temporary=Path.Combine(Path.GetDirectoryName(p.Source),".filehelm-"+Guid.NewGuid().ToString("N")+".tmp");
                    p.Move(p.Source,p.temporary);
                    staged++;
                }
                foreach(var p in changes) { p.Move(p.temporary,p.Target); finished++; }
            }
            catch(Exception original)
            {
                var failed=new List<string>();
                foreach(var p in changes.Take(finished).Reverse())
                    try { p.Move(p.Target,p.temporary); } catch(Exception) { failed.Add(p.Target); }
                foreach(var p in changes.Take(staged).Reverse())
                    try { p.Move(p.temporary,p.Source); } catch(Exception) { failed.Add(p.temporary); }
                if(failed.Count>0) throw new IOException(original.Message+"\n"+I18n.T("Skontrolujte položky:")+"\n"+string.Join("\n",failed));
                throw;
            }
        }
    }

    internal sealed partial class Explorer
    {
        ListView DetailsList()
        {
            var list=new ListView { View=new GridView { ColumnHeaderContainerStyle=Style("FileHeader") },
                Background=Brush("Inset"),Foreground=Brush("Text"),BorderBrush=Brush("Line"),
                Margin=new Thickness(0,12,0,12),SelectionMode=SelectionMode.Single };
            var style=new Style(typeof(ListViewItem));
            style.Setters.Add(new Setter(Control.PaddingProperty,new Thickness(5,5,5,5)));
            var selected=new Trigger {Property=ListViewItem.IsSelectedProperty,Value=true};
            selected.Setters.Add(new Setter(Control.ForegroundProperty,SystemColors.HighlightTextBrush));
            style.Triggers.Add(selected);
            list.ItemContainerStyle=style;
            return list;
        }
        void Column(ListView list,string key,string field,double width)
        {
            ((GridView)list.View).Columns.Add(new GridViewColumn { Header=I18n.T(key),Width=width, DisplayMemberBinding=new Binding(field) });
        }

        void BatchRename(FileRow[] items)
        {
            var d=ToolWindow(I18n.T("Hromadné premenovanie"),740,520);
            var root=new DockPanel {Margin=new Thickness(18)};
            var top=new StackPanel();
            DockPanel.SetDock(top,Dock.Top); root.Children.Add(top);
            var inputs=new System.Windows.Controls.Primitives.UniformGrid { Rows=1 };
            Func<string,string,TextBox> field=(title,text)=>
            {
                var box=new TextBox {Text=text,Style=Style("Input"),Height=34};
                var group=new StackPanel {Margin=new Thickness(0,5,6,0)};
                group.Children.Add(new TextBlock {Text=I18n.T(title),Margin=new Thickness(0,0,0,4)});
                group.Children.Add(box);
                inputs.Children.Add(group);
                return box;
            };
            top.Children.Add(new TextBlock{Text=I18n.T("Vzor názvu"),FontWeight=FontWeights.SemiBold});
            var pattern=new TextBox {Text="{name}",Style=Style("Input"),Height=35,Margin=new Thickness(0,6,0,5)};
            top.Children.Add(pattern);
            top.Children.Add(new TextBlock {Text=I18n.T("{name} názov · {n} číslo · {date} dátum zmeny · prípona zostáva"),TextWrapping=TextWrapping.Wrap,Foreground=Brush("Muted")});
            top.Children.Add(inputs);
            var find=field("Nájsť",""); var replacement=field("Nahradiť",""); var first=field("Začať od","1");
            var list=DetailsList(); Column(list,"Pôvodný názov","Old",310); Column(list,"Nový názov","New",330);
            var footer=new DockPanel(); DockPanel.SetDock(footer,Dock.Bottom);root.Children.Add(footer);
            var error=new TextBlock {TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center,Foreground=Brush("Danger"),MaxHeight=58};
            var apply=ActionButton("Premenovať",()=>d.DialogResult=true);
            var cancel=ActionButton("Zrušiť",()=>d.Close());
            foreach(var b in new[]{apply,cancel}) {DockPanel.SetDock(b,Dock.Right);footer.Children.Add(b);}
            footer.Children.Add(error);root.Children.Add(list);d.Content=root;
            RenamePlan[] plans=null;
            int revision=0;
            d.Closed+=delegate {revision++;};
            Action refresh=async delegate
            {
                int current=++revision;
                apply.IsEnabled=false; error.Text="";
                await Task.Delay(140);
                if(current!=revision)return;
                try
                {
                    int number;
                    list.ItemsSource=null;
                    if(!int.TryParse(first.Text,out number)||number<0) throw new IOException(I18n.T("Zadajte nezáporné číslo."));
                    var mask=pattern.Text;var search=find.Text;var replace=replacement.Text;
                    var draft=await Task.Run(()=>RenamePlan.Create(items,mask,search,replace,number));
                    if(current!=revision)return;
                    plans=draft;
                    list.ItemsSource=plans;
                    await Task.Run(()=>RenamePlan.Validate(draft));
                    if(current!=revision)return;
                    apply.IsEnabled=plans.Any(p=>p.Source!=p.Target);
                }
                catch(Exception ex){ if(current==revision) {error.Text=ex.Message;error.ToolTip=error.Text;} }
            };
            foreach(var box in new[]{pattern,find,replacement,first}) box.TextChanged+=delegate{refresh();};
            d.Loaded+=delegate { pattern.Focus();pattern.CaretIndex=pattern.Text.Length; };
            refresh();
            if(d.ShowDialog()!=true)return;
            Run(I18n.T("Premenúvam položku…"),delegate
            {
                RenamePlan.Apply(plans);
                journal.Renamed(plans);
                foreach(var p in plans) {folderSizes.Invalidate(p.Source,true);folderSizes.Invalidate(p.Target,true);}
                window.Dispatcher.Invoke(()=> {
                    for(int i=0;i<favorites.Count;i++)
                    {
                        string path=favorites[i];
                        var match=plans.FirstOrDefault(p=>path.Equals(p.Source,StringComparison.OrdinalIgnoreCase) || path.StartsWith(p.Source+"\\",StringComparison.OrdinalIgnoreCase));
                        if(match!=null) favorites[i]=match.Target+path.Substring(match.Source.Length);
                    }
                    RenderFavorites();
                });
                return I18n.T("Hromadné premenovanie")+" · "+plans.Count(p=>p.Source!=p.Target);
            });
        }
    }
}
