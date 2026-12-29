using System;
using System.IO;
using System.Linq;
using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Threading;

class SavedSizeTests
{
    static Assembly app;
    const BindingFlags Flags=BindingFlags.Instance|BindingFlags.NonPublic|BindingFlags.Public;
    static object Call(object target,string method,params object[] args)
    {
        try{return target.GetType().GetMethod(method,Flags).Invoke(target,args);}
        catch(TargetInvocationException ex){throw ex.InnerException;}
    }
    static void Check(bool success,string label)
    {
        if(!success)throw new Exception(label);
        Console.WriteLine("PASS "+label);
    }
    static long Total(object sizes,string path,bool hidden=false)
    {
        var map=Call(sizes,"Analyze",path,hidden,false,CancellationToken.None,null);
        return (long)map.GetType().GetField("Bytes",Flags).GetValue(map);
    }
    static long[] Restore(object sizes,string path,params string[] children)
    {
        var type=app.GetType("FileHelm.FileRow");
        var rows=(IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(type));
        foreach(string name in children)
            rows.Add(Activator.CreateInstance(type,Flags,null,new object[]{new DirectoryInfo(Path.Combine(path,name))},null));
        Call(sizes,"RestoreCachedSizes",path,rows);
        return rows.Cast<object>().Select(r=>(bool)type.GetProperty("SizeReady",Flags).GetValue(r,null)?
            (long)type.GetProperty("Length",Flags).GetValue(r,null):-1L).ToArray();
    }
    // Exercise the non-journal path on any drive, without writing to removable media.
    static void Estimates(string root)
    {
        string path=Path.Combine(root,"data"),volume=Path.GetPathRoot(root);
        var type=app.GetType("FileHelm.SizeStore");
        var args=new object[]{Path.Combine(root,"estimates"),volume,null};
        var store=type.GetMethod("Estimates",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);
        using(var sizes=(IDisposable)Activator.CreateInstance(app.GetType("FileHelm.FolderSizes"),true))
        {
            Call(sizes,"Watch",path);
            var stores=(IDictionary)sizes.GetType().GetField("stores",Flags).GetValue(sizes);
            stores[volume]=store;
            Check(Total(sizes,path,true)==633,"measure without journal");
        }
        var file=Path.Combine(path,"b","other.bin");
        File.WriteAllBytes(file,new byte[601]);
        using(var sizes=(IDisposable)Activator.CreateInstance(app.GetType("FileHelm.FolderSizes"),true))
        {
            Call(sizes,"Watch",path);
            var cache=sizes.GetType().GetField("cache",Flags).GetValue(sizes);
            store=type.GetMethod("Estimates",BindingFlags.NonPublic|BindingFlags.Static).Invoke(null,args);
            foreach(var entry in (IEnumerable)args[2]){
                var t=entry.GetType();
                Call(cache,"Store",t.GetField("Path",Flags).GetValue(entry),t.GetField("Size",Flags).GetValue(entry),true,store);
            }
            var rowType=app.GetType("FileHelm.FileRow");
            var rows=(IList)Activator.CreateInstance(typeof(System.Collections.Generic.List<>).MakeGenericType(rowType));
            rows.Add(Activator.CreateInstance(rowType,Flags,null,new object[]{new DirectoryInfo(Path.Combine(path,"b"))},null));
            Call(sizes,"RestoreCachedSizes",path,rows);
            Check(((string)rowType.GetProperty("SizeText",Flags).GetValue(rows[0],null)).StartsWith("≈ ") &&
                !(bool)rowType.GetProperty("SizeReady",Flags).GetValue(rows[0],null),"previous total marked as pending estimate");
            Check(Total(sizes,path,true)==734,"analysis replaces estimates with verified sizes");
            Check(Restore(sizes,path,"b")[0]==601,"pane reuses verified result");
        }
        File.WriteAllBytes(file,new byte[500]);
    }
    static void Phase(string root,string phase)
    {
        string path=Path.Combine(root,"data");
        using(var sizes=(IDisposable)Activator.CreateInstance(app.GetType("FileHelm.FolderSizes"),true))
        {
            Call(sizes,"UseStorage",Path.Combine(root,"store"));
            var clock=Stopwatch.StartNew();
            var restored=Restore(sizes,path,"a","b");
            Console.WriteLine(phase+" before scan "+string.Join(",",restored)+" / "+clock.ElapsedMilliseconds+" ms");
            if(phase=="seed" || phase=="corrupt" || phase=="cleared")
                Check(restored.SequenceEqual(new long[]{-1,-1}),phase+" cache miss");
            if(phase=="warm" || phase=="edited" || phase=="hidden" || phase=="deleted" || phase=="purge"){
                Check(restored[1]==500,phase+" unchanged sibling restored");
                if(phase=="warm")Check(restored[0]==133,"restore nested totals without rescanning");
                if(phase=="edited" || phase=="hidden" || phase=="deleted")
                    Check(restored[0]==-1,phase+" invalidate ancestors");
            }
            if(phase=="purge"){Call(sizes,"Clear");return;}
            long total=phase=="edited" || phase=="hidden"?755:phase=="seed" || phase=="warm"?633:533;
            Check(Total(sizes,path,true)==total,phase+" all files");
            Check(Total(sizes,path)==total-(phase=="seed" || phase=="warm" || phase=="edited"?33:0),phase+" visible files");
        }
    }

    static void Launch(string root,string phase)
    {
        var info=new ProcessStartInfo(Assembly.GetExecutingAssembly().Location,
            "\""+app.Location+"\" \""+root+"\" "+phase){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        using(var p=Process.Start(info)){
            if(!p.WaitForExit(30000))throw new Exception("Test timed out: "+phase);
            Console.Write(p.StandardOutput.ReadToEnd());
            if(p.ExitCode!=0)throw new Exception("Test process failed: "+phase);
        }
    }
    [STAThread] static int Main(string[] args)
    {
        app=Assembly.LoadFrom(Path.GetFullPath(args[0]));
        if(args.Length==3){
            try{Phase(args[1],args[2]);return 0;}
            catch(Exception e){Console.WriteLine(e);return 1;}
        }
        var root=Directory.CreateDirectory(Path.GetFullPath("FeatureTest-"+Guid.NewGuid().ToString("N"))).FullName;
        try{
            var sub=Directory.CreateDirectory(Path.Combine(root,"data","a","nested","deep")).FullName;
            var sibling=Directory.CreateDirectory(Path.Combine(root,"data","b")).FullName;
            var nested=Path.Combine(sub,"data.bin");
            var hidden=Path.Combine(sub,"hidden.bin");
            File.WriteAllBytes(nested,new byte[100]);
            File.WriteAllBytes(hidden,new byte[33]);File.SetAttributes(hidden,FileAttributes.Hidden);
            File.WriteAllBytes(Path.Combine(sibling,"other.bin"),new byte[500]);
            Estimates(root);
            Launch(root,"seed");
            string store=Path.Combine(root,"store");
            if(!Directory.Exists(store)){Console.WriteLine("SKIP no local NTFS journal");return 0;}
            string cache=Directory.GetFiles(store,"*.bin").Single();
            if(BitConverter.ToInt64(File.ReadAllBytes(cache),8)==0){Console.WriteLine("SKIP no NTFS journal");return 0;}
            Launch(root,"warm");
            var previous=Directory.GetLastWriteTimeUtc(sub);
            File.WriteAllBytes(nested,new byte[222]);Directory.SetLastWriteTimeUtc(sub,previous);
            Launch(root,"edited");
            File.SetAttributes(hidden,FileAttributes.Normal);Launch(root,"hidden");
            File.Delete(nested);Launch(root,"deleted");
            var bytes=File.ReadAllBytes(cache);bytes[bytes.Length-1]^=1;File.WriteAllBytes(cache,bytes);
            Launch(root,"corrupt");
            Launch(root,"purge");
            Launch(root,"cleared");
            return 0;
        }catch(Exception e){Console.WriteLine(e);return 1;}
        finally{Directory.Delete(root,true);}
    }
}
