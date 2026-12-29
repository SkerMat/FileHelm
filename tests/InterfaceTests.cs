using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
class InterfaceTests {
 const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
 static Window w;
 static object app;
 static Assembly asm;
 static string dir;
 
 static void Pause(int ms){
   var f=new DispatcherFrame();var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(ms)};
   timer.Tick+=delegate{timer.Stop();f.Continue=false;};timer.Start();Dispatcher.PushFrame(f);
 }
 static object Field(string name){return app.GetType().GetField(name,Flags).GetValue(app);}
 static void Verify(bool check,string msg){if(!check)throw new Exception(msg);}
 static T Find<T>(string name) where T:FrameworkElement {return (T) w.FindName(name);}
 static void Click(string name){
   var b=(ButtonBase)w.FindName(name)??(ButtonBase)Field(name);
   b.GetType().GetMethod("OnClick",Flags).Invoke(b,null);Pause(160);
 }
 static void Start(bool restore=false){
   var a=SystemParameters.WorkArea;
   app=Activator.CreateInstance(asm.GetType("FileHelm.Explorer"),Flags,null,new object[]{restore?new string[0]:new[]{Path.Combine(dir,"Projekty"),Path.Combine(dir,"Dokumenty")}},null);
   w=(Window)Field("window");w.WindowStartupLocation=WindowStartupLocation.Manual;w.Left=a.Left+60;w.Top=a.Top+20;w.Width=w.MinWidth;w.Height=w.MinHeight;w.ShowInTaskbar=false;
    Application.Current.MainWindow=w;w.Show();w.Activate();Pause(500);
 }
 static ListView Files(string name){var p=Field(name);return (ListView)p.GetType().GetField("Files",Flags).GetValue(p);}
 static void DriveShortcuts(){
   var roots=Environment.GetLogicalDrives();
   string current=Path.GetPathRoot(dir);
   var previous=Field("active");
   Func<string,Button[]> buttons=name=>{
      var pane=Field(name);
      var bar=(WrapPanel)pane.GetType().GetField("driveButtons",Flags).GetValue(pane);
      return bar.Children.Cast<Button>().ToArray();
   };
   foreach(string side in new[]{"left","right"}){
      var row=buttons(side);
      Verify(row.Select(b=>(string)b.Tag).SequenceEqual(roots),"drive letters "+side);
      Verify(row.All(b=>b.IsVisible && b.ActualHeight<=28 && b.ActualWidth>0),"compact drive buttons");
      Verify((string)row.Single(b=>Selector.GetIsSelected(b)).Tag==current,"drive after restore");
   }
   var treeWidth=(ColumnDefinition)Field("treeWidth");
   var originalWidth=treeWidth.Width;
   treeWidth.Width=new GridLength(treeWidth.MaxWidth);
   Pause(100);
   foreach(var button in buttons("left")){
      var bar=(WrapPanel)button.Parent;
      var corner=button.TranslatePoint(new Point(button.ActualWidth,button.ActualHeight),bar);
      Verify(corner.X<=bar.ActualWidth+1 && corner.Y<=bar.ActualHeight+1,"drive visible at minimum pane width");
   }
   treeWidth.Width=originalWidth;
   Pause(100);
   var drive=DriveInfo.GetDrives().FirstOrDefault(d=>d.Name!=current && d.DriveType==DriveType.Fixed && d.IsReady);
   var right=Field("right");
   var folder=right.GetType().GetProperty("Folder",Flags);
   string old=(string)folder.GetValue(right,null);
   var target=drive==null?current:drive.Name;
   var shortcut=buttons("right").Single(b=>(string)b.Tag==target);
   typeof(Button).GetMethod("OnClick",Flags).Invoke(shortcut,null);
   for(int i=0;i<100 && (string)folder.GetValue(right,null)!=target;i++) Pause(40);
   Verify((string)folder.GetValue(right,null)==target && Field("active")==right,"drive click opens correct pane");
   Verify(Selector.GetIsSelected(shortcut) && (string)buttons("left").Single(b=>Selector.GetIsSelected(b)).Tag==current,"independent drive highlight");
   var footer=(TextBlock)right.GetType().GetField("usageInfo",Flags).GetValue(right);
   var used=(Border)right.GetType().GetField("diskFill",Flags).GetValue(right);
   TestModal(()=>Call("AnalyzeSpace"),d=>{
      var summary=Children<TextBlock>(d).FirstOrDefault(t=>t.Text.StartsWith(target) && t.ToolTip!=null);
      if(summary==null)return false;
      var bar=summary.Inlines.OfType<System.Windows.Documents.InlineUIContainer>().Single().Child as Grid;
      Verify(bar!=null && bar.IsVisible && Math.Abs(((Border)bar.Children[1]).Width-used.Width)<.1,"disk usage bar");
      string capacity=footer.Text.Split(new[]{" z "},StringSplitOptions.None).Last();
      Verify(summary.Text.Contains("Obsadené: ") && summary.Text.Contains(" z "+capacity) &&
         summary.ToolTip.ToString().Contains("Voľné: ") && summary.ToolTip.ToString().Contains("Kapacita: "+capacity),"drive capacity and tooltip");
      Console.WriteLine("Drive summary "+summary.Text+" | "+footer.Text);
      return true;
   },"drive usage, capacity and free space match the pane");
   right.GetType().GetMethod("Back",Flags).Invoke(right,null);
   for(int i=0;i<100 && (string)folder.GetValue(right,null)!=old;i++) Pause(40);
   Verify((string)folder.GetValue(right,null)==old && (string)buttons("right").Single(b=>Selector.GetIsSelected(b)).Tag==current,"history restores drive selection");
   Files(previous==Field("left")?"left":"right").Focus();
   Call("Activate",previous);
   Console.WriteLine("PASS drive buttons, navigation and history "+current+" -> "+target);
 }
 static System.Collections.Generic.IEnumerable<T> Children<T>(DependencyObject obj) where T:DependencyObject{
   for(int i=0;i<VisualTreeHelper.GetChildrenCount(obj);i++){
     var child=VisualTreeHelper.GetChild(obj,i); if(child is T) yield return (T)child;
     foreach(var nested in Children<T>(child)) yield return nested;
   }
 }
 static void Call(string method,params object[] args){app.GetType().GetMethod(method,Flags).Invoke(app,args);Pause(160);}
 static void Drag(int index,double delta){
    var grip=Children<Thumb>(Files("left")).First(g=>g.Name=="ResizeGrip" && object.Equals(((GridViewColumnHeader)g.TemplatedParent).Tag,index));
    grip.RaiseEvent(new DragDeltaEventArgs(delta,0){RoutedEvent=Thumb.DragDeltaEvent});Pause(70);
 }
 static void Language(string lang){
    var button=Find<StackPanel>("Languages").Children.OfType<Button>().Single(b=>(string)b.Tag==lang);
    button.GetType().GetMethod("OnClick",Flags).Invoke(button,null);Pause(320);
    w=Application.Current.MainWindow; w.Activate();Pause(380);
 }
 static void ConfirmDelete(bool accept, string path) {
    var timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(250)};
    bool verified=false;
    timer.Tick+=delegate {
       timer.Stop();
       var dialog=w.OwnedWindows.Cast<Window>().FirstOrDefault(d=>d.IsVisible);
       if(dialog==null)return;
       var buttons=Children<Button>(dialog).Where(b=>b.Content is string).ToArray();
       if(buttons.Length!=2 || !Children<TextBlock>(dialog).Any(t=>t.Text.Contains(path)) || !path.StartsWith(dir+Path.DirectorySeparatorChar) || !buttons[0].IsCancel || buttons[1].IsDefault){
           dialog.Close();return;
       }
       verified=true;
       var btt=buttons[accept?1:0];
       btt.GetType().GetMethod("OnClick",Flags).Invoke(btt,null);
    };
    timer.Start();
    Click("permanent");Pause(460);Verify(verified,"dialog and default cancel");
 }

 static void PanelConflict(string source,string destination){
    var file=Path.Combine(source,"F6.txt");
    var target=Path.Combine(destination,"F6.txt");
    var copy=Path.Combine(destination,"F6-kópia.txt");
    File.WriteAllText(file,"move");
    File.WriteAllText(target,"keep");
    File.WriteAllText(Path.Combine(source,"F6b.txt"),"second");
    File.WriteAllText(Path.Combine(destination,"F6b.txt"),"original");
    var pane=Field("left");
    pane.GetType().GetMethod("Go",Flags).Invoke(pane,new object[]{source,-1});
    for(int i=0;i<80 && Files("left").Items.Count!=2;i++)Pause(50);
    Verify((string)pane.GetType().GetProperty("Folder",Flags).GetValue(pane,null)==source,"source pane");
    var right=Field("right");
    Verify((string)right.GetType().GetProperty("Folder",Flags).GetValue(right,null)==destination,"destination pane");
    Call("Activate",pane);
    Files("left").SelectedIndex=0;
    Call("ToggleFavorites");
    Files("left").SelectAll();
    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(160)};
    int step=0;
    timer.Tick+=delegate{
       var dialog=w.OwnedWindows.Cast<Window>().FirstOrDefault(d=>d.IsVisible);
       if(dialog==null)return;
       Button button=step++==0 ? Children<Button>(dialog).FirstOrDefault(b=>b.IsDefault && object.Equals(b.Content,"Presunúť"))
           : Children<Button>(dialog).FirstOrDefault(b=>b.Name=="SaveCopy");
       if(button==null){dialog.Close();return;}
       if(step==2) ((CheckBox)((FrameworkElement)dialog.Content).FindName("ApplyAll")).IsChecked=true;
       typeof(Button).GetMethod("OnClick",Flags).Invoke(button,null);
    };
    timer.Start();
    Click("move");
    for(int i=0;i<100 && (bool)Field("working");i++)Pause(50);
    timer.Stop();Pause(300);
    Verify(step==2 && !File.Exists(file) && File.ReadAllText(target)=="keep" && File.ReadAllText(copy)=="move","move between panes");
    Verify(File.ReadAllText(Path.Combine(destination,"F6b-kópia.txt"))=="second" && !Directory.GetFiles(source).Any(),"second panel copy without a prompt");
    Verify(((System.Collections.Generic.List<string>)Field("favorites")).Contains(copy),"favorite follows new name");
    Console.WriteLine("PASS move between panels and favorite follows localized copy name");
 }

 static string[] PasteBatch(string[] files,string destination,Action<Window,FrameworkElement,int> respond,out string summary) {
    var type=asm.GetType("FileHelm.TransferClipboard");
    var flags=BindingFlags.Static|BindingFlags.NonPublic;
    var data=type.GetMethod("Create",flags).Invoke(null,new object[]{files,true});
    var transfer=type.GetMethod("Read",flags).Invoke(null,new object[]{data,0u});
    var task=System.Threading.Tasks.Task.Run(()=>(string)app.GetType().GetMethod("PasteItems",Flags).Invoke(app,new[]{transfer,destination}));
    int step=0;
    Exception failure=null;
    var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(160)};
    timer.Tick+=delegate{
       var dialog=w.OwnedWindows.Cast<Window>().FirstOrDefault(d=>d.IsVisible);
       if(dialog==null)return;
       try{
          if(failure!=null){dialog.Close();return;}
          respond(dialog,(FrameworkElement)dialog.Content,step++);
       }catch(Exception e){failure=e;if(dialog.IsVisible)dialog.Close();}
    };
    timer.Start();
    for(int i=0;i<120 && !task.IsCompleted;i++) Pause(50);
    timer.Stop();
    if(failure!=null)throw failure;
    Verify(task.IsCompleted,"batch timeout");
    summary=task.Result;
    return (string[])type.GetProperty("Remaining",Flags).GetValue(transfer,null);
 }

 static void ApplyAllBatches(string root){
    foreach(string choice in new[]{"Skip","Overwrite","SaveCopy","Rename","Close"}){
       var source=Directory.CreateDirectory(Path.Combine(root,choice,"src")).FullName;
       var dest=Directory.CreateDirectory(Path.Combine(root,choice,"dst")).FullName;
       string[] files=new[]{"A.txt","B.png","C","Free.txt"}.Select(n=>Path.Combine(source,n)).ToArray();
       foreach(string path in files){
          File.WriteAllText(path,"new");
          if(path!=files.Last()) File.WriteAllText(Path.Combine(dest,Path.GetFileName(path)),"old");
       }
       File.WriteAllText(Path.Combine(dest,"Fotky (2).png"),"keep");
       int prompts=0;
       string summary;
       var pending=PasteBatch(files,dest,(dialog,view,index)=>{
          prompts++;
          var all=(CheckBox)view.FindName("ApplyAll");
          Verify(all.IsVisible && all.IsChecked==false && (string)all.Content=="Použiť pre všetky","checkbox default");
          typeof(CheckBox).GetMethod("OnClick",Flags).Invoke(all,null);
          Verify(all.IsChecked==true,"checkbox toggle");
          if(choice=="Close"){dialog.Close();return;}
          Action<string> press=key=>typeof(Button).GetMethod("OnClick",Flags).Invoke(view.FindName(key),null);
          press(choice);
          if(choice=="Rename"){
             ((TextBox)view.FindName("NewName")).Text="Fotky.txt";
             press("ConfirmName");
          }
       },out summary);
       Verify(prompts==(choice=="Close"?3:1),"prompt count "+choice+" "+prompts);
       Verify(File.ReadAllText(Path.Combine(dest,"Free.txt"))=="new","no conflict unaffected");
       Verify(pending.SequenceEqual(files.Take(choice=="Skip"||choice=="Close"?3:0)),"pending "+choice);
       foreach(var path in files.Take(3))
          Verify(File.ReadAllText(Path.Combine(dest,Path.GetFileName(path)))==(choice=="Overwrite"?"new":"old"),choice+" destination");
       if(choice=="Rename"||choice=="SaveCopy"){
          foreach(var name in choice=="Rename"?new[]{"Fotky.txt","Fotky (3).png","Fotky (4)"}:new[]{"A-kópia.txt","B-kópia.png","C-kópia"})
             Verify(File.ReadAllText(Path.Combine(dest,name))=="new","batch name "+name);
          Verify(File.ReadAllText(Path.Combine(dest,"Fotky (2).png"))=="keep","numbering avoids collision");
       }
       Console.WriteLine("PASS apply all "+choice+" "+summary);
    }
 }

 static void ConflictDialogs(string source,string destination) {
    var choices=new[]{"Skip","SaveCopy","Rename","Overwrite","Close"};
    var files=choices.Concat(new[]{"NoConflict"}).Select(s=>Path.Combine(source,s+".txt")).ToArray();
    foreach(var file in files) {
       File.WriteAllText(file,"incoming");
       if(file!=files.Last()) File.WriteAllText(Path.Combine(destination,Path.GetFileName(file)),"original");
    }
    string summary;
    var remaining=PasteBatch(files,destination,(dialog,view,index)=>{
          string choice=choices[index];
          Verify(dialog.Title=="Položka už existuje" && ((TextBlock)view.FindName("ItemName")).Text==choice+".txt","conflict item");
          Verify(((TextBlock)view.FindName("Preview")).Text==choice+"-kópia.txt","copy preview");
          Verify(((Button)view.FindName("Skip")).IsCancel && !((Button)view.FindName("Overwrite")).IsDefault,"safe defaults");
          if(choice=="Close"){dialog.Close();return;}
          Action<string> press=key=>typeof(Button).GetMethod("OnClick",Flags).Invoke(view.FindName(key),null);
          press(choice);
          if(choice=="Rename"){
             var input=(TextBox)view.FindName("NewName");
             Verify(input.SelectedText=="Rename","stem selected");
             input.Text="Skip.txt"; press("ConfirmName");
             Verify(dialog.IsVisible && ((TextBlock)view.FindName("Error")).Text.Length>0,"occupied name rejected inline");
             input.Text="Vlastný názov.txt"; press("ConfirmName");
          }
    },out summary);
    Verify(summary.Contains("Preskočené: 2") && summary.Contains("Vložené položky: 4"),"batch totals");
    Verify(remaining.SequenceEqual(new[]{files[0],files[4]}) && Directory.GetFiles(source).Length==2,"skipped cut items stay pending");
    foreach(var name in new[]{"Skip","SaveCopy","Rename","Close"}) Verify(File.ReadAllText(Path.Combine(destination,name+".txt"))=="original","preserved "+name);
    foreach(var name in new[]{"SaveCopy-kópia","Vlastný názov","Overwrite","NoConflict"}) Verify(File.ReadAllText(Path.Combine(destination,name+".txt"))=="incoming","moved "+name);
    Console.WriteLine("PASS all conflict buttons, close, rename validation, mixed cut batch, pending clipboard items");
 }

 static void TestModal(Action launch,Func<Window,bool> inspect,string label) {
    bool passed=false;
    Exception error=null;
    var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(110) };
    int calls=0;
    timer.Tick+=delegate {
       var dialog=w.OwnedWindows.Cast<Window>().FirstOrDefault(d=>d.IsVisible);
       if(dialog==null)return;
       try{
         if(++calls<55 && !inspect(dialog))return;
         passed=calls<55;
         if(!passed) Console.WriteLine("Timeout "+string.Join(" | ",Children<TextBlock>(dialog).Select(x=>x.Text)));
       } catch(Exception e){error=e;}
       timer.Stop();if(dialog.IsVisible)dialog.Close();
    };
    timer.Start();launch();timer.Stop();
    if(error!=null)throw error;
    Verify(passed,label);Console.WriteLine("PASS "+label);
 }
 static void Drops(string source){
    var file=Path.Combine(source,"Drag.txt");
    File.WriteAllText(file,"dropped");
    var target=Files("right");
    var destination=Path.Combine(dir,"Dokumenty","Drag.txt");
    var data=new DataObject(DataFormats.FileDrop,new[]{file});
    var args=(DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),Flags,null,
       new object[]{data,DragDropKeyStates.ControlKey,DragDropEffects.Copy|DragDropEffects.Move,target,new Point(4,4)},null);
    args.RoutedEvent=DragDrop.PreviewDropEvent;
    target.RaiseEvent(args);
    for(int i=0;i<100 && (bool)Field("working");i++)Pause(50);
    Verify(args.Handled && File.Exists(file) && File.ReadAllText(destination)=="dropped","drop via pane");
    File.Delete(destination);
    var left=Files("left");
    var item=(ListViewItem)left.ItemContainerGenerator.ContainerFromIndex(0);
    var nested=(string)item.Content.GetType().GetProperty("FullPath").GetValue(item.Content,null);
    Verify(Directory.Exists(nested) && nested.StartsWith(dir+Path.DirectorySeparatorChar),"fixture for drop onto folder");
    args=(DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs),Flags,null,
       new object[]{data,DragDropKeyStates.ShiftKey,DragDropEffects.Copy|DragDropEffects.Move,item,new Point(5,5)},null);
    args.RoutedEvent=DragDrop.PreviewDropEvent;
    item.RaiseEvent(args);
    for(int i=0;i<100 && (bool)Field("working");i++)Pause(50);
    var moved=Path.Combine(nested,Path.GetFileName(file));
    Verify(!File.Exists(file) && File.ReadAllText(moved)=="dropped","move onto nested folder");
    File.Delete(moved); Call("Activate",Field("left"));
    Console.WriteLine("PASS WPF drop to opposite pane and move onto folder");
 }
 static void Capture(string name){
    if(Environment.GetEnvironmentVariable("FILEHELM_CAPTURE_UI")!="1")return;
    var render=new System.Windows.Media.Imaging.RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
    render.Render(w);var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();
    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(render));
    using(var f=File.Create("dist/"+name+".png"))enc.Save(f);
 }
 static void LayoutTests(){
    var pane=Field("left");
    Func<string,FrameworkElement> part=name=>(FrameworkElement)((FrameworkElement)pane.GetType().GetField("root",Flags).GetValue(pane)).FindName(name);
    Action<string> toggle=key=>{
      var b=(ToggleButton)((System.Collections.IDictionary)Field("switches"))[key];
      b.GetType().GetMethod("OnClick",Flags).Invoke(b,null);Pause(90);
    };
    var width=Files("left").ActualWidth;var height=Files("left").ActualHeight;
    Verify(part("TabRow").IsVisible && part("SearchRow").IsVisible && Find<Border>("Sidebar").IsVisible,"full layout default");
    var query=(TextBox)part("Query");
    int csv=Directory.GetFiles(Path.Combine(dir,"Projekty"),"*.csv").Length;
    query.Text="*.csv";Pause(600);
    Verify(csv>0 && Files("left").Items.Count==csv,"initial search filter");
    query.Clear();Pause(500);
    Click("viewButton");Capture("layout131");
    Verify(Children<CheckBox>(Find<Grid>("ViewPanel")).Count()==0,"no checkboxes");
    Click("ShowPreview");Click("SinglePane");
    Verify(!Find<ContentPresenter>("RightHost").IsVisible && Find<Border>("SidePreview").IsVisible,"pane controls");
    query.Text="*.csv";Pause(450);
    Click("MinimalLayout");Click("CloseView");Pause(300);Capture("minimal131");
    Verify(query.Text=="" && Files("left").Items.Count>10,"no hidden filter");
    Console.WriteLine("PASS hiding search restores unfiltered items");
    Verify(!Find<Border>("Sidebar").IsVisible && !Find<Border>("CommandFooter").IsVisible && !Find<Border>("SidePreview").IsVisible,"minimal visible bars");
    Verify(Files("left").ActualWidth>width+65 && Files("left").ActualHeight>height+80 && Files("right").IsVisible,"reclaimed space");
    Verify(!part("TabRow").IsVisible && !part("SearchRow").IsVisible && !part("AddressRow").IsVisible && part("SummaryRow").IsVisible && part("DriveRow").IsVisible,"minimal rows");
    Console.WriteLine("PASS minimal layout, full-width lists, both drives and summaries");
    pane.GetType().GetMethod("FocusLocation",Flags).Invoke(pane,null);Pause(100);
    Verify(part("AddressRow").IsVisible && part("Location").IsKeyboardFocusWithin,"temporary address bar");
    Files("left").Focus();Pause(120);
    Verify(!part("AddressRow").IsVisible,"dismiss address");
    pane.GetType().GetMethod("FocusQuery",Flags).Invoke(pane,new object[]{false});Pause(150);
    Verify(part("SearchRow").IsVisible && part("Query").IsKeyboardFocusWithin,"temporary search");
    Files("left").Focus();Pause(120);
    Verify(!part("SearchRow").IsVisible,"dismiss search");
    Console.WriteLine("PASS temporary address and search keyboard access");
    var bar=Find<DockPanel>("TransferBar");
    bar.Visibility=Visibility.Visible;Call("UpdateFooter");
    Verify(Find<Button>("CancelTransfer").IsVisible && !Find<StackPanel>("Commands").IsVisible,"transfer controls available in minimal mode");
    bar.Visibility=Visibility.Collapsed;Call("UpdateFooter");
    Verify(!Find<Border>("CommandFooter").IsVisible,"transfer bar has no idle gap");
    Console.WriteLine("PASS temporary transfer controls");
    w.Close();Pause(150);Start(true);pane=Field("left");
    Verify(!Find<Border>("Sidebar").IsVisible && !part("SearchRow").IsVisible && part("DriveRow").IsVisible,"minimal after restart");
    Click("viewButton");toggle("TreeGroup");toggle("DriveRow");toggle("SummaryRow");toggle("CommandButtons");
    Verify(Find<TreeView>("Tree").IsVisible && !Find<StackPanel>("Tools").IsVisible && !part("PaneHeader").IsVisible,"tree only and no header");
    w.Close();Pause(150);Start(true);pane=Field("left");
    Verify(Find<TreeView>("Tree").IsVisible && !Find<StackPanel>("QuickLinks").IsVisible && !part("SummaryRow").IsVisible && !part("DriveRow").IsVisible && !part("SearchRow").IsVisible && Find<Border>("CommandFooter").IsVisible,"custom layout persistence");
    Click("viewButton");Click("ToggleSidebar");Verify(!Find<Border>("Sidebar").IsVisible,"hide sidebar");
    Click("ToggleSidebar");Verify(Find<StackPanel>("Tools").IsVisible,"restore sidebar");
    Click("FullLayout");Click("FilesPage");Capture("files131");Click("CloseView");
    Verify(part("TabRow").IsVisible && part("SearchRow").IsVisible && part("DriveRow").IsVisible && part("SummaryRow").IsVisible,"full layout restored");
    Console.WriteLine("PASS custom layout persistence, sidebar controls, full layout restore");
 }
 static void MapTests(string source){
    var root=Directory.CreateDirectory(Path.Combine(dir,"MapTest")).FullName;
    var games=Directory.CreateDirectory(Path.Combine(root,"Games")).FullName;
    File.WriteAllBytes(Path.Combine(games,"big.bin"),new byte[2000000]);
    Directory.CreateDirectory(Path.Combine(root,"Empty"));
    Directory.CreateDirectory(Path.Combine(root,"Photos"));
    File.WriteAllText(Path.Combine(root,"Photos","image.jpg"),"tiny");
    File.WriteAllText(Path.Combine(root,"tiny.txt"),"x");
    File.WriteAllText(Path.Combine(root,"notes.txt"),"hello");
    var pane=Field("left");
    Call("Activate",pane);
    Action<string> go=path=>{pane.GetType().GetMethod("Go",Flags).Invoke(pane,new object[]{path,-1});Pause(320);};
    go(root);
    Func<Window,Border[]> tiles=d=>Children<Border>(d).Where(b=>b.Parent is Canvas && b.ToolTip!=null && b.Cursor==System.Windows.Input.Cursors.Hand).ToArray();
    Action<Border[]> check=blocks=>{
       var canvas=(Canvas)blocks[0].Parent;
       var areas=blocks.Select(b=>new Rect(Canvas.GetLeft(b),Canvas.GetTop(b),b.ActualWidth,b.ActualHeight)).ToArray();
       for(int i=0;i<areas.Length;i++){
         var rect=areas[i];
         Verify(rect.Width>=155 && rect.Height>=59 && rect.Right<=canvas.ActualWidth && rect.Bottom<=canvas.ActualHeight,"tile bounds "+rect);
         for(int j=0;j<i;j++)Verify(!rect.IntersectsWith(areas[j]),"map overlap");
       }
    };
    int stage=0;
    TestModal(()=>Call("AnalyzeSpace"),d=>{
       var blocks=tiles(d);
       if(blocks.Length==0)return false;
       if(stage==2)return blocks.Length==1 && blocks[0].ToolTip.ToString().Contains("big.bin");
       if(blocks.Length!=5)return false;
       Verify(Children<TextBlock>(d).Any(t=>t.Text.StartsWith(root) && !t.Text.Contains("Used:") &&
          !t.Inlines.OfType<System.Windows.Documents.InlineUIContainer>().Any()),"subfolder shows folder size only");
       check(blocks);
       var names=blocks.SelectMany(b=>Children<TextBlock>(b)).Select(t=>t.Text).ToArray();
       Verify(names.Contains("Games") && names.Contains("Empty") && names.Contains("tiny.txt") &&
          names.Any(n=>n.Contains("< 0.1 %")) && names.Any(n=>n.Contains("> 99.9 %")),"small shares");
       if(stage++==0){
          if(Environment.GetEnvironmentVariable("FILEHELM_CAPTURE_MAP")=="1"){
            var content=d;
            var bitmap=new System.Windows.Media.Imaging.RenderTargetBitmap((int)content.ActualWidth,(int)content.ActualHeight,96,96,PixelFormats.Pbgra32);
            bitmap.Render(content);var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
            using(var f=File.Create("dist/skew-map.png"))enc.Save(f);
          }
          d.Width=d.MinWidth;d.Height=d.MinHeight;
       }else{
          blocks.First(b=>b.ToolTip.ToString().StartsWith(games+"\n")).RaiseEvent(new System.Windows.Input.KeyEventArgs(
            System.Windows.Input.Keyboard.PrimaryDevice,PresentationSource.FromVisual(d),0,System.Windows.Input.Key.Enter){RoutedEvent=UIElement.KeyDownEvent});
       }
       return false;
    },"Games >99.9%, one-byte file, empty folder, resize and open folder");
    for(int i=0;i<64;i++)File.WriteAllBytes(Path.Combine(root,"file-"+i+".bin"),new byte[1]);
    Call("RefreshSizes");Pause(300);
    var seen=new System.Collections.Generic.HashSet<string>();
    bool back=false;
    TestModal(()=>Call("AnalyzeSpace"),d=>{
       var blocks=tiles(d);
       if(blocks.Length==0)return false;
       var next=Children<Button>(d).First(b=>object.Equals(b.ToolTip,"Next page"));
       var previous=Children<Button>(d).First(b=>object.Equals(b.ToolTip,"Previous page"));
       if(!Children<TextBlock>(d).Any(t=>t.Text.EndsWith(" / 69")))return false;
       check(blocks);
       if(back)return next.IsEnabled;
       foreach(var block in blocks)Verify(seen.Add(block.ToolTip.ToString().Split('\n')[0]),"duplicate tile");
       if(!next.IsEnabled){Verify(seen.Count==69 && previous.IsEnabled,"all pages reached");back=true;}
       (back?previous:next).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
       return false;
    },"all 69 map items reachable exactly once and page back");
    go(source);
 }
 static void Version13(string source){
    var pane=Field("left");var ptype=pane.GetType();
    var list=Files("left");
    Action<int> set=i=>{ptype.GetMethod("SetMode",Flags).Invoke(pane,new object[]{i});Pause(150);};
    Call("Activate",pane);
    foreach(var mode in new[]{1,2,3,4,0}){
       set(mode);
       Verify((list.View==null)==(mode!=0),"grid switch "+mode);
       list.ScrollIntoView(list.Items[list.Items.Count-1]);Pause(100);
       Verify(Children<ListViewItem>(list).Any(),"visible cards "+mode);
       if(mode!=0)Verify(Children<TextBlock>(list).Any(t=>t.Name=="Title"),"card name");
    }
    Console.WriteLine("PASS all icon sizes, tiles, scrolling and details");
    var item=list.Items.Cast<object>().First(x=>((string)x.GetType().GetProperty("Name").GetValue(x,null))=="Cenník.csv");
    list.SelectedItem=item;Call("TogglePreview",true);Pause(300);
    var panel=Find<Border>("SidePreview");
    Verify(panel.IsVisible && panel.ActualWidth>=185 && Children<TextBlock>(panel).Any(t=>t.Text=="Test"),"side preview");
    list.SelectedIndex=0;list.SelectedItem=item;Pause(330);
    Verify(Children<TextBlock>(panel).Any(t=>t.Text=="Test"),"rapid preview change");
    set(3);w.Close();Pause(130);Start(true);
    list=Files("left");pane=Field("left");
    panel=Find<Border>("SidePreview");
    Verify(panel.TranslatePoint(new Point(panel.ActualWidth,0),w).X<=w.ActualWidth-10,"preview fits minimum width");
    Verify(list.View==null && Find<Border>("SidePreview").IsVisible && Files("right").View!=null,"per-folder view persisted");
    Console.WriteLine("PASS per-folder settings and preview survive restart");
    var file=Path.Combine(source,"A-preview.png");
    File.Copy(Path.Combine(dir,"Preview.png"),file);
    Call("RefreshSizes");Pause(300);
    var photo=list.Items.Cast<object>().First(x=>(string)x.GetType().GetProperty("FullPath").GetValue(x,null)==file);
    list.SelectedItem=photo;list.ScrollIntoView(photo);Pause(650);
    Verify(Children<Image>(Find<Border>("SidePreview")).Any(image=>image.Source!=null),"image side preview");
    Verify(Children<Image>(list).Any(image=>image.Name=="Picture" && image.Source!=null),"thumbnail");
    Console.WriteLine("PASS real PNG thumbnail and side preview");
    if(Environment.GetEnvironmentVariable("FILEHELM_CAPTURE_UI")=="1"){
       var render=new System.Windows.Media.Imaging.RenderTargetBitmap((int)w.ActualWidth,(int)w.ActualHeight,96,96,PixelFormats.Pbgra32);
       render.Render(w);var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();
       enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(render));
       using(var f=File.Create("dist/ui130.png"))enc.Save(f);
    }
    var video=Environment.GetEnvironmentVariable("FILEHELM_TEST_VIDEO");
    if(!string.IsNullOrEmpty(video)){
       var path=Path.Combine(source,"A-clip"+Path.GetExtension(video));
       File.Copy(video,path);
       Call("RefreshSizes");Pause(300);
       var clip=list.Items.Cast<object>().First(x=>(string)x.GetType().GetProperty("FullPath").GetValue(x,null)==path);
       list.SelectedItem=clip;list.ScrollIntoView(clip);
       for(int turn=0;turn<20 && !Children<MediaElement>(panel).Any(m=>m.HasVideo && m.NaturalDuration.HasTimeSpan);turn++)Pause(150);
       Verify(Children<MediaElement>(panel).Any(m=>m.HasVideo),"video metadata");
       Console.WriteLine("PASS video side preview");
       var container=(ListViewItem)list.ItemContainerGenerator.ContainerFromItem(clip);
       if(Children<Image>(container).Any(i=>i.Name=="Picture" && i.Source!=null))Console.WriteLine("PASS video thumbnail");
       else Console.WriteLine("INFO Windows did not supply a video thumbnail");
       list.UnselectAll();Pause(300);File.Delete(path);
    }
    set(0);File.Delete(file);Call("RefreshSizes");Pause(200);
    Call("TogglePreview",false);list.UnselectAll();
    Console.WriteLine("PASS side preview and rapid changes");
    TestModal(()=>Call("ShowVisits"),d=>Children<CheckBox>(d).Any(),"history controls");
    TestModal(()=>Call("ComparePanels"),d=>Children<ListView>(d).Any(l=>l.Items.Count>0),"compare view");
    bool sent=false;
    TestModal(()=>Call("FindDuplicates"),d=>{
      if(!sent){
         var search=Children<Button>(d).First(b=>object.Equals(b.Content,"Search"));
         search.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));sent=true;
      }
      return Children<ListView>(d).Any(l=>l.Items.Count>=2);
    },"duplicate search and results");
    TestModal(()=>Call("AnalyzeSpace"),d=>Children<Border>(d).Any(b=>b.ToolTip!=null && b.Cursor==System.Windows.Input.Cursors.Hand),"space map");
    int step=0;
    TestModal(()=>Call("AnalyzeSpace"),d=>{
      bool map=Children<Border>(d).Any(b=>b.ToolTip!=null && b.Cursor==System.Windows.Input.Cursors.Hand);
      var labels=new[]{"Items","Largest files","Type","Map"};
      if(step==4)return map;
      if(step==0?!map:!Children<ListView>(d).Any(l=>l.Items.Count>0))return false;
      string title=labels[step++];
      var button=Children<Button>(d).First(b=>object.Equals(b.Content,title));
      button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
      return false;
    },"reopen space map, items, largest files, types and return");
 }
 static void ExtraFeatures(string source){
    var pane=Field("left");
    var ptype=pane.GetType();
    Func<string> folder=()=>(string)ptype.GetProperty("Folder",Flags).GetValue(pane,null);
    Action<string,object[]> run=(method,values)=>{ptype.GetMethod(method,Flags).Invoke(pane,values);Pause(300);};
    var extra=Path.Combine(dir,"Dokumenty");
    run("NewTab",new object[]{extra});
    Verify(folder()==extra,"new tab path");
    run("NextTab",new object[]{-1});
    Verify(folder()==source,"tab return");
    run("NextTab",new object[]{1});
    Call("SetSinglePane",true);
    Verify(!Find<ContentPresenter>("RightHost").IsVisible && !((Button)Field("move")).IsEnabled,"single pane hides target");
    Find<CheckBox>("AutoUpdates").IsChecked=false;
    w.Close();Pause(180);Start(true);pane=Field("left");
    Verify((bool)Field("singlePane") && folder()==extra && Find<CheckBox>("AutoUpdates").IsChecked==false,"restore view, tabs and update choice");
    Call("SetSinglePane",false);
    run("CloseTab",new object[]{1});
    Verify(folder()==source && Find<ContentPresenter>("RightHost").IsVisible,"restore other pane and close tab");
    Find<CheckBox>("AutoUpdates").IsChecked=true;
    Console.WriteLine("PASS tabs, single pane and session persistence");
    TestModal(()=>Call("OfferUpdate","v1.3.0"),d=>Children<TextBlock>(d).Any(t=>t.Text.Contains("v1.3.0"))
        && Children<Button>(d).Any(b=>object.Equals(b.Content,"Update") && !b.IsDefault),"update offer and dismissal");
    string txt=Path.Combine(dir,"Preview.txt");
    File.WriteAllText(txt,"sample text");
    TestModal(()=>Call("PreviewFile",txt,null),d=>Children<TextBox>(d).Any(b=>b.Text=="sample text" && b.IsReadOnly),"text preview");
    string png=Path.Combine(dir,"Preview.png");
    var bitmap=System.Windows.Media.Imaging.BitmapSource.Create(2,2,96,96,PixelFormats.Bgra32,null,new byte[16],8);
    var enc=new System.Windows.Media.Imaging.PngBitmapEncoder();
    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
    using(var file=File.Create(png))enc.Save(file);
    TestModal(()=>Call("PreviewFile",png,null),d=>Children<Image>(d).Any(b=>b.Source!=null),"image preview");
    string pdf=Path.Combine(dir,"Preview.pdf");
    string document="%PDF-1.4\n", xref="xref\n0 4\n0000000000 65535 f \n";
    int i=0;
    foreach(var obj in new[]{"/Type /Catalog /Pages 2 0 R","/Type /Pages /Kids [3 0 R] /Count 1","/Type /Page /Parent 2 0 R /Resources << >> /MediaBox [0 0 250 400]"}){
       xref+=document.Length.ToString("D10")+" 00000 n \n";
       document+=(++i)+" 0 obj\n<< "+obj+" >>\nendobj\n";
    }
    File.WriteAllText(pdf,document+xref+"trailer\n<< /Size 4 /Root 1 0 R >>\nstartxref\n"+document.Length+"\n%%EOF\n",System.Text.Encoding.ASCII);
    TestModal(()=>Call("PreviewFile",pdf,null),d=>Children<Image>(d).Any(b=>b.Source!=null),"Windows PDF preview");
    string wav=Path.Combine(dir,"Preview.wav");
    using(var writer=new BinaryWriter(File.Create(wav))){
       writer.Write(0x46464952);writer.Write(32036);writer.Write(0x45564157);writer.Write(0x20746d66);writer.Write(16);writer.Write(65537);
       writer.Write(8000);writer.Write(16000);writer.Write((short)2);writer.Write((short)16);writer.Write(0x61746164);writer.Write(32000);writer.Write(new byte[32000]);
    }
    TestModal(()=>Call("PreviewFile",wav,null),d=>Children<MediaElement>(d).Any(m=>m.NaturalDuration.HasTimeSpan),"audio preview");
    var video=Environment.GetEnvironmentVariable("FILEHELM_TEST_VIDEO");
    if(!string.IsNullOrEmpty(video)) TestModal(()=>Call("PreviewFile",video,null),d=>Children<MediaElement>(d).Any(m=>m.HasVideo && m.NaturalVideoWidth>0),"video preview");
    string zip=Path.Combine(dir,"Preview.zip");
    using(var z=System.IO.Compression.ZipFile.Open(zip,System.IO.Compression.ZipArchiveMode.Create))z.CreateEntry("docs/foo.txt");
    TestModal(()=>Call("BrowseArchive",zip),d=>Children<ListView>(d).Any(l=>l.Items.Count==1 && l.SelectedItem!=null),"archive browser");
    var selection=Files("left");
    selection.SelectedIndex=0;selection.SelectedItems.Add(selection.Items[1]);
    TestModal(()=>Call("Rename"),d=>Children<ListView>(d).Any(l=>l.Items.Count==2) && Children<TextBox>(d).Count()==4,"batch rename preview");
    selection.UnselectAll();
    Drops(source);
 }
 [STAThread] static int Main(string[] args){
   ToolTipService.InitialShowDelayProperty.OverrideMetadata(typeof(FrameworkElement),new FrameworkPropertyMetadata(60000));
   new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
   SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
   dir=Directory.CreateDirectory(Path.GetFullPath("View-"+Guid.NewGuid().ToString("N"))).FullName;
   asm=Assembly.LoadFrom(Path.GetFullPath(args[0]));
   foreach(var f in new[]{"SettingsPath","LegacyPath"})asm.GetType("FileHelm.SessionSettings").GetField(f,BindingFlags.Static|BindingFlags.NonPublic).SetValue(null,Path.Combine(dir,"settings.xml"));
   try{
     var projects=Directory.CreateDirectory(Path.Combine(dir,"Projekty")).FullName;
     Directory.CreateDirectory(Path.Combine(dir,"Dokumenty"));
     foreach(var n in new[]{"Fotografie","Grafika","Návrhy","Pracovné súbory"}) Directory.CreateDirectory(Path.Combine(projects,n));
     foreach(var n in new[]{"Cenník.csv","Poznámky.txt","Úlohy.txt"}) File.WriteAllText(Path.Combine(projects,n),"Test");
     foreach(var n in new[]{"Logo.svg","Fotka.jpg","Rozpočet.xlsx","Zápis.docx","Výkres.pdf","Zmluva.pdf","Plán.txt","Import.csv","Export.csv","Readme.md","Prehľad.html","Dáta.json","Index.js","Záloha.zip","Ukážka.cs","Archív.zip","Úvod.txt","Text.txt","Projekt.sln","Dizajn.png","Výsledky.csv"}) {
        File.WriteAllBytes(Path.Combine(projects,n),new byte[n.Length*512]);
        File.WriteAllBytes(Path.Combine(dir,"Dokumenty",n),new byte[n.Length*131]);
     }

     Start();
     if(args.Length>1 && args[1]=="map"){MapTests(projects);return 0;}
     LayoutTests();ExtraFeatures(projects);Version13(projects);MapTests(projects);

var list=Files("left"); Console.WriteLine("Language "+w.Language);Verify(w.Language.IetfLanguageTag.ToLowerInvariant()=="en-gb","English default");
     list.SelectedIndex=0;list.SelectedItems.Add(list.Items[4]);Call("ToggleFavorites");
     Click("viewButton");Click("FilesPage");Click("CompactView");Click("viewButton");
     Drag(0,55);Drag(1,-15);var grid=(GridView)list.View;double width=grid.Columns[0].Width;
     Console.WriteLine("widths "+width+" "+grid.Columns[1].Width);Verify(width>145 && grid.Columns[1].Width==60,"grip");
     Verify(((GridView)Files("right").View).Columns[1].Width==75,"independent");
     Click("settingsButton");Verify(Find<StackPanel>("Languages").Children.Count==7,"languages");
     foreach(string lang in new[]{"de","fr","es","uk","ru","sk"}){
       Language(lang);Console.WriteLine(lang+" "+w.Language+" "+Find<Button>("FolderHandler").Content);
       Verify(w.Language.IetfLanguageTag.StartsWith(lang),"language change");
       Verify(Find<StackPanel>("Favorites").Children.Count==2,"favorites retained");
       var toolbar=Find<StackPanel>("Toolbar");var button=(Button)toolbar.Children[toolbar.Children.Count-1];
       button.GetType().GetMethod("OnClick",Flags).Invoke(button,null);Pause(120);
     }
     w.Close();Pause(200);Start();Verify(Math.Abs(((GridView)Files("left").View).Columns[0].Width-width)<.01,"persist");
     Verify(w.Language.IetfLanguageTag.ToLowerInvariant()=="sk-sk","persist language");
     Click("viewButton");
     Verify(Find<Button>("ToggleSidebar").ActualWidth>60,"full sidebar label");
     Capture("menu-sk");
     foreach(string theme in new[]{"Light","Glass","Dark"}){
        var selected=Enum.Parse(Field("theme").GetType(),theme);
        Call("ApplyTheme",selected);
        Verify(Find<UniformGrid>("PaneOptions").Children.Count==6 && Find<UniformGrid>("SidebarOptions").Children.Count==4,"theme layout "+theme);
        Capture("menu-sk-"+theme);
     }
     Click("MinimalLayout");Click("CloseView");Capture("minimal-sk");
     Click("viewButton");Click("FullLayout");Click("CloseView");
     Console.WriteLine("PASS Slovak layout controls and minimum window width");
     DriveShortcuts();
     Click("settingsButton");Click("settingsButton");
     Files("left").SelectedIndex=0;Files("left").SelectedItems.Add(Files("left").Items[4]);Call("ToggleFavorites");Verify(Find<StackPanel>("Favorites").Children.Count==1,"remove");
var l=Files("left");l.UnselectAll(); Verify(l.Items.Count>0,"loaded files");
     var folder=Path.Combine(projects,"Fotografie");
     File.WriteAllText(Path.Combine(folder,"temp.txt"),"abc");
     string path=Path.Combine(projects,"Archív.zip");
     int i=0;foreach(var o in l.Items){if((string)o.GetType().GetProperty("FullPath").GetValue(o,null)==path)break;i++;}
     Verify(i<l.Items.Count,"fixture");
     l.SelectedIndex=i;Call("ToggleFavorites");
     ConfirmDelete(false,path);Verify(File.Exists(path),"cancel preserves file");
     ConfirmDelete(true,path);Verify(!File.Exists(path),"confirmed file deleted");
     Verify(((System.Collections.Generic.List<string>)Field("favorites")).Count==0,"favorite removed on delete");
     l.SelectedIndex=0;
     ConfirmDelete(true,folder);Verify(!Directory.Exists(folder),"confirmed folder deleted");
     Console.WriteLine("PASS permanent file + directory, cancel, confirmation, favorites");
     l.SelectedIndex=0;Call("ToggleFavorites");
     var fav=(DockPanel)Find<StackPanel>("Favorites").Children[0];
     var link=(Button)fav.Children[1];link.GetType().GetMethod("OnClick",Flags).Invoke(link,null);Pause(300);
     Verify((string)Field("left").GetType().GetProperty("Folder",Flags).GetValue(Field("left"),null)==Path.Combine(projects,"Grafika"),"open favorite folder");
     Console.WriteLine("PASS open favorite");
          var previous=Path.Combine(projects,"Grafika");
     var destination=Path.Combine(dir,"Dokumenty");
     var resolve=app.GetType().GetMethod("BatchResolver",Flags).Invoke(app,new object[]{1});
     Call("TransferItem",previous,destination,true,resolve);
     Verify(((System.Collections.Generic.List<string>)Field("favorites")).Contains(Path.Combine(destination,"Grafika")),"track moved favorite");
     Console.WriteLine("PASS favorites follow moves");
     PanelConflict(Directory.CreateDirectory(Path.Combine(dir,"Panel")).FullName,destination);
     ConflictDialogs(Directory.CreateDirectory(Path.Combine(dir,"Conflicts")).FullName,destination);
     ApplyAllBatches(Path.Combine(dir,"Batches"));
     return 0;
   }catch(Exception e){Console.WriteLine(e);return 1;}
   finally{if(w!=null&&w.IsVisible)w.Close();Directory.Delete(dir,true);}
 }
}
