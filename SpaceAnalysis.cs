using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace FileHelm
{
    internal sealed partial class Inventory
    {
        internal Usage[] Ranked;
        internal bool Estimated;
        internal void AddItem(string path,long bytes,bool directory)
        {
            string name=Path.GetFileName(path);
            Children[name]=new Usage{Name=name,Location=path,Folder=directory,Bytes=bytes};
            Bytes+=bytes;
        }

        internal void AddType(string extension,long bytes)
        {
            Usage type;
            if(!Types.TryGetValue(extension,out type))Types.Add(extension,type=new Usage{Name=extension});
            type.Bytes+=bytes;
        }

        internal void Consider(Usage item)
        {
            if(Top.Count==100 && Top[99].Bytes>=item.Bytes)return;
            int index=Top.FindIndex(u=>u.Bytes<item.Bytes);
            Top.Insert(index<0?Top.Count:index,item);
            if(Top.Count>100)Top.RemoveAt(100);
        }

        internal void CountFile(string directory,string name,long bytes)
        {
            int dot=name.LastIndexOf('.');
            AddType(dot<0 || dot==name.Length-1?I18n.T("Bez prípony"):name.Substring(dot).ToLowerInvariant(),bytes);
            if(Top.Count<100 || bytes>Top[99].Bytes)
                Consider(new Usage{Name=name,Location=Path.Combine(directory,name),Bytes=bytes});
        }

        // Details are collected only on demand. A branch retains at most 100 file paths.
        internal void Measure(string folder,bool hidden,CancellationToken cancel)
        {
            var pending=new Stack<string>();
            pending.Push(folder);
            while(pending.Count>0)
            {
                cancel.ThrowIfCancellationRequested();
                string path=pending.Pop();
                var size=FolderSizes.ListForReport(path,hidden,cancel,(name,length)=>CountFile(path,name,length),pending.Push);
                Bytes+=hidden?size.RegularBytes:size.VisibleBytes;
                Skipped+=hidden?size.Skipped:size.VisibleSkipped;
            }
        }
    }

    internal sealed partial class FolderSizes
    {
        enum ReportKind { Map, Details, Branch }
        sealed class Record
        {
            internal string Folder;
            internal bool Hidden;
            internal ReportKind Kind;
            internal Inventory Data;
            internal int Created;
            internal int Cost;
        }
        // Access under gate. In-flight records are invalidated too, so a change
        // during enumeration can never make a stale result a cache hit.
        readonly LinkedList<Record> reports=new LinkedList<Record>();
        int reportCost;
        const int MaxReports=128, MaxReportItems=100000;

        void Drop(LinkedListNode<Record> node)
        {
            reportCost-=node.Value.Cost;
            reports.Remove(node);
        }

        void ClearReports(){reports.Clear();reportCost=0;}

        static bool Below(string child,string parent)
        {
            return child.Length>parent.Length && child.StartsWith(parent,StringComparison.OrdinalIgnoreCase) &&
                (parent[parent.Length-1]=='\\' || child[parent.Length]=='\\');
        }

        void InvalidateReports(string path,bool subtree)
        {
            if(string.IsNullOrEmpty(path))return;
            for(var node=reports.First;node!=null;)
            {
                var next=node.Next;
                string folder=node.Value.Folder;
                if(Inventory.Paths.Equals(folder,path) || Below(path,folder) || (subtree && Below(folder,path)))Drop(node);
                node=next;
            }
        }

        Inventory RememberReport(string folder,bool hidden,ReportKind kind,CancellationToken token,Func<Inventory> build)
        {
            token.ThrowIfCancellationRequested();
            LinkedListNode<Record> pending;
            lock(gate)
            {
                if(disposed)throw new OperationCanceledException();
                for(var node=reports.First;node!=null;node=node.Next)
                {
                    var r=node.Value;
                    // A completed branch already has everything the two detail tabs need.
                    if(r.Hidden!=hidden || (r.Kind==ReportKind.Map)!=(kind==ReportKind.Map) ||
                       !Inventory.Paths.Equals(folder,r.Folder) || r.Data==null)continue;
                    if(!watchers.ContainsKey(Path.GetPathRoot(folder)) && unchecked((uint)(Environment.TickCount-r.Created))>=60000)
                    {
                        Drop(node);break;
                    }
                    reports.Remove(node);
                    reports.AddFirst(node);
                    return r.Data;
                }
                pending=reports.AddFirst(new Record{Folder=folder,Hidden=hidden,Kind=kind});
            }
            try
            {
                var data=build();
                token.ThrowIfCancellationRequested();
                lock(gate)
                {
                    if(pending.List!=null)
                    {
                        var r=pending.Value;
                        r.Created=Environment.TickCount;
                        r.Data=data;
                        r.Cost=data.Children.Count+data.Top.Count+data.Types.Count;
                        reportCost+=r.Cost;
                        reports.Remove(pending);
                        reports.AddFirst(pending);
                        while(reports.Count>MaxReports || reportCost>MaxReportItems)Drop(reports.Last);
                    }
                }
                return data;
            }
            catch
            {
                lock(gate)if(pending.List!=null)Drop(pending);
                throw;
            }
        }

        internal static FolderSize ListForReport(string path,bool hidden,CancellationToken token,
            Action<string,long> file,Action<string> directory,bool root=false)
        {
            var children=new List<Child>();
            var size=ReadDirectory(path,children,()=>token.IsCancellationRequested,file,hidden,root);
            token.ThrowIfCancellationRequested();
            foreach(var child in children)directory(child.Path);
            return size;
        }

        internal Inventory Analyze(string path,bool hidden,bool details,CancellationToken token,Action<Inventory,int> progress)
        {
            string folder=FileOperations.Normalize(path);
            token.ThrowIfCancellationRequested();
            Watch(folder);
            return RememberReport(folder,hidden,details?ReportKind.Details:ReportKind.Map,token,delegate{
                var result=new Inventory();
                var dirs=new List<string>();
                var size=ListForReport(folder,hidden,token,(name,bytes)=>{
                    if(details)result.CountFile(folder,name,bytes);
                    result.AddItem(Path.Combine(folder,name),bytes,false);
                },dirs.Add,true);
                result.Skipped=hidden?size.Skipped:size.VisibleSkipped;
                if(details)ReadDetails(result,dirs,hidden,token);
                else
                {
                    ReadTotals(result,dirs,hidden,token,progress);
                    result.Ranked=result.Children.Values.OrderByDescending(c=>c.Bytes).ToArray();
                }
                return result;
            });
        }

        void ReadTotals(Inventory result,List<string> dirs,bool hidden,CancellationToken token,Action<Inventory,int> progress)
        {
            if(dirs.Count==0)return;
            var ready=new BlockingCollection<KeyValuePair<string,FolderSize>>();
            var estimates=new Dictionary<string,Inventory.Usage>(Inventory.Paths);
            int version;
            lock(gate)
            {
                if(disposed)throw new OperationCanceledException();
                version=generation;
                bool monitored=watchers.ContainsKey(Path.GetPathRoot(dirs[0]));
                for(int i=dirs.Count-1;i>=0;i--)
                {
                    var directory=dirs[i];
                    FolderSize estimate;
                    if(progress!=null && cache.TryEstimate(directory,out estimate))
                        estimates.Add(directory,new Inventory.Usage{Name=Path.GetFileName(directory),Location=directory,
                            Folder=true,Bytes=hidden?estimate.RegularBytes:estimate.VisibleBytes});
                    Subscribe(directory,monitored,token,s=>ready.Add(new KeyValuePair<string,FolderSize>(directory,s)));
                }
                StartWorkers();
            }

            var clock=Stopwatch.StartNew();
            int remaining=dirs.Count;
            bool first=true;
            while(remaining>0)
            {
                token.ThrowIfCancellationRequested();
                KeyValuePair<string,FolderSize> pair;
                if(ready.TryTake(out pair,100,token))
                {
                    remaining--;
                    estimates.Remove(pair.Key);
                    var size=pair.Value;
                    result.AddItem(pair.Key,hidden?size.RegularBytes:size.VisibleBytes,true);
                    result.Skipped+=hidden?size.Skipped:size.VisibleSkipped;
                }
                else lock(gate)if(generation!=version)throw new OperationCanceledException();
                if(progress!=null && remaining>0 && (result.Children.Count>0 || estimates.Count>0) &&
                    ((first && ready.Count==0) || clock.ElapsedMilliseconds>=300))
                {
                    first=false;clock.Restart();
                    // Only completed, immutable rows are passed to the dispatcher.
                    var snapshot=new Inventory{Bytes=result.Bytes+estimates.Values.Sum(c=>c.Bytes),Skipped=result.Skipped,
                        Estimated=estimates.Count>0,
                        Ranked=result.Children.Values.Concat(estimates.Values).OrderByDescending(c=>c.Bytes).Take(48).ToArray()};
                    progress(snapshot,remaining);
                }
            }
            lock(gate)ready.Dispose();
        }

        void ReadDetails(Inventory result,List<string> dirs,bool hidden,CancellationToken token)
        {
            // Keep unchanged sibling aggregates available after a write in one branch.
            var options=new ParallelOptions{CancellationToken=token,MaxDegreeOfParallelism=Math.Min(4,maxWorkers)};
            Parallel.ForEach(dirs,options,dir=>{
                var branch=RememberReport(dir,hidden,ReportKind.Branch,token,delegate{
                    var data=new Inventory();
                    data.Measure(dir,hidden,token);
                    return data;
                });
                lock(result)
                {
                    result.AddItem(dir,branch.Bytes,true);
                    result.Skipped+=branch.Skipped;
                    foreach(var type in branch.Types.Values)result.AddType(type.Name,type.Bytes);
                    foreach(var item in branch.Top)result.Consider(item);
                }
            });
        }
    }
}
