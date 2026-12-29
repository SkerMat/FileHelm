using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace FileHelm
{
    internal sealed partial class Explorer
    {
        sealed partial class Pane
        {
            internal void PreviewSelection()
            {
                var files=Selected();
                if (Ready && !app.working && files.Length==1 && !files[0].IsDirectory)
                    app.PreviewFile(files[0].FullPath);
            }
        }

        static bool ExtensionIn(string ext,string extensions)
        {
            return ext.Length>1 && (" "+extensions+" ").Contains(" "+ext.Substring(1)+" ");
        }
        static BitmapImage LoadBitmap(Stream data)
        {
            var frame=BitmapFrame.Create(data,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
            int width=frame.PixelWidth, height=frame.PixelHeight;
            data.Position=0;
            var bitmap=new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption=BitmapCacheOption.OnLoad;
            if(width>=height) bitmap.DecodePixelWidth=Math.Min(width,2048);
            else bitmap.DecodePixelHeight=Math.Min(height,2048);
            bitmap.StreamSource=data;
            bitmap.EndInit(); bitmap.Freeze();
            return bitmap;
        }

        static string ReadText(string path)
        {
            var text=new char[128*1024];
            using(var file=new StreamReader(path,true))
            {
                int count=file.ReadBlock(text,0,text.Length);
                if(Array.IndexOf(text,'\0',0,count)>=0) throw new NotSupportedException(I18n.T("Náhľad nie je dostupný."));
                return new string(text,0,count)+(file.Peek()<0?"":"\n…");
            }
        }

        static async Task<BitmapSource> RenderPdf(PdfDocument pdf,uint index)
        {
            using(var page=pdf.GetPage(index))
            using(var buffer=new InMemoryRandomAccessStream())
            {
                var scale=1800.0/Math.Max(page.Size.Width,page.Size.Height);
                var options=new PdfPageRenderOptions { DestinationWidth=(uint)Math.Max(1,page.Size.Width*scale),
                    DestinationHeight=(uint)Math.Max(1,page.Size.Height*scale) };
                await page.RenderToStreamAsync(buffer,options);
                buffer.Seek(0);
                using(var stream=buffer.AsStreamForRead()) return LoadBitmap(stream);
            }
        }

        void PreviewFile(string path, Window owner=null)
        {
            var d=ToolWindow(I18n.T("Náhľad")+"  ·  "+Path.GetFileName(path),880,660);
            if(owner!=null) d.Owner=owner;
            var layout=new DockPanel {Margin=new Thickness(14)};
            var footer=new DockPanel {Margin=new Thickness(0,12,0,0)};
            DockPanel.SetDock(footer,Dock.Bottom);layout.Children.Add(footer);
            var controls=new StackPanel {Orientation=Orientation.Horizontal};
            DockPanel.SetDock(controls,Dock.Left);footer.Children.Add(controls);
            var close=ActionButton("Zavrieť",()=>d.Close());DockPanel.SetDock(close,Dock.Right);footer.Children.Add(close);
            var message=new TextBlock {Text=I18n.T("Načítavam…"),VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(9,0,5,0),TextTrimming=TextTrimming.CharacterEllipsis};
            footer.Children.Add(message);
            var host=new Border {Background=Brush("Inset"),CornerRadius=new CornerRadius(8),Padding=new Thickness(6)};
            layout.Children.Add(host); d.Content=layout;
            d.PreviewKeyDown+=(s,e)=>{ if(e.Key==Key.Space){e.Handled=true; d.Close();} };
            string ext=Path.GetExtension(path).ToLowerInvariant();
            Action<Exception> fail=ex=>{
                message.Text=I18n.T("Náhľad nie je dostupný.");
                host.Child=new TextBlock {Text=ex.Message,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(20),VerticalAlignment=VerticalAlignment.Center};
            };
            d.Loaded+=async delegate
            {
                try
                {
                    if(ExtensionIn(ext,"mp4 wmv avi mov mpg mpeg m4v mp3 wav wma aac m4a flac mkv"))
                    {
                        var media=new MediaElement {LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Close,Stretch=Stretch.Uniform};
                        var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(300)};
                        bool playing=false;
                        var play=ActionButton("Prehrať",delegate{ if(playing) media.Pause(); else media.Play(); playing=!playing; });
                        var seek=new Slider { Width=150,Margin=new Thickness(10,0,6,0),VerticalAlignment=VerticalAlignment.Center,IsMoveToPointEnabled=true };
                        bool updating=false;
                        seek.ValueChanged+=delegate{if(!updating && media.NaturalDuration.HasTimeSpan)media.Position=TimeSpan.FromSeconds(seek.Value);};
                        controls.Children.Add(play);controls.Children.Add(seek);
                        timer.Tick+=delegate
                        {
                            play.Content=playing?I18n.T("Pozastaviť"):I18n.T("Prehrať");
                            if(!media.NaturalDuration.HasTimeSpan)return;
                            var length=media.NaturalDuration.TimeSpan;
                            message.Text=media.Position.ToString(@"hh\:mm\:ss")+" / "+length.ToString(@"hh\:mm\:ss");
                            updating=true;seek.Maximum=length.TotalSeconds;seek.Value=media.Position.TotalSeconds;updating=false;
                        };
                        media.MediaFailed+=(s,e)=>{timer.Stop(); media.Close(); controls.Visibility=Visibility.Collapsed;fail(e.ErrorException??new IOException());};
                        media.MediaEnded+=delegate {media.Stop();playing=false;};
                        d.Closed+=delegate {timer.Stop();media.Close();};
                        var container=new Grid();
                        container.Children.Add(new TextBlock{Text=Path.GetFileName(path),FontSize=21,HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center});
                        container.Children.Add(media);host.Child=container;
                        media.MediaOpened+=delegate {if(media.HasVideo)container.Children[0].Visibility=Visibility.Collapsed;};
                        media.Source=new Uri(path);media.Play();playing=true;timer.Start();
                    }
                    else if(ext==".pdf")
                    {
                        var file=await StorageFile.GetFileFromPathAsync(path);
                        var pdf=await PdfDocument.LoadFromFileAsync(file);
                        uint index=0;
                        var image=new Image {Stretch=Stretch.Uniform};host.Child=image;
                        var back=ActionButton("Späť",delegate{});var next=ActionButton("Dopredu",delegate{});
                        controls.Children.Add(back);controls.Children.Add(next);
                        Func<Task> show=async delegate
                        {
                            try
                            {
                                back.IsEnabled=next.IsEnabled=false;
                                image.Source=await RenderPdf(pdf,index);
                                message.Text=(index+1)+" / "+pdf.PageCount;
                                back.IsEnabled=index>0;next.IsEnabled=index+1<pdf.PageCount;
                            }
                            catch(Exception ex){fail(ex);}
                        };
                        back.Click+=async delegate {index--;await show();};next.Click+=async delegate{index++;await show();};
                        await show();
                    }
                    else if(ExtensionIn(ext,"bmp png jpg jpeg jfif gif tif tiff ico webp"))
                    {
                        var source=await Task.Run(()=>{using(var f=File.OpenRead(path))return LoadBitmap(f);});
                        host.Child=new Image {Source=source,Stretch=Stretch.Uniform};
                        message.Text=Path.GetFileName(path);
                    }
                    else
                    {
                        string text=await Task.Run(()=>ReadText(path));
                        host.Child=new TextBox {Text=text,IsReadOnly=true,Background=Brush("Inset"),Foreground=Brush("Text"),
                            FontFamily=new FontFamily("Consolas"),BorderThickness=new Thickness(0),Padding=new Thickness(10),
                            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto};
                        message.Text=FileRow.FormatSize(new FileInfo(path).Length);
                    }
                }
                catch(Exception ex){fail(ex);}
            };
            d.ShowDialog();
        }
    }
}
