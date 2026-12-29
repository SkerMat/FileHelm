using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;

namespace FileHelm
{
    internal sealed class SearchQuery
    {
        readonly List<Func<FileSystemInfo,bool>> filters = new List<Func<FileSystemInfo,bool>>();
        readonly List<string> text = new List<string>();

        internal SearchQuery(string query)
        {
            foreach (Match match in Regex.Matches(query, @"(?:[^\s""]+|""[^""]*"")+"))
            {
                string word=match.Value.Replace("\"","");
                int colon=word.IndexOf(':');
                string key=colon<0 ? "" : word.Substring(0,colon).ToLowerInvariant();
                string value=word.Substring(colon+1);
                if (key=="content" && value.Length>0) text.Add(value);
                else if (key=="ext")
                {
                    var extensions=new HashSet<string>(value.Split(',').Select(x=>"."+x.Trim().TrimStart('.')),StringComparer.OrdinalIgnoreCase);
                    filters.Add(f=>f is FileInfo && extensions.Contains(f.Extension));
                }
                else if (key=="size")
                {
                    var m=Regex.Match(value.ToUpperInvariant(),@"^(>=|<=|>|<|=)?(\d+(?:[.,]\d+)?)\s*([KMGT]?)(?:I?B)?$");
                    double number;
                    if(!m.Success || !double.TryParse(m.Groups[2].Value.Replace(',','.'),NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out number))
                        filters.Add(f=>false);
                    else
                    {
                        double size=number;
                        if(m.Groups[3].Length>0) size=number*Math.Pow(1024,1+"KMGT".IndexOf(m.Groups[3].Value,StringComparison.Ordinal));
                        filters.Add(f=>f is FileInfo && Compare(((FileInfo)f).Length,size,m.Groups[1].Value));
                    }
                }
                else if(key=="date")
                {
                    var op=Regex.Match(value,@"^[<>=]+").Value;
                    var date=value.Substring(op.Length).ToLowerInvariant();
                    DateTime day;
                    if(date=="today") day=DateTime.Today;
                    else if(date=="yesterday") day=DateTime.Today.AddDays(-1);
                    else if(!DateTime.TryParseExact(date,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out day))
                    { filters.Add(f=>false); continue; }
                    filters.Add(f=>Compare(f.LastWriteTime.Date.Ticks,day.Ticks,op));
                }
                else if(word.IndexOfAny(new[]{'*','?'})>=0)
                    filters.Add(f=>Glob(f.Name,word));
                else filters.Add(f=>f.Name.IndexOf(word,StringComparison.OrdinalIgnoreCase)>=0);
            }
        }

        static bool Compare(double a,double b,string op)
        {
            switch(op) {case ">":return a>b;case ">=":return a>=b;case "<":return a<b;case "<=":return a<=b;default:return a==b;}
        }

        static bool Glob(string name,string pattern)
        {
            int i=0,p=0,star=-1,from=0;
            while(i<name.Length)
            {
                if(p<pattern.Length && pattern[p]=='*'){star=p++;from=i;}
                else if(p<pattern.Length && (pattern[p]=='?'||char.ToUpperInvariant(name[i])==char.ToUpperInvariant(pattern[p]))){i++;p++;}
                else if(star<0) return false;
                else {p=star+1;i=++from;}
            }
            while(p<pattern.Length && pattern[p]=='*') p++;
            return p==pattern.Length;
        }

        internal bool Matches(FileSystemInfo f,CancellationToken token)
        {
            foreach(var filter in filters) if(!filter(f)) return false;
            if(text.Count==0)return true;
            if(!(f is FileInfo) || f.Attributes.HasFlag(FileAttributes.ReparsePoint))return false;
            var missing=new List<string>(text);
            int overlap=text.Max(x=>x.Length)-1;
            var block=new char[16384];
            using(var file=new FileStream(f.FullName,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
            using(var reader=new StreamReader(file,Encoding.UTF8,true))
            {
                string tail="";
                while(true)
                {
                    token.ThrowIfCancellationRequested();
                    int count=reader.Read(block,0,block.Length);
                    if(count==0 || Array.IndexOf(block,'\0',0,count)>=0)return false;
                    string chunk=tail+new string(block,0,count);
                    missing.RemoveAll(x=>chunk.IndexOf(x,StringComparison.OrdinalIgnoreCase)>=0);
                    if(missing.Count==0)return true;
                    tail=chunk.Substring(Math.Max(0,chunk.Length-overlap));
                }
            }
        }
    }
}
