using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Reflection;
using System.Threading;

class Version13Tests
{
    static Assembly app;
    const BindingFlags Flags=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Static|BindingFlags.Instance;
    static Type T(string name){return app.GetType("FileHelm."+name,true);}
    static object Run(object target,string method,params object[] args)
    {
        Type t=target as Type??target.GetType();
        return t.GetMethod(method,Flags).Invoke(target is Type?null:target,args);
    }
    static void Check(bool test,string name){if(!test)throw new Exception(name);Console.WriteLine("PASS "+name);}
    static void Reject(Action test,string name)
    {
        try{test();}catch(TargetInvocationException ex){if(ex.InnerException is IOException || ex.InnerException is OperationCanceledException){Check(true,name);return;}throw;}
        throw new Exception(name);
    }
    static object Get(object obj,string name){return obj.GetType().GetField(name,Flags).GetValue(obj);}
    static int Search(string path,string query)
    {
        return ((IList)Get(Run(T("FileOperations"),"List",path,true,query,true,CancellationToken.None),"Rows")).Count;
    }
    [STAThread] static int Main(string[] args)
    {
        app=Assembly.LoadFrom(Path.GetFullPath(args[0]));
        var root=Directory.CreateDirectory(Path.GetFullPath("FeatureTest-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var exercise=Activator.CreateInstance(T("Journal"),true);
            Action<string,string> moved=(s,d)=>{};
            Action<bool> replay=redo=>Run(exercise,"Replay",redo,moved);
            var first=Path.Combine(root,"recycle.txt");
            File.WriteAllText(first,"original");
            Run(exercise,"Begin");
            var id=(byte[])Run(T("RecycleBin"),"Delete",first);
            Check(!File.Exists(first) && id!=null,"Recycle Bin returns shell identifier");
            Run(exercise,"Deleted",first,id);
            Run(exercise,"End");
            File.WriteAllText(first,"new");
            Reject(()=>replay(false),"restore refuses occupied name");
            Check(File.ReadAllText(first)=="new","collision preserves new content");
            File.Delete(first);
            replay(false);Check(File.ReadAllText(first)=="original","restore original from Recycle Bin");
            replay(true);Check(!File.Exists(first),"redo recycling");
            replay(false);Check(File.ReadAllText(first)=="original","second restore");
            string copy=Path.Combine(root,"copy.txt");
            File.Copy(first,copy);
            Run(exercise,"Begin");Run(exercise,"Transferred",first,copy,false);Run(exercise,"End");
            replay(false);Check(!File.Exists(copy)&&File.Exists(first),"undo copy preserves source");
            replay(true);Check(File.ReadAllText(copy)=="original","redo copy");
            File.AppendAllText(copy,"!");
            Reject(()=>replay(false),"undo rejects later edit");
            string a=Directory.CreateDirectory(Path.Combine(root,"a")).FullName;
            string b=Directory.CreateDirectory(Path.Combine(root,"b")).FullName;
            string dest=Path.Combine(a,"copy.txt");
            File.Move(copy,dest);
            Run(exercise,"Begin");Run(exercise,"Transferred",copy,dest,true);Run(exercise,"End");
            replay(false);Check(File.Exists(copy)&&!File.Exists(dest),"undo move");
            replay(true);Check(File.Exists(dest)&&!File.Exists(copy),"redo move");
            string renamed=Path.Combine(a,"data.txt");
            File.Move(dest,renamed);
            Run(exercise,"Begin");Run(exercise,"Transferred",dest,renamed,true);Run(exercise,"End");
            replay(false);Check(File.Exists(dest),"undo rename");
            replay(true);Check(File.Exists(renamed),"redo rename");
            string nested=Directory.CreateDirectory(Path.Combine(a,"nested")).FullName;
            string sample=Path.Combine(nested,"my report.TXT");
            File.WriteAllText(sample,new string('x',16382)+"hello world");
            Check(Search(a,"*.txt size:>15KB date:today")==1,"combined size, mask and date");
            Check(Search(a,"ext:txt,pdf content:\"hello world\"")==1,"content crossing block boundary");
            Check(Search(a,"\"my report\"")==1 && Search(a,"d?ta.*")==1,"phrase and glob");
            Check(Search(a,"size:>=1GB")==0 && Search(a,"ext:txt size:<10B")==1,"numeric comparisons");
            Check(Search(a,"date:>=2000-01-01 ext:txt")==2,"ISO date");
            Reject(()=>Run(T("FileOperations"),"List",a,true,"",true,new CancellationToken(true)),"cancel search");
            using(var locked=new FileStream(sample,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
            {
                var denied=Run(T("FileOperations"),"List",a,true,"content:hello",true,CancellationToken.None);
                Check((int)Get(denied,"Skipped")==1,"locked content skipped without failing search");
            }
            object inv;
            using(var sizes=(IDisposable)Activator.CreateInstance(T("FolderSizes"),true))
                inv=Run(sizes,"Analyze",a,true,true,CancellationToken.None,null);
            Check((long)Get(inv,"Bytes")==new FileInfo(sample).Length+9 && ((IList)Get(inv,"Top")).Count==2,"recursive size and top files");
            Check(((IDictionary)Get(inv,"Types")).Count==1 && ((IDictionary)Get(inv,"Children")).Count==2,"types and immediate children");
            var other=Path.Combine(b,"data.txt");
            File.WriteAllText(other,"other----");
            File.SetLastWriteTimeUtc(other,File.GetLastWriteTimeUtc(renamed));
            var changes=(IList)Run(inv,"Compare",a,b,true,CancellationToken.None);
            Check(changes.Count==3,"detect same-size changed content and new subfolder");
            File.WriteAllText(other,"changed after scan");
            var diff=changes.Cast<object>().Single(p=>Get(p,"Right")!=null);
            Reject(()=>Run(T("Inventory"),"Sync",diff,b,false),"sync protects later edits");
            changes=(IList)Run(inv,"Compare",a,b,true,CancellationToken.None);
            foreach(var entry in changes)Run(T("Inventory"),"Sync",entry,b,false);
            Check(((IList)Run(inv,"Compare",a,b,true,CancellationToken.None)).Count==0,"sync matches nested directories");
            var roots=new[]{a,b,nested};
            foreach(int mode in new[]{0,1,2})
            {
                var files=(IList)Run(inv,"Duplicates",roots,mode,true,CancellationToken.None);
                Check(files.Count==4,"duplicates across overlapping roots "+mode);
                if(mode==0){
                    Run(T("Inventory"),"VerifyCopies",files[0],files[1]);
                    Reject(()=>Run(T("Inventory"),"VerifyCopies",files[0],files[0]),"cannot discard only copy");
                    Reject(()=>Run(T("Inventory"),"VerifyCopies",files[0],files[2]),"cannot discard unrelated file");
                }
            }
            var folder=Directory.CreateDirectory(Path.Combine(root,"recycle-dir")).FullName;
            File.WriteAllText(Path.Combine(folder,"nested.txt"),"retained");
            Run(exercise,"Begin");Run(exercise,"Deleted",folder,Run(T("RecycleBin"),"Delete",folder));Run(exercise,"End");
            replay(false);Check(File.ReadAllText(Path.Combine(folder,"nested.txt"))=="retained","restore folder with contents");
            var changed=Path.Combine(root,"renamed-after-conflict.txt");
            File.Move(renamed,changed);
            Run(exercise,"Begin");Run(exercise,"Transferred",renamed,changed,true);Run(exercise,"End");
            replay(false);Check(File.Exists(renamed) && !File.Exists(changed),"undo move with conflict rename");
            replay(true);Check(File.Exists(changed)&& !File.Exists(renamed),"redo move with conflict rename");
            for(int i=0;i<53;i++){
                Run(exercise,"Begin");Run(exercise,"Transferred",changed,first,false);Run(exercise,"End");
            }
            Check(((IList)Get(exercise,"undo")).Count==50,"journal limit");
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
        finally{Directory.Delete(root,true);}
    }
}
