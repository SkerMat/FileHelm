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
 static void Start(){
   var a=SystemParameters.WorkArea;
   app=Activator.CreateInstance(asm.GetType("FileHelm.Explorer"),Flags,null,new object[]{new[]{Path.Combine(dir,"Projekty"),Path.Combine(dir,"Dokumenty")}},null);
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

var list=Files("left"); Console.WriteLine("Language "+w.Language);Verify(w.Language.IetfLanguageTag.ToLowerInvariant()=="en-gb","English default");
     list.SelectedIndex=0;list.SelectedItems.Add(list.Items[4]);Call("ToggleFavorites");
     Click("viewButton");Click("CompactView");Click("viewButton");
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
