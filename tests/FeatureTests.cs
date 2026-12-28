using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using Com=System.Runtime.InteropServices.ComTypes;
using Microsoft.Win32;

class FeatureTests
{
    const BindingFlags Flags = BindingFlags.Static | BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static Assembly app;
    // Expose only OLE formats, like an external owner, without overwriting the user's clipboard.
    sealed class OleOwner : Com.IDataObject
    {
        readonly Com.IDataObject data;
        public OleOwner(DataObject source) { data = (Com.IDataObject)source; }
        public int QueryGetData(ref Com.FORMATETC f) { return data.QueryGetData(ref f); }
        public void GetData(ref Com.FORMATETC f, out Com.STGMEDIUM m) { data.GetData(ref f,out m); }
        public void GetDataHere(ref Com.FORMATETC f,ref Com.STGMEDIUM m) { data.GetDataHere(ref f,ref m); }
        public int GetCanonicalFormatEtc(ref Com.FORMATETC f,out Com.FORMATETC c) { return data.GetCanonicalFormatEtc(ref f,out c); }
        public Com.IEnumFORMATETC EnumFormatEtc(Com.DATADIR d) { return data.EnumFormatEtc(d); }
        public int EnumDAdvise(out Com.IEnumSTATDATA e) { return data.EnumDAdvise(out e); }
        public int DAdvise(ref Com.FORMATETC f,Com.ADVF a,Com.IAdviseSink s,out int c) { return data.DAdvise(ref f,a,s,out c); }
        public void DUnadvise(int c) { data.DUnadvise(c); }
        public void SetData(ref Com.FORMATETC f,ref Com.STGMEDIUM m,bool r) { throw new NotSupportedException(); }
    }
    static object Call(string type, string name, params object[] args)
    {
        try { return app.GetType("FileHelm." + type, true).GetMethod(name, Flags).Invoke(null,args); }
        catch(TargetInvocationException ex){throw ex.InnerException;}
    }
    static void Check(bool success, string message)
    {
        if (!success) throw new Exception(message);
        Console.WriteLine("PASS " + message);
    }
    static void Reject(Action action, string message)
    {
        try { action(); } catch(IOException) { Check(true,message); return; }
        throw new Exception(message);
    }
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref Com.STGMEDIUM medium);
    [DllImport("shell32.dll",CharSet=CharSet.Unicode)] static extern uint DragQueryFile(IntPtr hdrop,uint index, System.Text.StringBuilder buffer, int size);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr handle);
    static void VerifyOle(DataObject data, string file, int expected)
    {
        var native = (Com.IDataObject)data;
        var fmt = new Com.FORMATETC { cfFormat=15, dwAspect=Com.DVASPECT.DVASPECT_CONTENT, lindex=-1, tymed=Com.TYMED.TYMED_HGLOBAL };
        Com.STGMEDIUM medium;
        native.GetData(ref fmt,out medium);
        try {
            var path = new System.Text.StringBuilder(1000);
            DragQueryFile(medium.unionmember,0,path,1000);
            Check(path.ToString()==file, "Windows CF_HDROP file path");
        } finally { ReleaseStgMedium(ref medium); }
        fmt.cfFormat = unchecked((short)DataFormats.GetDataFormat("Preferred DropEffect").Id);
        native.GetData(ref fmt,out medium);
        try {
            var ptr = GlobalLock(medium.unionmember);
            try { Check(ptr!=IntPtr.Zero && Marshal.ReadInt32(ptr)==expected,"Windows drop effect "+expected); }
            finally { GlobalUnlock(medium.unionmember); }
        } finally { ReleaseStgMedium(ref medium); }
    }

    static string Transfer(string source,string folder,bool move,string choice=null,string name=null)
    {
        bool prompted=false;
        Action<object> resolve=conflict=>{
            prompted=true;
            if (choice==null) throw new Exception("Unexpected conflict");
            if (choice=="Skip") return;
            try { conflict.GetType().GetMethod(choice,Flags).Invoke(conflict,name==null?null:new object[]{name}); }
            catch(TargetInvocationException ex){throw ex.InnerException;}
        };
        var result=(string)Call("FileOperations","Transfer",source,folder,move,resolve);
        if (prompted!=(choice!=null)) throw new Exception("Missing conflict: "+source);
        return result;
    }

    static void Conflicts(string root)
    {
        var src=Directory.CreateDirectory(Path.Combine(root,"src")).FullName;
        var dst=Directory.CreateDirectory(Path.Combine(root,"dst")).FullName;
        var file=Path.Combine(src,"book.v2.txt");
        var target=Path.Combine(dst,"book.v2.txt");
        File.WriteAllText(file,"new");
        File.WriteAllText(target,"old");
        string[] languages={"en","sk","de","fr","es","uk","ru"};
        string[] suffixes={"-copy","-kópia","-Kopie","-copie","-copia","-копія","-копия"};
        for(int i=0;i<languages.Length;i++)
        {
            Call("I18n","Select",languages[i]);
            var copy=Transfer(file,dst,false,"SaveCopy");
            Check(copy==Path.Combine(dst,"book.v2"+suffixes[i]+".txt") && File.ReadAllText(copy)=="new","copy name "+languages[i]);
        }
        Call("I18n","Select","en");
        var next=Transfer(file,dst,true,"SaveCopy");
        Check(next==Path.Combine(dst,"book.v2-copy (2).txt") && !File.Exists(file) && File.ReadAllText(target)=="old" &&
            File.ReadAllText(next)=="new","move as numbered copy preserves existing files");
        File.WriteAllText(file,"edited");
        Reject(()=>Transfer(file,dst,true,"Rename","../escaped.txt"),"no path traversal");
        Reject(()=>Transfer(file,dst,true,"Rename","book.v2-copy.txt"),"no accidental overwrite via rename");
        Reject(()=>Transfer(file,src,false,"Replace"),"cannot overwrite self");
        string renamed=Transfer(file,dst,true,"Rename","iné.txt");
        Check(renamed==Path.Combine(dst,"iné.txt") && !File.Exists(file) && File.ReadAllText(renamed)=="edited" &&
            File.ReadAllText(target)=="old","custom rename moves only source");
        File.WriteAllText(file,"copy");
        Transfer(file,dst,false,"Replace");
        Check(File.Exists(file) && File.ReadAllText(target)=="copy","overwrite during copy");
        File.WriteAllText(file,"move");
        using(var locked=File.Open(target,FileMode.Open,FileAccess.Read,FileShare.None))
            Reject(()=>Transfer(file,dst,false,"Replace"),"locked target refuses replacement");
        Check(File.ReadAllText(target)=="copy" && File.ReadAllText(file)=="move" &&
            !Directory.GetFileSystemEntries(dst,".filehelm-*").Any(),"failed overwrite preserves both, cleans temp");
        Transfer(file,dst,true,"Replace");
        Check(!File.Exists(file) && File.ReadAllText(target)=="move","overwrite during move");
        var dot=Path.Combine(src,".env");
        File.WriteAllText(dot,"data");
        Check(Transfer(dot,src,false,"SaveCopy")==dot+"-copy" && Transfer(dot,src,false,"SaveCopy")==dot+"-copy (2)","dotfile suffix");
        var folder=Directory.CreateDirectory(Path.Combine(src,"a.b")).FullName;
        var other=Directory.CreateDirectory(Path.Combine(dst,"a.b")).FullName;
        Directory.CreateDirectory(Path.Combine(folder,"sub"));
        Directory.CreateDirectory(Path.Combine(other,"sub"));
        File.WriteAllText(Path.Combine(folder,"sub","a"),"new");
        File.WriteAllText(Path.Combine(other,"sub","a"),"old");
        File.WriteAllText(Path.Combine(other,"keep"),"keep");
        Check(Transfer(folder,dst,false,"SaveCopy")==other+"-copy" && File.Exists(Path.Combine(other+"-copy","sub","a")),"dotted folder");
        Transfer(folder,dst,true,"Replace");
        Check(!Directory.Exists(folder) && File.ReadAllText(Path.Combine(other,"sub","a"))=="new" &&
            File.ReadAllText(Path.Combine(other,"keep"))=="keep","recursive merge retains unrelated files");
        var nested=Directory.CreateDirectory(Path.Combine(other,"a.b")).FullName;
        Reject(()=>Transfer(nested,dst,true,"Replace"),"cannot merge into ancestor");
        var mismatch=Path.Combine(src,"a.b");
        File.WriteAllText(mismatch,"x");
        Reject(()=>Transfer(mismatch,dst,true,"Replace"),"cannot replace folder with file");
        Check(Transfer(mismatch,dst,true,"SaveCopy")==Path.Combine(dst,"a-copy.b") && Directory.Exists(other),"type mismatch allows save copy");
    }

    static void Files(string root)
    {
        var input=Path.Combine(root,"Priečinok šč");
        var output=Path.Combine(root,"Výstup ü");
        Directory.CreateDirectory(input);
        Directory.CreateDirectory(output);
        var file=Path.Combine(input,"výber test.txt");
        File.WriteAllText(file,"Ahoj");
        var to=Path.Combine(output,Path.GetFileName(file));
        var dir=Path.Combine(input,"test");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir,"b"),"data");
        foreach(bool cut in new[]{true,false})
        {
            var data=(DataObject)Call("TransferClipboard","Create",new[]{file,dir},cut);
            VerifyOle(data,file,cut?2:1);
            var result=Call("TransferClipboard","Read",new DataObject(new OleOwner(data)),0u);
            Check((bool)result.GetType().GetField("Move",Flags).GetValue(result)==cut,"cut/copy identification");
            Check(((string[])result.GetType().GetField("Paths",Flags).GetValue(result)).SequenceEqual(new[]{file,dir}),"multi-file clipboard paths");
            result.GetType().GetMethod("Completed",Flags).Invoke(result,new object[]{file});
            Check(((string[])result.GetType().GetProperty("Remaining",Flags).GetValue(result,null)).Length==(cut?1:2),"partial move retains pending items");
        }
        var external=new DataObject(DataFormats.FileDrop,new[]{file});
        var copy=Call("TransferClipboard","Read",external,0u);
        Check(!(bool)copy.GetType().GetField("Move",Flags).GetValue(copy),"external file list defaults to copy");
        Transfer(file,input,true);
        Check(File.ReadAllText(file)=="Ahoj","cut to same folder");
        Transfer(file,input,false,"SaveCopy");
        Check(File.ReadAllText(Path.Combine(input,"výber test-copy.txt"))=="Ahoj","copy to same folder");
        File.WriteAllText(to,"Original");
        Check(Transfer(file,output,true,"Skip")==null,"skip move");
        Check(File.ReadAllText(to)=="Original" && File.ReadAllText(file)=="Ahoj","both versions preserved");
        File.Delete(to);
        Transfer(file,output,true);
        Check(File.ReadAllText(to)=="Ahoj" && !File.Exists(file),"cut file with Unicode and spaces");
        Reject(()=>Transfer(dir,dir,true),"cannot move folder into itself");
        Transfer(dir,output,true);
        Check(!Directory.Exists(dir)&&File.ReadAllText(Path.Combine(output,"test","b"))=="data","cut directory");
        Call("FileOperations","DeletePermanently",to);
        Check(!File.Exists(to),"permanent file deletion");
        Call("FileOperations","DeletePermanently",output);
        Check(!Directory.Exists(output)&&Directory.Exists(input),"nested permanent folder deletion and sibling preserved");
        foreach(string code in new[]{"en","de","fr","es","uk","ru","sk"})
        {
            Call("I18n","Select",code);
            string label=(string)Call("I18n","LoadFilter",":folder");
            Check((string)Call("I18n","SaveFilter",label)==":folder" && (string)Call("I18n","LoadFilter","Priečinok")==label,"localized filter "+code);
        }
    }

    static void Association()
    {
        string key=@"Software\FileHelm.Test-"+Guid.NewGuid().ToString("N");
        string path=app.Location;
        using(var user=Registry.CurrentUser)
        {
            try {
                using(var shell=user.CreateSubKey(key))
                {
                    foreach(var previous in new string[]{null,"none","OtherManager",""})
                    {
                        if(previous!=null)shell.SetValue("",previous);
                        Call("FolderHandler","Configure",shell,path,true);
                        Call("FolderHandler","Configure",shell,path,true);
                        using(var cmd=shell.OpenSubKey(@"FileHelm.OpenFolder\command"))
                            Check((string)shell.GetValue("")=="FileHelm.OpenFolder" && (string)cmd.GetValue("")=="\""+path+"\" \"%1\"","registered verb and quoted path");
                        Call("FolderHandler","Configure",shell,path,false);
                        Check((string)shell.GetValue("")==previous && shell.SubKeyCount==0,"restore previous folder command "+(previous??"(absent)"));
                    }
                    Call("FolderHandler","Configure",shell,path,true);
                    shell.SetValue("","Later change");
                    Call("FolderHandler","Configure",shell,path,false);
                    Check((string)shell.GetValue("")=="Later change","preserve later changes");
                }
            } finally {user.DeleteSubKeyTree(key,false);}
        }
    }

    [STAThread] static int Main(string[] args)
    {
        var test=Directory.CreateDirectory(Path.GetFullPath("FeatureTest-"+Guid.NewGuid().ToString("N")));
        try {
            app=Assembly.LoadFrom(Path.GetFullPath(args[0]));
            if(args.Length>1 && args[1]=="registry") Association();
            else { Files(test.FullName); Conflicts(test.FullName); }
            return 0;
        }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally {test.Delete(true);}
    }
}
