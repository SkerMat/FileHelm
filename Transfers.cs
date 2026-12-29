using System;
using System.IO;
using System.Linq;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace FileHelm
{
    internal sealed class TransferProgress
    {
        readonly Stopwatch elapsed = new Stopwatch();
        volatile bool cancelled, paused;
        long total, done, bytes;
        int current, count;
        string file;
        internal bool Paused { get { return paused; } }
        internal void Pause(bool value)
        {
            lock (this)
            {
                paused = value;
                if (paused) elapsed.Stop(); else { elapsed.Start(); Monitor.PulseAll(this); }
            }
        }
        internal void Cancel() { cancelled=true; Pause(false); }
        internal void Check()
        {
            if (paused) lock(this) while(paused && !cancelled) Monitor.Wait(this);
            if (cancelled) throw new OperationCanceledException();
        }

        long Measure(string path)
        {
            Check();
            var attributes=File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint)!=0) return 0;
            if ((attributes & FileAttributes.Directory)==0) return new FileInfo(path).Length;
            long length=0;
            foreach(var item in new DirectoryInfo(path).EnumerateFileSystemInfos())
            {
                Check();
                if ((item.Attributes & FileAttributes.ReparsePoint)!=0) continue;
                length += item is DirectoryInfo ? Measure(item.FullName) : ((FileInfo)item).Length;
            }
            return length;
        }

        internal long[] Prepare(string[] paths,string folder,bool moving)
        {
            long[] sizes=new long[paths.Length];
            for(int i=0;i<paths.Length;i++)
            {
                Check();
                // A same-volume move only renames an entry, even for a large folder.
                if (moving && string.Equals(Path.GetPathRoot(paths[i]),Path.GetPathRoot(folder),StringComparison.OrdinalIgnoreCase)) continue;
                try { sizes[i]=Measure(paths[i]); }
                catch(IOException) { }
                catch(UnauthorizedAccessException) { }
            }
            lock(this) { total=sizes.Sum(); count=paths.Length; if (!paused) elapsed.Start(); }
            return sizes;
        }
        internal void Begin(string path)
        {
            Check();
            lock(this) { current++; file=path; }
        }
        internal void FinishItem(long planned, long before)
        {
            lock(this) total=Math.Max(done,total-planned+done-before);
        }
        internal long Done { get { lock(this) return done; } }

        delegate uint CopyCallback(long size,long transferred,long streamSize,long streamTransferred,
            uint stream,uint reason,IntPtr from,IntPtr to,IntPtr state);
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool CopyFileEx(string from,string to,CopyCallback callback,IntPtr state,IntPtr cancel,uint flags);

        internal void CopyFile(string from,string to)
        {
            Check();
            long previous=0;
            lock(this) file=from;
            CopyCallback callback=delegate(long size,long transferred,long streamSize,long streamTransferred,
                uint stream,uint reason,IntPtr source,IntPtr target,IntPtr state)
            {
                try { Check(); }
                catch(OperationCanceledException) { return 1; }
                lock(this)
                {
                    long delta=Math.Max(0,transferred-previous);
                    done+=delta; bytes+=delta; previous=transferred;
                }
                return 0;
            };
            // Keep Windows copy semantics (timestamps, attributes, alternate streams).
            if (!CopyFileEx(from,to,callback,IntPtr.Zero,IntPtr.Zero,1))
            {
                int error=Marshal.GetLastWin32Error();
                Check();
                throw new IOException(new Win32Exception(error).Message);
            }
        }

        internal void Display(TextBlock name,TextBlock rate,ProgressBar meter)
        {
            lock(this)
            {
                name.Text=count==0?I18n.T("Pripravujem prenos…"):current+" / "+count+"    "+file;
                double ratio=total>0?(double)done/total:count==0?0:(double)Math.Max(0,current-1)/count;
                meter.IsIndeterminate=count==0;
                meter.Value=Math.Min(1,ratio);
                double speed=bytes/Math.Max(.1,elapsed.Elapsed.TotalSeconds);
                double remaining=speed>0?(total-done)/speed:0;
                rate.Text=paused?I18n.T("Pozastavené"):count==0?"":meter.Value.ToString("P0")+
                    (speed>0?"   ·   "+FileRow.FormatSize((long)speed)+"/s":"")+
                    (remaining>0 && remaining<8640000?"   ·   ≈ "+TimeSpan.FromSeconds(Math.Ceiling(remaining)).ToString(remaining>=86400?@"d\.hh\:mm\:ss":@"hh\:mm\:ss"):"");
            }
        }
    }

    internal sealed partial class Explorer
    {
        TransferProgress progress;
        DispatcherTimer progressTimer;
        void SetupTransferBar()
        {
            var pause=Find<Button>("PauseTransfer");
            pause.Click+=delegate
            {
                if (progress==null) return;
                progress.Pause(!progress.Paused);
                pause.Content=progress.Paused?I18n.T("Pokračovať"):I18n.T("Pozastaviť");
            };
            Find<Button>("CancelTransfer").Click+=delegate { if(progress!=null) progress.Cancel(); };
            progressTimer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(150) };
            progressTimer.Tick+=delegate
            {
                if(progress==null) return;
                progress.Display(Find<TextBlock>("TransferName"),Find<TextBlock>("TransferRate"),Find<ProgressBar>("TransferMeter"));
                var bar=Find<DockPanel>("TransferBar");
                if(bar.Visibility!=Visibility.Visible)
                {
                    bar.Visibility=Visibility.Visible;
                    UpdateFooter();
                }
            };
        }

        void StartTransfer(string[] paths,string folder,bool moving,TransferClipboard clipboard)
        {
            if(working || paths.Length==0) return;
            progress=new TransferProgress();
            Find<Button>("PauseTransfer").Content=I18n.T("Pozastaviť");
            progressTimer.Start();
            Run(moving?I18n.T("Presúvam položky…"):I18n.T("Kopírujem položky…"),
                ()=>clipboard==null?TransferBatch(paths,folder,moving,null):PasteItems(clipboard,folder),
                delegate
                {
                    progressTimer.Stop();
                    progress=null;
                    Find<DockPanel>("TransferBar").Visibility=Visibility.Collapsed;
                    UpdateFooter();
                    if(clipboard==null) return;
                    try { clipboard.Finish(); }
                    catch(ExternalException) { Status(I18n.T("Schránka je momentálne nedostupná. Skús to znova.")); }
                });
        }

        string TransferBatch(string[] paths,string folder,bool move,TransferClipboard clipboard)
        {
            var resolve=BatchResolver(paths.Length);
            var job=progress;
            var sizes=job==null?null:job.Prepare(paths,folder,move);
            return ProcessItems(Enumerable.Range(0,paths.Length),i=>paths[i],i=>
            {
                string path=paths[i];
                long before=0;
                if(job!=null) { job.Begin(path); before=job.Done; }
                try
                {
                    if(!TransferItem(path,folder,move,resolve)) return false;
                    if(clipboard!=null) clipboard.Completed(path);
                    return true;
                }
                finally { if(job!=null) job.FinishItem(sizes[i],before); }
            },clipboard!=null?I18n.T("Vložené položky:"):move?I18n.T("Presunuté položky:"):I18n.T("Skopírované položky:"));
        }
    }
}
