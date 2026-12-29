using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Input;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Windows.Storage;
using Windows.Storage.FileProperties;
using Windows.Data.Pdf;

namespace FileHelm
{
    public sealed partial class FileRow
    {
        static readonly SemaphoreSlim slots=new SemaphoreSlim(3);
        static readonly Queue<ImageSource> pictures=new Queue<ImageSource>();
        WeakReference picture;
        bool fetching,failed;
        public ImageSource Thumbnail
        {
            get
            {
                if(IsDirectory || failed || !Explorer.CanThumbnail(Extension))return null;
                var cached=picture==null?null:picture.Target as ImageSource;
                if(cached==null && !fetching)Fetch();
                return cached;
            }
        }

        async void Fetch()
        {
            fetching=true;
            await slots.WaitAsync();
            try
            {
                if(PropertyChanged==null)return;
                var file=await StorageFile.GetFileFromPathAsync(FullPath);
                using(var thumb=await file.GetThumbnailAsync(ThumbnailMode.SingleItem,160,ThumbnailOptions.ResizeThumbnail))
                {
                    if(thumb==null || thumb.Type!=ThumbnailType.Image){failed=true;return;}
                    using(var stream=thumb.AsStreamForRead())
                    {
                        var bitmap=new BitmapImage();
                        bitmap.BeginInit();bitmap.CacheOption=BitmapCacheOption.OnLoad;
                        bitmap.StreamSource=stream;bitmap.EndInit();bitmap.Freeze();
                        picture=new WeakReference(bitmap);
                        pictures.Enqueue(bitmap);
                        if(pictures.Count>256)pictures.Dequeue();
                        var changed=PropertyChanged;
                        if(changed!=null) changed(this,new System.ComponentModel.PropertyChangedEventArgs("Thumbnail"));
                    }
                }
            }
            catch(Exception){failed=true;}
            finally{fetching=false;slots.Release();}
        }
    }

    // Only generate the rows within the scrolling viewport.
    public sealed class CardPanel:VirtualizingPanel,IScrollInfo
    {
        int across=1;
        double cell=100,step=94;
        protected override Size MeasureOverride(Size size)
        {
            var owner=ItemsControl.GetItemsOwner(this);
            if(owner==null || double.IsInfinity(size.Width) || double.IsInfinity(size.Height))return new Size();
            int total=owner.Items.Count;
            double thumb=(double)owner.FindResource("ThumbSize");
            bool tile=(string)owner.Tag=="Tile";
            across=Math.Max(1,(int)(size.Width/(tile?212:Math.Max(96,thumb+36))));
            cell=size.Width/across;step=tile?84:thumb+58;
            ViewportWidth=size.Width;ViewportHeight=size.Height;
            ExtentHeight=Math.Ceiling((double)total/across)*step;
            VerticalOffset=Math.Max(0,Math.Min(VerticalOffset,ExtentHeight-size.Height));
            if(ScrollOwner!=null)ScrollOwner.InvalidateScrollInfo();
            int start=(int)(VerticalOffset/step)*across;
            int end=Math.Min(total,start+((int)(size.Height/step)+2)*across);
            var children=InternalChildren;
            var gen=ItemContainerGenerator;
            for(int i=children.Count-1;i>=0;i--)
            {
                var pos=new GeneratorPosition(i,0);
                int ix=gen.IndexFromGeneratorPosition(pos);
                if(ix<start || ix>=end){gen.Remove(pos,1);RemoveInternalChildRange(i,1);}
            }
            using(gen.StartAt(gen.GeneratorPositionFromIndex(start),GeneratorDirection.Forward,true))
                for(int n=start;n<end;n++)
                {
                    bool fresh;
                    var child=(UIElement)gen.GenerateNext(out fresh);
                    if(fresh){InsertInternalChild(n-start,child);gen.PrepareItemContainer(child);}
                    child.Measure(new Size(cell,step));
                }
            return size;
        }
        protected override Size ArrangeOverride(Size size)
        {
            for(int i=0;i<InternalChildren.Count;i++)
            {
                int n=ItemContainerGenerator.IndexFromGeneratorPosition(new GeneratorPosition(i,0));
                InternalChildren[i].Arrange(new Rect(n%across*cell,n/across*step-VerticalOffset,cell,step));
            }
            return size;
        }
        protected override void OnItemsChanged(object sender,ItemsChangedEventArgs args)
        {
            base.OnItemsChanged(sender,args);
            if(args.ItemUICount>0)
                RemoveInternalChildRange(args.Action==System.Collections.Specialized.NotifyCollectionChangedAction.Move?args.OldPosition.Index:args.Position.Index,args.ItemUICount);
            InvalidateMeasure();
        }
        protected override void BringIndexIntoView(int index)
        {
            double top=index/across*step;
            if(top<VerticalOffset)SetVerticalOffset(top);
            else if(top+step>VerticalOffset+ViewportHeight)SetVerticalOffset(top+step-ViewportHeight);
        }
        public ScrollViewer ScrollOwner{get;set;}
        public bool CanVerticallyScroll{get;set;}
        public bool CanHorizontallyScroll{get;set;}
        public double ExtentWidth{get{return ViewportWidth;}}
        public double ExtentHeight{get;private set;}
        public double ViewportWidth{get;private set;}
        public double ViewportHeight{get;private set;}
        public double VerticalOffset{get;private set;}
        public double HorizontalOffset{get{return 0;}}
        public void LineUp(){SetVerticalOffset(VerticalOffset-step);}
        public void LineDown(){SetVerticalOffset(VerticalOffset+step);}
        public void PageDown(){SetVerticalOffset(VerticalOffset+ViewportHeight);}
        public void PageUp(){SetVerticalOffset(VerticalOffset-ViewportHeight);}
        public void MouseWheelDown(){LineDown();}
        public void MouseWheelUp(){LineUp();}
        public void LineLeft(){} public void LineRight(){} public void PageLeft(){} public void PageRight(){}
        public void MouseWheelLeft(){} public void MouseWheelRight(){} public void SetHorizontalOffset(double value){}
        public void SetVerticalOffset(double value)
        {
            double next=Math.Max(0,Math.Min(value,ExtentHeight-ViewportHeight));
            if(next!=VerticalOffset){VerticalOffset=next;InvalidateMeasure();}
        }
        public Rect MakeVisible(Visual visual,Rect rectangle)
        {
            var owner=ItemsControl.GetItemsOwner(this);
            var child=ItemsControl.ContainerFromElement(owner,visual);
            if(child!=null)BringIndexIntoView(owner.ItemContainerGenerator.IndexFromContainer(child));
            return rectangle;
        }
    }

    internal sealed partial class Explorer
    {
        const string Images="bmp png jpg jpeg jfif gif tif tiff ico webp heic";
        const string Videos="mp4 wmv avi mov mpg mpeg m4v mkv";
        internal static bool CanThumbnail(string ext){return ExtensionIn(ext,Images+" "+Videos);}

        readonly List<PreferredView> views=new List<PreferredView>();
        bool previewOn;
        double previewWidth=300;
        int revision;
        FileRow displayed;
        MediaElement player;

        sealed partial class Pane
        {
            internal int Mode;
            void SetupModes()
            {
                Files.PreviewMouseWheel+=(s,e)=>{
                    if(Keyboard.Modifiers!=ModifierKeys.Control || Folder==null)return;
                    e.Handled=true;app.Activate(this);
                    SetMode(Math.Max(0,Math.Min(4,Mode+Math.Sign(e.Delta))));
                };
            }

            internal void SetMode(int mode)
            {
                if(Folder==null)return;
                app.views.RemoveAll(v=>String.Equals(v.Folder,Folder,StringComparison.OrdinalIgnoreCase));
                if(mode!=0)app.views.Insert(0,new PreferredView{Folder=Folder,Mode=mode});
                if(app.views.Count>500)app.views.RemoveAt(500);
                ApplyMode();app.MarkMode();
                var other=app.Other(this);
                if(string.Equals(other.Folder,Folder,StringComparison.OrdinalIgnoreCase))other.ApplyMode();
            }

            internal void ApplyMode()
            {
                var pref=app.views.FirstOrDefault(v=>string.Equals(v.Folder,Folder,StringComparison.OrdinalIgnoreCase));
                int mode=pref==null?0:pref.Mode;
                if(mode==Mode)return;
                Mode=mode;
                bool details=mode==0;
                Files.Tag=mode==2?"Tile":"Icon";
                Files.Resources["ThumbSize"]=new double[]{20,30,50,68,124}[mode];
                Files.View=details?grid:null;
                Files.ItemContainerStyle=app.Style(details?"FileRowStyle":"CardStyle");
                ScrollViewer.SetHorizontalScrollBarVisibility(Files,details?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled);
                if(details)Files.ClearValue(ItemsControl.ItemsPanelProperty);
                else Files.ItemsPanel=new ItemsPanelTemplate(new FrameworkElementFactory(typeof(CardPanel)));
                if(Files.SelectedItem!=null)Files.ScrollIntoView(Files.SelectedItem);
            }
        }

        void MarkMode()
        {
            foreach(Button button in Find<UniformGrid>("ModeChoices").Children)
                button.SetResourceReference(Control.BackgroundProperty,(int)button.Tag==active.Mode?"Selected":"Surface");
        }
        void SetupPreview(SessionSettings session)
        {
            if(session.Views!=null)views.AddRange(session.Views.Where(v=>v!=null && v.Mode>0 && v.Mode<=4).Take(500));
            var choices=Find<UniformGrid>("ModeChoices");
            foreach(string title in new[]{"Podrobnosti","Malé","Dlaždice","Stredné","Veľké"})
            {
                int i=choices.Children.Count;
                var b=ActionButton(title,()=>active.SetMode(i));
                var content=new StackPanel();
                var image=Icon(new[]{"ListIcon","SmallIcons","TilesIcon","MediumIcons","PictureIcon"}[i],20,"Accent");
                image.Margin=new Thickness(0,0,0,6);content.Children.Add(image);
                content.Children.Add(new TextBlock{Text=I18n.T(title),TextAlignment=TextAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis});
                b.Content=content;b.ToolTip=I18n.T(title);
                b.FontSize=11;b.Margin=new Thickness(2);b.Padding=new Thickness(2,8,2,8);b.Tag=i;
                choices.Children.Add(b);
            }
            Find<ToggleButton>("ShowPreview").Click+=delegate {TogglePreview(!previewOn);};
            if(session.PreviewWidth>=190 && session.PreviewWidth<=700)previewWidth=session.PreviewWidth;
            Find<GridSplitter>("PreviewGrip").DragCompleted+=delegate{previewWidth=((ColumnDefinition)window.FindName("PreviewColumn")).ActualWidth;};
            Find<Grid>("WorkspaceGrid").SizeChanged+=delegate{FitPreview();};
            Find<TreeView>("Tree").SizeChanged+=delegate{if(previewOn)FitPreview();};
            window.Loaded+=delegate{FitPreview();};
            TogglePreview(session.SidePreview);
        }

        void FitPreview()
        {
            var column=(ColumnDefinition)window.FindName("PreviewColumn");
            double width=Find<Grid>("WorkspaceGrid").ActualWidth;
            var cells=Find<Grid>("WorkspaceGrid").ColumnDefinitions;
            cells[2].MinWidth=cells[4].MinWidth=previewOn?254:280;
            treeWidth.MaxWidth=previewOn?Math.Max(155,Math.Min(420,width-728)):420;
            column.MinWidth=previewOn?190:0;
            column.MaxWidth=previewOn?Math.Max(190,Math.Min(700,width-Math.Min(treeWidth.Width.Value,treeWidth.MaxWidth)-(sidebarVisible?538:526))):0;
            column.Width=new GridLength(previewOn?Math.Min(previewWidth,column.MaxWidth):0);
        }

        void TogglePreview(bool on)
        {
            previewOn=on;
            MarkPreset();
            Find<ToggleButton>("ShowPreview").IsChecked=on;
            Find<Border>("SidePreview").Visibility=Find<GridSplitter>("PreviewGrip").Visibility=on?Visibility.Visible:Visibility.Collapsed;
            FitPreview();RefreshPreview();
        }

        async void RefreshPreview()
        {
            if(active==null)return;
            var file=previewOn && !closing && active.Files.SelectedItems.Count==1 ? active.Files.SelectedItem as FileRow:null;
            if(displayed==file && file!=null)return;
            displayed=file;
            int current=++revision;
            if(player!=null){player.Close();player=null;}
            var panel=Find<Border>("SidePreview");
            if(file==null){panel.Child=previewOn?LabelText(I18n.T("Náhľad")+"  ·  Alt + P",true):null;return;}
            var layout=new DockPanel();
            panel.Child=layout;
            var name=LabelText(file.Name,true);name.MaxHeight=70;name.ToolTip=file.FullPath;
            DockPanel.SetDock(name,Dock.Top);layout.Children.Add(name);
            var details=new StackPanel();
            DockPanel.SetDock(details,Dock.Bottom);layout.Children.Add(details);
            var metadata=LabelText(file.TypeText+"  ·  "+file.SizeText+"\n"+file.DateText);
            details.Children.Add(metadata);
            var copyButton=ActionButton("Kopírovať cestu",delegate{
                try{Clipboard.SetText(file.FullPath);Status(I18n.T("Cesta bola skopírovaná do schránky."));}
                catch(Exception ex){Status(ex.Message);}
            });
            copyButton.ToolTip=file.FullPath;
            details.Children.Add(copyButton);
            var host=new Border{CornerRadius=new CornerRadius(8),Padding=new Thickness(5)};
            host.SetResourceReference(Border.BackgroundProperty,"Inset");layout.Children.Add(host);
            await Task.Delay(150);
            if(revision!=current)return;
            string path=file.FullPath,ext=file.Extension;
            try
            {
                var created=await Task.Run(()=>File.GetCreationTime(path));
                if(current!=revision)return;
                metadata.Text+=I18n.T("\nVytvorené   ")+created.ToString("g",I18n.Culture);
                if(file.IsDirectory){host.Child=Icon("FolderIcon",60,"FolderTint");return;}
                if(ExtensionIn(ext,Images))
                {
                    var image=await Task.Run(()=>{
                        using(var stream=File.OpenRead(path)){
                            var frame=BitmapFrame.Create(stream,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
                            string size=frame.PixelWidth+" × "+frame.PixelHeight;
                            stream.Position=0;return new {Size=size,Picture=LoadBitmap(stream)};
                        }
                    });
                    if(current!=revision)return;
                    metadata.Text+="\n"+image.Size;
                    host.Child=new Image{Source=image.Picture};
                }
                else if(ext==".pdf")
                {
                    var pdf=await PdfDocument.LoadFromFileAsync(await StorageFile.GetFileFromPathAsync(path));
                    if(current==revision)host.Child=new Image{Source=await RenderPdf(pdf,0)};
                }
                else if(ExtensionIn(ext,Videos+" mp3 wav wma aac m4a flac"))
                {
                    var media=player=new MediaElement{LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Close};
                    host.Child=media;
                    bool playing=false;
                    var play=ActionButton("Prehrať",delegate{
                        if(playing)media.Pause();else media.Play();playing=!playing;
                    });
                    play.Click+=delegate{play.Content=I18n.T(playing?"Pozastaviť":"Prehrať");};
                    details.Children.Insert(1,play);
                    media.MediaOpened+=delegate{
                        if(media.NaturalDuration.HasTimeSpan)metadata.Text+="\n"+media.NaturalDuration.TimeSpan.ToString(@"hh\:mm\:ss");
                    };
                    media.MediaFailed+=delegate{host.Child=LabelText(I18n.T("Náhľad nie je dostupný."));play.IsEnabled=false;};
                    media.MediaEnded+=delegate{media.Stop();playing=false;play.Content=I18n.T("Prehrať");};
                    media.Source=new Uri(path);media.Pause();
                }
                else
                {
                    string value=await Task.Run(()=>ReadText(path));
                    if(current!=revision)return;
                    host.Child=new ScrollViewer{Content=new TextBlock{Text=value,TextWrapping=TextWrapping.Wrap,FontFamily=new FontFamily("Consolas")}};
                }
            }
            catch(Exception){if(current==revision)host.Child=LabelText(I18n.T("Náhľad nie je dostupný."));}
        }
    }
}
