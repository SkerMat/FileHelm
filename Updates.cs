using System;
using System.IO;
using System.IO.Compression;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace FileHelm
{
    internal sealed class ReleaseInfo
    {
        public sealed class Asset
        {
            public string name {get;set;}
            public string digest {get;set;}
        }
        public string tag_name {get;set;}
        public bool prerelease {get;set;}
        public bool draft {get;set;}
        public Asset[] assets {get;set;}
        internal Version Version;
        internal string Digest;
        internal const string Page="https://github.com/SkerMat/FileHelm/releases/";
        const string Package="FileHelm-Windows.zip";
        internal static readonly Version Current=Assembly.GetExecutingAssembly().GetName().Version;

        internal static ReleaseInfo Parse(string json)
        {
            var release=new JavaScriptSerializer().Deserialize<ReleaseInfo>(json);
            if(release==null || release.draft || release.prerelease || release.tag_name==null ||
               !Regex.IsMatch(release.tag_name,@"\Av?[0-9]+\.[0-9]+\.[0-9]+\z") ||
               !Version.TryParse(release.tag_name.TrimStart('v')+".0",out release.Version))
                throw new InvalidDataException();
            var asset=(release.assets??new Asset[0]).SingleOrDefault(a=>a.name==Package);
            if(asset!=null && Regex.IsMatch(asset.digest??"",@"\Asha256:[0-9a-fA-F]{64}\z"))
                release.Digest=asset.digest.Substring(7);
            return release;
        }

        static byte[] Fetch(string address,int limit)
        {
            var uri=new Uri(address);
            for(int i=0;i<5;i++)
            {
                if(uri.Scheme!="https" || !uri.IsDefaultPort || !(uri.Host=="api.github.com" || uri.Host=="github.com" ||
                    uri.Host=="release-assets.githubusercontent.com" || uri.Host=="objects.githubusercontent.com"))
                    throw new InvalidDataException();
                var request=(HttpWebRequest)WebRequest.Create(uri);
                request.UserAgent="FileHelm/"+Current.ToString(3);
                request.AllowAutoRedirect=false;
                request.Timeout=request.ReadWriteTimeout=limit>2000000?30000:8000;
                using(var response=(HttpWebResponse)request.GetResponse())
                {
                    if((int)response.StatusCode>=300 && (int)response.StatusCode<400)
                    { uri=new Uri(uri,response.Headers["Location"]);continue; }
                    if(response.StatusCode!=HttpStatusCode.OK || response.ContentLength>limit)throw new InvalidDataException();
                    using(var stream=response.GetResponseStream())
                    using(var body=new MemoryStream())
                    {
                        byte[] block=new byte[65536];int read;
                        while((read=stream.Read(block,0,block.Length))>0)
                        {
                            if(body.Length+read>limit)throw new InvalidDataException();
                            body.Write(block,0,read);
                        }
                        return body.ToArray();
                    }
                }
            }
            throw new InvalidDataException();
        }
        internal static ReleaseInfo Latest()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            return Parse(Encoding.UTF8.GetString(Fetch("https://api.github.com/repos/SkerMat/FileHelm/releases/latest",1024*1024)));
        }
        internal string Download(string executable)
        {
            if(Version<=Current || Digest==null)throw new InvalidDataException();
            var data=Fetch(Page+"download/"+tag_name+"/"+Package,64*1024*1024);
            return Stage(data,executable);
        }
        internal string Stage(byte[] data,string executable)
        {
            using(var sha=SHA256.Create())
                if(!string.Equals(BitConverter.ToString(sha.ComputeHash(data)).Replace("-",""),Digest,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException(I18n.T("Kontrolný súčet nesúhlasí."));
            using(var zip=new ZipArchive(new MemoryStream(data),ZipArchiveMode.Read))
            {
                var app=zip.Entries.Single(e=>e.FullName=="FileHelm.exe");
                if(app.Length<=0 || app.Length>128*1024*1024)throw new InvalidDataException();
                string path=executable+"."+Guid.NewGuid().ToString("N")+".tmp";
                try
                {
                    using(var input=app.Open())
                        FileOperations.WriteEntry(input,path,app.Name,app.Length,null,new byte[81920]);
                    var name=AssemblyName.GetAssemblyName(path);
                    if(name.Name!="FileHelm" || name.Version!=Version)throw new InvalidDataException();
                    return path;
                }
                catch { if(File.Exists(path))File.Delete(path);throw; }
            }
        }

        internal static void Install(string executable,string stage,Action<string> launch)
        {
            string backup=executable+"."+Guid.NewGuid().ToString("N")+".bak";
            File.Move(executable,backup);
            bool installed=false;
            try
            {
                File.Move(stage,executable); installed=true;
                launch(executable);
            }
            catch
            {
                if(installed) File.Move(executable,stage);
                File.Move(backup,executable);
                throw;
            }
        }
    }

    internal sealed partial class Explorer
    {
        bool checking,checkedStartup;
        void SetupUpdates(SessionSettings settings)
        {
            Find<TextBlock>("VersionLabel").Text="FileHelm "+ReleaseInfo.Current.ToString(3);
            Find<CheckBox>("AutoUpdates").IsChecked=settings.CheckUpdates;
            Find<Button>("CheckUpdates").Click+=delegate { CheckForUpdate(true); };
        }
        void StartUpdateCheck()
        {
            if(checkedStartup)return;
            checkedStartup=true;
            if(Find<CheckBox>("AutoUpdates").IsChecked==true)CheckForUpdate(false);
        }
        bool OfferUpdate(string tag)
        {
            var d=ToolWindow(I18n.T("Dostupná aktualizácia"),480,245);
            d.ResizeMode=ResizeMode.NoResize;
            d.SizeToContent=SizeToContent.Height;
            var panel=new StackPanel {Margin=new Thickness(20)};
            panel.Children.Add(new TextBlock {Text="FileHelm "+ReleaseInfo.Current.ToString(3)+"  →  "+tag,
                FontWeight=FontWeights.SemiBold,FontSize=19,Foreground=Brush("Accent")});
            panel.Children.Add(new TextBlock {Text=I18n.T("Stiahnuť z GitHubu, overiť a reštartovať FileHelm? Nastavenia zostanú zachované."),
                TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,18)});
            var actions=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right };
            var later=ActionButton("Zrušiť",()=>d.Close());
            var install=ActionButton("Aktualizovať",()=>d.DialogResult=true);
            install.BorderBrush=Brush("Accent");
            actions.Children.Add(later);actions.Children.Add(install);
            panel.Children.Add(actions);
            d.Content=panel;
            d.Loaded+=delegate {later.Focus();};
            return d.ShowDialog()==true;
        }
        async void CheckForUpdate(bool manual)
        {
            if(checking || working || closing)return;
            checking=true;
            var button=Find<Button>("CheckUpdates");
            var label=Find<TextBlock>("UpdateStatus");
            button.IsEnabled=false;label.Text=I18n.T("Načítavam…");
            try
            {
                var release=await Task.Run(()=>ReleaseInfo.Latest());
                if(closing)return;
                if(release.Version<=ReleaseInfo.Current){ label.Text=I18n.T("Používate aktuálnu verziu.");return; }
                label.Text=I18n.T("Dostupná aktualizácia")+" · "+release.tag_name;
                if(!manual && Find<CheckBox>("AutoUpdates").IsChecked!=true)return;
                while(!closing && (working || !window.IsEnabled || !window.IsActive || window.WindowState==WindowState.Minimized)) await Task.Delay(750);
                if(closing || (!manual && Find<CheckBox>("AutoUpdates").IsChecked!=true))return;
                if(release.Digest==null)
                {
                    if(Dialog(label.Text,ReleaseInfo.Page+"tag/"+release.tag_name,I18n.T("Otvoriť")))
                        Process.Start(new ProcessStartInfo(ReleaseInfo.Page+"tag/"+release.tag_name){ UseShellExecute=true });
                    return;
                }
                if(!OfferUpdate(release.tag_name))return;
                working=true;UpdateActions();
                string executable=Assembly.GetExecutingAssembly().Location;
                string stage=null;
                try
                {
                    Status(I18n.T("Sťahujem aktualizáciu…"));
                    stage=await Task.Run(()=>release.Download(executable));
                    CaptureSession().Save();
                    ReleaseInfo.Install(executable,stage,path=>{
                        using(var child=Process.Start(new ProcessStartInfo(path){UseShellExecute=false,WorkingDirectory=Path.GetDirectoryName(path)}))
                            if(child==null)throw new IOException();
                    });
                    working=false;window.Close();
                }
                catch(Exception ex)
                {
                    working=false;
                    UpdateActions();
                    Status(I18n.T("Operácia sa nedokončila."));
                    Dialog(I18n.T("Operácia sa nedokončila"),ex.Message+"\n"+ReleaseInfo.Page+"tag/"+release.tag_name,I18n.T("Zavrieť"));
                }
                finally { if(stage!=null && File.Exists(stage))File.Delete(stage); }
            }
            catch(Exception){label.Text=I18n.T("Aktualizácie sa nepodarilo skontrolovať.");}
            finally {checking=false;button.IsEnabled=true;}
        }
    }
}
