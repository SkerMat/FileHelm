using System;
using System.IO;
using System.Reflection;

// Invoke the actual desktop executable under its .NET Framework runtime.
class ZipDriver {
 const BindingFlags Flags = BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static;
 [STAThread] static int Main(string[] args){
   AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling",false);
   AppContext.SetSwitch("Switch.System.IO.BlockLongPaths",false);
   try {
     var asm=Assembly.LoadFrom(Path.GetFullPath(args[0]));
     Type ops=asm.GetType("FileHelm.FileOperations",true), row=asm.GetType("FileHelm.FileRow",true);
     if(args[1]=="pack"){
       var items=Array.CreateInstance(row,args.Length-4);
       for(int i=4;i<args.Length;i++){
         var fs=Directory.Exists(args[i])?(FileSystemInfo)new DirectoryInfo(args[i]):new FileInfo(args[i]);
         items.SetValue(Activator.CreateInstance(row,BindingFlags.Instance|BindingFlags.NonPublic,null,new object[]{fs},null),i-4);
       }
       Console.WriteLine(ops.GetMethod("Compress",Flags).Invoke(null,new object[]{items,args[2],args[3]}));
     }else if(args[1]=="unpack"){
       Console.WriteLine(ops.GetMethod("Extract",Flags).Invoke(null,new object[]{args[3],args[2]}));
     }else if(args[1]=="browse"){
       var member=asm.GetType("FileHelm.ArchiveMember",true);
       var members=(Array)member.GetMethod("Index",Flags).Invoke(null,new object[]{args[3]});
       object match=null;
       foreach(object entry in members) if((string)member.GetField("Key",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(entry)==args[4])match=entry;
       if(match==null)throw new Exception("missing entry");
       var include=Delegate.CreateDelegate(typeof(Func<string,bool>),match,member.GetMethod("Includes",BindingFlags.Instance|BindingFlags.NonPublic));
       Console.WriteLine(ops.GetMethod("ExtractSelected",Flags).Invoke(null,new object[]{args[3],args[2],include}));
     }else throw new ArgumentException("Expected pack, unpack or browse");
     return 0;
   }catch(Exception e){Console.Error.WriteLine(e.GetBaseException());return 1;}
 }
}
