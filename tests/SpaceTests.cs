using System;
using System.IO;
using System.Reflection;
using System.Linq;
using System.Collections;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

class SpaceTests
{
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static Assembly app;
    static object sizes;
    static object Field(object obj,string name){return obj.GetType().GetField(name,Flags).GetValue(obj);}
    static object Call(object obj,string name,params object[] args)
    {
        try{return obj.GetType().GetMethod(name,Flags).Invoke(obj,args);}
        catch(TargetInvocationException ex){throw ex.InnerException;}
    }
    static void Check(bool success,string label)
    {
        if(!success)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    static object Scan(string folder,bool hidden=false,bool details=false)
    {
        return Call(sizes,"Analyze",folder,hidden,details,CancellationToken.None,null);
    }
    static long Bytes(object inventory){return (long)Field(inventory,"Bytes");}
    static void Expect(string folder,long bytes,bool hidden=false,bool details=false)
    {
        for(int i=0;i<60;i++)
        {
            if(Bytes(Scan(folder,hidden,details))==bytes)return;
            Thread.Sleep(50);
        }
        throw new Exception("Cache failed to update "+folder+" expected "+bytes+" got "+Bytes(Scan(folder,hidden,details)));
    }
    static void Basic(string root)
    {
        string a=Directory.CreateDirectory(Path.Combine(root,"a")).FullName;
        string b=Directory.CreateDirectory(Path.Combine(root,"b")).FullName;
        string sub=Directory.CreateDirectory(Path.Combine(a,"sub")).FullName;
        string nested=Path.Combine(sub,"data.txt"),other=Path.Combine(b,"data.txt");
        File.WriteAllBytes(nested,new byte[100]);
        File.WriteAllBytes(other,new byte[200]);
        File.WriteAllBytes(Path.Combine(root,"top.bin"),new byte[11]);
        var h=Directory.CreateDirectory(Path.Combine(a,"secret"));
        File.WriteAllBytes(Path.Combine(h.FullName,"x"),new byte[16]);
        h.Attributes|=FileAttributes.Hidden;
        string hidden=Path.Combine(sub,"hidden.dat");
        File.WriteAllBytes(hidden,new byte[32]);File.SetAttributes(hidden,FileAttributes.Hidden);
        var map=Scan(root);
        Check(Bytes(map)==311 && ((IList)Field(map,"Top")).Count==0 && ((IDictionary)Field(map,"Types")).Count==0,"map only, hidden nodes excluded");
        var all=Scan(root,true);
        Check(Bytes(all)==359 && Bytes(Scan(a))==100 && Bytes(Scan(a,true))==148,"shared subtree totals with both visibility settings");
        var details=Scan(root,false,true);
        Check(Bytes(details)==311 && Bytes(Scan(root,true,true))==359 && ((IList)Field(details,"Top")).Count==3,"lazy details match both maps");
        Check(ReferenceEquals(map,Scan(root)) && ReferenceEquals(details,Scan(root,false,true)),"reuse map and details after navigation");
        var branch=Scan(b,false,true);
        Check(Bytes(branch)==200 && ((IList)Field(branch,"Top")).Count==1,"reuse parent details when drilling down");
        // Exercise the same restore call used by a file pane. It counts hidden files too.
        var rowType=app.GetType("FileHelm.FileRow");
        var rows=(IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(rowType));
        rows.Add(Activator.CreateInstance(rowType,Flags,null,new object[]{new DirectoryInfo(a)},null));
        Call(sizes,"RestoreCachedSizes",root,rows);
        Check((long)rowType.GetProperty("Length").GetValue(rows[0],null)==148,"analysis totals reused by file pane");
        var sibling=Scan(b);
        File.WriteAllBytes(nested,new byte[120]);
        Expect(root,331);Expect(root,331,false,true);Expect(root,379,true);
        Check(ReferenceEquals(sibling,Scan(b)) && ReferenceEquals(branch,Scan(b,false,true)),"deep resize invalidates ancestors but preserves sibling");
        File.SetAttributes(hidden,FileAttributes.Normal);Expect(root,363);
        string c=Path.Combine(root,"c");
        Directory.Move(a,c);Expect(c,152);
        for(int i=0;i<60 && !((IDictionary)Field(Scan(root),"Children")).Contains("c");i++)Thread.Sleep(50);
        Check(((IDictionary)Field(Scan(root),"Children")).Contains("c"),"renamed directory reflected");
        File.Delete(Path.Combine(c,"sub","data.txt"));Expect(root,243);
        File.WriteAllBytes(Path.Combine(c,"sub","new.bin"),new byte[50]);Expect(root,293);
        Check(Bytes(Scan(root,false,true))==293,"creation, deletion and hidden attribute changes");
        var before=Scan(root);
        Call(sizes,"Invalidate",root,true);
        Check(!ReferenceEquals(before,Scan(root)) && Bytes(Scan(root))==293,"manual refresh bypasses cache");
        Call(sizes,"Clear");
        Check(Bytes(Scan(root))==293,"global refresh");
        try{Call(sizes,"Analyze",root,false,false,new CancellationToken(true),null);throw new Exception("cancellation");}
        catch(OperationCanceledException){Check(true,"cancelled analysis");}
        string empty=Directory.CreateDirectory(Path.Combine(root,"empty")).FullName;
        Check(Bytes(Scan(empty))==0,"empty folder");
    }
    static void Benchmark(string root,string baseline)
    {
        int count=0;
        for(int i=0;i<20;i++)for(int j=0;j<20;j++)
        {
            string sub=Directory.CreateDirectory(Path.Combine(root,"group-"+i,"folder-"+j)).FullName;
            for(int k=0;k<20;k++){File.WriteAllBytes(Path.Combine(sub,k+".bin"),new byte[64]);count++;}
        }
        var original=Assembly.LoadFile(Path.GetFullPath(baseline));
        var old=Activator.CreateInstance(original.GetType("FileHelm.Inventory"),true);
        var clock=Stopwatch.StartNew();
        Call(old,"Measure",root,false,CancellationToken.None);
        double legacy=clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var data=Scan(root);
        double first=clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var again=Scan(root);
        double repeat=clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var all=Scan(root,true);
        double fromPane=clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var details=Scan(root,false,true);
        double stats=clock.Elapsed.TotalMilliseconds;
        clock.Restart();
        var next=Scan(root,false,true);
        double statsAgain=clock.Elapsed.TotalMilliseconds;
        Console.WriteLine("FILES {0} DIRS 420 | old {1:F2} ms | cold map {2:F2} | warm map {3:F3} | shared totals {4:F3} | stats {5:F2} | cached stats {6:F3}",count,legacy,first,repeat,fromPane,stats,statsAgain);
        Check(Bytes(old)==count*64 && Bytes(old)==Bytes(data) && Bytes(all)==Bytes(details) && Bytes(data)==Bytes(all),"benchmark byte totals");
        Check(ReferenceEquals(data,again)&&ReferenceEquals(details,next),"benchmark cache reuse");
    }
    [STAThread] static int Main(string[] args)
    {
        app=Assembly.LoadFile(Path.GetFullPath(args[0]));
        var root=Directory.CreateDirectory(Path.GetFullPath("FeatureTest-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            sizes=Activator.CreateInstance(app.GetType("FileHelm.FolderSizes"),true);
            if(args.Length>1)Benchmark(root,args[1]);else Basic(root);
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
        finally{if(sizes!=null)((IDisposable)sizes).Dispose();Directory.Delete(root,true);}
    }
}
