using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Security.Cryptography;
using System.Windows;

class Version12Tests
{
    const BindingFlags Flags=BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Instance|BindingFlags.Static;
    static Assembly app;
    static string root;
    static Type T(string type){return app.GetType("FileHelm."+type,true);}
    static object Call(object owner,string name,params object[] args)
    {
        Type type=owner is string?T((string)owner):owner.GetType();
        try{return type.GetMethod(name,Flags).Invoke(owner is string?null:owner,args);}
        catch(TargetInvocationException ex){throw ex.InnerException;}
    }
    static void Check(bool success,string msg){if(!success)throw new Exception(msg);Console.WriteLine("PASS "+msg);}
    static void Reject(Action action,string msg)
    {
        try{action();}catch(IOException){Check(true,msg);return;}catch(InvalidDataException){Check(true,msg);return;}
        throw new Exception(msg);
    }
    static Array Plans(string[] names,string pattern,string find,string replace)
    {
        var rows=Array.CreateInstance(T("FileRow"),names.Length);
        for(int i=0;i<names.Length;i++) rows.SetValue(Activator.CreateInstance(T("FileRow"),Flags,null,new object[]{new FileInfo(Path.Combine(root,names[i]))},null),i);
        return (Array)Call("RenamePlan","Create",rows,pattern,find,replace,1);
    }
    static void Bulk()
    {
        var names=new[]{"A.txt","B.txt",".env"};
        foreach(var n in names)File.WriteAllText(Path.Combine(root,n),n);
        Reject(()=>Call("RenamePlan","Apply",(object)Plans(names,"same","","")),"duplicate names blocked");
        Reject(()=>Plans(names,@"..\bad","",""),"unsafe target rejected");
        File.WriteAllText(Path.Combine(root,"Taken.txt"),"old");
        Reject(()=>Call("RenamePlan","Apply",(object)Plans(names,"{name}","B","Taken")),"occupied name blocked");
        var plans=Plans(names,"{n}-{name}","A","Š");
        File.Delete(Path.Combine(root,names[1]));
        Reject(()=>Call("RenamePlan","Apply",(object)plans),"rollback on missing item");
        Check(File.Exists(Path.Combine(root,names[0])) && !Directory.GetFiles(root,"*.tmp").Any(),"rename restored original");
        File.WriteAllText(Path.Combine(root,names[1]),"B.txt");
        Call("RenamePlan","Apply",(object)plans);
        var journal=Activator.CreateInstance(T("Journal"),true);
        Call(journal,"Begin");Call(journal,"Renamed",(object)plans);Call(journal,"End");
        Action<string,string> moved=(s,d)=>{};
        Call(journal,"Replay",false,moved);
        Check(names.All(n=>File.Exists(Path.Combine(root,n))),"undo batch rename");
        Call(journal,"Replay",true,moved);
        Check(File.ReadAllText(Path.Combine(root,"001-Š.txt"))=="A.txt" && File.Exists(Path.Combine(root,"003-.env")),"numbering and extensions");
    }
    static void Drag()
    {
        Func<string,DragDropKeyStates,DragDropEffects> drop=(target,keys)=>(DragDropEffects)Call("Explorer+Pane","DropEffect",new[]{@"C:\here\a"},target,keys,DragDropEffects.Copy|DragDropEffects.Move);
        Check(drop(@"C:\there",0)==DragDropEffects.Move && drop(@"D:\there",0)==DragDropEffects.Copy,"drop default by volume");
        Check(drop(@"C:\there",DragDropKeyStates.ControlKey)==DragDropEffects.Copy && drop(@"D:\there",DragDropKeyStates.ShiftKey)==DragDropEffects.Move,"drop modifier keys");
        Check(drop(@"C:\here\a\child",0)==DragDropEffects.None && drop(@"C:\here",0)==DragDropEffects.None,"drop into self or original folder blocked");
    }
    static void Progress()
    {
        string source=Directory.CreateDirectory(Path.Combine(root,"folder")).FullName;
        string folder=Directory.CreateDirectory(Path.Combine(root,"target")).FullName;
        File.WriteAllBytes(Path.Combine(source,"bytes"),new byte[2000000]);
        object job=Activator.CreateInstance(T("TransferProgress"),true);
        var sizes=(long[])Call(job,"Prepare",new[]{source},folder,false);
        Check(sizes[0]==2000000,"transfer measurement");
        Call(job,"Pause",true);
        var task=Task.Run(()=>Call("FileOperations","TransferTracked",source,folder,false,null,job));
        Thread.Sleep(100);Check(!task.IsCompleted,"pause");
        Call(job,"Pause",false);
        Check(task.Wait(5000) && File.Exists(Path.Combine(folder,"folder","bytes")) && (long)job.GetType().GetProperty("Done",Flags).GetValue(job,null)==2000000,"resume and native byte counter");
        Call(job,"Pause",true);
        string cancelTarget=Directory.CreateDirectory(Path.Combine(root,"cancel")).FullName;
        var cancelled=Task.Run(()=>{try{Call("FileOperations","TransferTracked",source,cancelTarget,false,null,job);}catch(OperationCanceledException){return true;}return false;});
        Call(job,"Cancel");
        Check(cancelled.Result && Directory.Exists(source) && Directory.GetFileSystemEntries(cancelTarget).Length==0,"cancel before publish");
    }
    static void Archives()
    {
        string zip=Path.Combine(root,"test.zip");
        using(var z=ZipFile.Open(zip,ZipArchiveMode.Create)){
            foreach(var n in new[]{"sub/a.txt","sub/b.txt","root.txt"})using(var writer=new StreamWriter(z.CreateEntry(n).Open()))writer.Write(n);
        }
        var entries=(Array)Call("ArchiveMember","Index",zip);
        Check(entries.Length==4,"implicit ZIP directory");
        var dir=entries.Cast<object>().Single(e=>(string)T("ArchiveMember").GetField("Key",Flags).GetValue(e)=="sub");
        Func<string,bool> match=s=>(bool)Call(dir,"Includes",s);
        var dest=(string)Call("FileOperations","ExtractSelected",zip,root,match);
        Check(File.ReadAllText(Path.Combine(dest,"sub","a.txt"))=="sub/a.txt" && !File.Exists(Path.Combine(dest,"root.txt")),"extract selected subtree");
        using(var z=ZipFile.Open(zip,ZipArchiveMode.Update))z.CreateEntry("../escape");
        Reject(()=>Call("ArchiveMember","Index",zip),"reject archive traversal at browse time");
    }
    static void Updates()
    {
        string stage=Path.Combine(root,"next.tmp"),exe=Path.Combine(root,"old.exe");
        File.WriteAllText(stage,"new");File.WriteAllText(exe,"old");
        Reject(()=>Call("ReleaseInfo","Install",exe,stage,new Action<string>(path=>{throw new IOException();})),"restart failure detected");
        Check(File.ReadAllText(exe)=="old" && File.ReadAllText(stage)=="new","update rollback");
        Call("ReleaseInfo","Install",exe,stage,new Action<string>(path=>Check(File.ReadAllText(path)=="new","replacement and restart callback")));
        Reject(()=>Call("ReleaseInfo","Parse","{\"tag_name\":\"v9.9.9\",\"prerelease\":true}"),"prerelease rejected");
        Reject(()=>Call("ReleaseInfo","Parse","{\"tag_name\":\"v9.9.9/else\"}"),"invalid release tag rejected");
        var json="{\"tag_name\":\"v1.10.0\",\"assets\":[{\"name\":\"FileHelm-Windows.zip\",\"digest\":\"sha256:"+new string('a',64)+"\"}]}";
        var newer=Call("ReleaseInfo","Parse",json);
        Check((Version)T("ReleaseInfo").GetField("Version",Flags).GetValue(newer)>new Version(1,2,0,0),"numeric version comparison");
        Reject(()=>Call(newer,"Stage",new byte[]{1,2,3},exe),"wrong update digest rejected");
        if(app.GetName().Name=="FileHelm"){
            var archive=Path.Combine(root,"update.zip");
            using(var zip=ZipFile.Open(archive,ZipArchiveMode.Create))zip.CreateEntryFromFile(app.Location,"FileHelm.exe");
            var data=File.ReadAllBytes(archive);
            string hash;
            using(var sha=SHA256.Create())hash=BitConverter.ToString(sha.ComputeHash(data)).Replace("-","");
            var release=Call("ReleaseInfo","Parse",json.Replace(new string('a',64),hash));
            Reject(()=>Call(release,"Stage",data,exe),"mismatched executable version rejected");
            release=Call("ReleaseInfo","Parse",json.Replace(new string('a',64),hash).Replace("1.10.0",app.GetName().Version.ToString(3)));
            var staged=(string)Call(release,"Stage",data,exe);
            Check(File.ReadAllBytes(staged).SequenceEqual(File.ReadAllBytes(app.Location)),"verified update package staged intact");
        }
        if(Environment.GetEnvironmentVariable("FILEHELM_TEST_FEED")=="1"){
            var latest=Call("ReleaseInfo","Latest");
            Check(T("ReleaseInfo").GetField("Digest",Flags).GetValue(latest)!=null,"GitHub stable release and asset digest");
        }
    }
    [STAThread] static int Main(string[] args)
    {
        app=Assembly.LoadFrom(Path.GetFullPath(args[0]));
        root=Directory.CreateDirectory("FeatureTest-"+Guid.NewGuid().ToString("N")).FullName;
        try { Bulk();Drag();Progress();Archives();Updates();return 0; }
        catch(Exception ex){Console.WriteLine(ex);return 1;}
        finally{Directory.Delete(root,true);}
    }
}
