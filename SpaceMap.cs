using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FileHelm
{
    // Split in pixels so even a one-byte sibling has room for a name and a size.
    internal static class SpaceMap
    {
        const int MinWidth=160, MinHeight=64;

        internal static int PageSize(int width,int height)
        {
            int cells=(width/MinWidth)*(height/MinHeight);
            // Keep some space for proportional differences even on a full page.
            return Math.Max(1,Math.Min(48,cells<=6?cells:cells*2/3));
        }

        internal static void Layout(Inventory.Usage[] items,int start,int count,Rect area,Action<int,Rect> place)
        {
            if(count==1){place(start,area);return;}

            double total=0;
            for(int i=0;i<count;i++)total+=items[start+i].Bytes;
            int columns=(int)area.Width/MinWidth, rows=(int)area.Height/MinHeight;
            double best=double.MaxValue, cut=0, prefix=0;
            bool vertical=false;
            int split=0;
            for(int i=1;i<count;i++)
            {
                prefix+=items[start+i-1].Bytes;
                double ratio=total>0?prefix/total:(double)i/count;
                for(int axis=0;axis<2;axis++)
                {
                    bool across=axis==0;
                    int slots=across?rows:columns;
                    int unit=across?MinWidth:MinHeight;
                    double span=across?area.Width:area.Height;
                    // Both partitions must have enough grid cells for every descendant.
                    double min=((i+slots-1)/slots)*unit;
                    double max=span-((count-i+slots-1)/slots)*unit;
                    if(min>max)continue;
                    double pos=Math.Max(min,Math.Min(max,Math.Round(span*ratio)));
                    double score=Math.Abs(ratio-.5)+Math.Abs(pos/span-ratio)*2;
                    if(across!=(columns>=rows))score+=.08;
                    if(score>=best)continue;
                    best=score;vertical=across;split=i;cut=pos;
                }
            }
            var a=area;
            var b=area;
            if(vertical){a.Width=cut;b.X+=cut;b.Width-=cut;}
            else{a.Height=cut;b.Y+=cut;b.Height-=cut;}
            Layout(items,start,split,a,place);
            Layout(items,start+split,count-split,b,place);
        }

        internal static string Share(long bytes,long total)
        {
            if(total==0)return "—";
            if(bytes==total)return "100 %";
            if(bytes==0)return "0 %";
            double value=100.0*bytes/total;
            if(value<.1)return "< "+0.1.ToString(I18n.Culture)+" %";
            if(value>99.9)return "> "+99.9.ToString(I18n.Culture)+" %";
            return value.ToString("0.#",I18n.Culture)+" %";
        }
    }

    internal sealed partial class Explorer
    {
        static readonly Brush[] mapColors={
            new SolidColorBrush(Color.FromRgb(26,104,126)),new SolidColorBrush(Color.FromRgb(52,85,151)),
            new SolidColorBrush(Color.FromRgb(102,79,148)),new SolidColorBrush(Color.FromRgb(18,111,97)),
            new SolidColorBrush(Color.FromRgb(143,79,38)),new SolidColorBrush(Color.FromRgb(144,64,96))};

        Border MapTile(Inventory.Usage item,int index,long total,Action<Inventory.Usage> open)
        {
            var title=new DockPanel();
            var icon=Icon(item.Folder?"FolderIcon":"FileIcon",15,"Text");
            icon.Stroke=Brushes.White;
            icon.Margin=new Thickness(0,0,6,0);
            title.Children.Add(icon);
            var name=new TextBlock{Text=item.Name,FontSize=14,FontWeight=FontWeights.SemiBold,
                Foreground=Brushes.White,TextTrimming=TextTrimming.CharacterEllipsis};
            title.Children.Add(name);
            var label=new StackPanel{VerticalAlignment=VerticalAlignment.Center};
            label.Children.Add(title);
            string info=item.Size+"   ·   "+SpaceMap.Share(item.Bytes,total);
            var detail=new TextBlock{Text=info,FontSize=12,Margin=new Thickness(0,3,0,0),Foreground=Brushes.White};
            label.Children.Add(detail);
            var tile=new Border{Child=label,CornerRadius=new CornerRadius(7),Padding=new Thickness(10,4,10,4),
                BorderThickness=new Thickness(1),Background=mapColors[index%mapColors.Length],ClipToBounds=true,
                Focusable=true,Cursor=Cursors.Hand,ToolTip=item.Location+"\n"+info};
            System.Windows.Automation.AutomationProperties.SetName(tile,item.Name+" · "+info);
            tile.SizeChanged+=delegate{
                bool large=tile.ActualWidth>=300 && tile.ActualHeight>=140;
                name.FontSize=large?21:14;
                detail.FontSize=large?15:12;
                icon.Width=icon.Height=large?22:15;
                tile.Padding=large?new Thickness(22,8,22,8):new Thickness(10,4,10,4);
            };
            tile.MouseEnter+=delegate{tile.BorderBrush=Brushes.White;};
            tile.MouseLeave+=delegate{tile.BorderBrush=null;};
            tile.MouseLeftButtonUp+=delegate{open(item);};
            tile.KeyDown+=(s,e)=>{if(e.Key==Key.Enter || e.Key==Key.Space){e.Handled=true;open(item);}};
            return tile;
        }

        FrameworkElement DrawMap(Inventory data,Action<Inventory.Usage> open)
        {
            var items=data.Ranked;
            if(items.Length==0)return LabelText(I18n.T("Žiadne položky"));
            var view=new DockPanel();
            var canvas=new Canvas{ClipToBounds=true};
            var footer=new DockPanel{Margin=new Thickness(2,6,2,0),Height=34};
            DockPanel.SetDock(footer,Dock.Bottom);
            view.Children.Add(footer);
            view.Children.Add(canvas);
            var pages=new StackPanel{Orientation=Orientation.Horizontal};
            DockPanel.SetDock(pages,Dock.Right);
            footer.Children.Add(pages);
            var note=LabelText(I18n.T("Malé položky sú na mape zväčšené pre čitateľnosť."));
            note.TextWrapping=TextWrapping.NoWrap;
            note.TextTrimming=TextTrimming.CharacterEllipsis;
            note.VerticalAlignment=VerticalAlignment.Center;
            note.ToolTip=note.Text;
            footer.Children.Add(note);

            int start=0,limit=0;
            Action draw=null;
            var previous=ActionButton("‹",()=>{start=Math.Max(0,start-limit);draw();});
            var next=ActionButton("›",()=>{if(start+limit<items.Length){start+=limit;draw();}});
            previous.ToolTip=I18n.T("Predchádzajúca strana");
            next.ToolTip=I18n.T("Ďalšia strana");
            previous.FontSize=next.FontSize=19;
            var range=LabelText("");
            range.VerticalAlignment=VerticalAlignment.Center;
            range.Margin=new Thickness(10,0,6,0);
            pages.Children.Add(previous);pages.Children.Add(range);pages.Children.Add(next);

            int rendered=-1;
            draw=delegate{
                int width=(int)canvas.ActualWidth,height=(int)canvas.ActualHeight;
                if(width<=0 || height<=0)return;
                int capacity=SpaceMap.PageSize(width,height);
                if(limit!=capacity){limit=capacity;start=start/limit*limit;rendered=-1;}
                int count=Math.Min(limit,items.Length-start);
                if(rendered!=start)
                {
                    canvas.Children.Clear();
                    for(int i=start;i<start+count;i++)canvas.Children.Add(MapTile(items[i],i,data.Bytes,open));
                    rendered=start;
                    pages.Visibility=items.Length>limit?Visibility.Visible:Visibility.Collapsed;
                    range.Text=(start+1)+"–"+(start+count)+" / "+items.Length;
                    previous.IsEnabled=start>0;
                    next.IsEnabled=start+count<items.Length;
                }
                SpaceMap.Layout(items,start,count,new Rect(0,0,width,height),(index,rect)=>{
                    var tile=(Border)canvas.Children[index-start];
                    Canvas.SetLeft(tile,rect.X+2);Canvas.SetTop(tile,rect.Y+2);
                    tile.Width=Math.Max(0,rect.Width-4);tile.Height=Math.Max(0,rect.Height-4);
                });
            };
            canvas.SizeChanged+=delegate{draw();};
            return view;
        }
    }
}
