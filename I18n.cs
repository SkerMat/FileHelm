using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media;
using System.Xml;

namespace FileHelm
{
    internal static class I18n
    {
        internal static readonly Dictionary<string,string> Languages = new Dictionary<string,string> {
            { "en", "English" }, { "de", "Deutsch" }, { "sk", "Slovenčina" }, { "fr", "Français" },
            { "es", "Español" }, { "uk", "Українська" }, { "ru", "Русский" }
        };
        static readonly Dictionary<string,string[]> table = new Dictionary<string,string[]>();
        static readonly string[] codes;
        static int index = 1;
        internal static string Code { get { return codes[index]; } }
        internal static CultureInfo Culture { get; private set; }

        static I18n()
        {
            using (var stream = typeof(I18n).Assembly.GetManifestResourceStream("FileHelm.Languages.tsv"))
            using (var reader = new StreamReader(stream))
            {
                codes = reader.ReadLine().Split('\t');
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length == 0) continue;
                    var row = line.Replace("\\n", "\n").Split('\t');
                    if (row.Length != codes.Length) throw new InvalidDataException(row[0]);
                    table.Add(row[0], row);
                }
            }
            Culture = CultureInfo.GetCultureInfo("en-GB");
        }

        internal static void Select(string code)
        {
            index = Array.IndexOf(codes, code);
            if (index < 0) index = 1;
            Culture = Code == "en" ? CultureInfo.GetCultureInfo("en-GB") : CultureInfo.CreateSpecificCulture(Code);
            Thread.CurrentThread.CurrentCulture = Culture;
            Thread.CurrentThread.CurrentUICulture = Culture;
        }

        internal static string T(string key)
        {
            string[] row;
            return table.TryGetValue(key, out row) ? row[index] : key;
        }

        internal static Window LoadWindow(Stream stream)
        {
            // Translate only static UI attributes of the embedded markup, never user paths or bindings.
            var doc = new XmlDocument { XmlResolver = null };
            doc.Load(stream);
            foreach (XmlAttribute a in doc.SelectNodes("//@Text|//@Content|//@ToolTip|//@AutomationProperties.Name"))
                if (!a.Value.StartsWith("{", StringComparison.Ordinal)) a.Value = T(a.Value);
            using (var reader = new XmlNodeReader(doc)) return (Window)XamlReader.Load(reader);
        }

        internal static string SaveFilter(string filter)
        {
            if (filter == T("Priečinok")) return ":folder";
            if (filter == T("Bez prípony")) return ":no-extension";
            return filter;
        }

        internal static string LoadFilter(string filter)
        {
            if (filter == ":folder" || filter == "Priečinok") return T("Priečinok");
            if (filter == ":no-extension" || filter == "Bez prípony") return T("Bez prípony");
            return filter;
        }

        // Vector flags also work on Windows installations without flag emoji.
        internal static ImageSource Flag(string code)
        {
            var drawing = new DrawingGroup();
            var blue = new SolidColorBrush(Color.FromRgb(21,67,156));
            var red = new SolidColorBrush(Color.FromRgb(205,32,55));
            var gold = new SolidColorBrush(Color.FromRgb(255,201,30));
            using (var dc = drawing.Open())
            {
                Action<Brush,double,double,double,double> rect = (b,x,y,w,h) => dc.DrawRectangle(b,null,new Rect(x,y,w,h));
                rect(Brushes.White,0,0,30,20);
                switch (code)
                {
                    case "en":
                        rect(blue,0,0,30,20);
                        foreach (var pen in new[] { new Pen(Brushes.White,4), new Pen(red,1.5) })
                        {
                            dc.DrawLine(pen,new Point(0,0),new Point(30,20));
                            dc.DrawLine(pen,new Point(30,0),new Point(0,20));
                        }
                        rect(Brushes.White,11,0,8,20); rect(Brushes.White,0,6,30,8);
                        rect(red,12.5,0,5,20); rect(red,0,7.5,30,5); break;
                    case "de": rect(Brushes.Black,0,0,30,7); rect(red,0,7,30,6); rect(gold,0,13,30,7); break;
                    case "fr": rect(blue,0,0,10,20); rect(red,20,0,10,20); break;
                    case "es": rect(red,0,0,30,20); rect(gold,0,5,30,10); rect(red,7,8,3,4); break;
                    case "uk": rect(blue,0,0,30,10); rect(gold,0,10,30,10); break;
                    default:
                        rect(blue,0,6.6,30,6.8); rect(red,0,13.4,30,6.6);
                        if (code == "sk")
                        {
                            dc.DrawGeometry(red,new Pen(Brushes.White,1),Geometry.Parse("M5,5 H14 V10 Q14,14 9.5,16 Q5,14 5,10 Z"));
                            rect(Brushes.White,9,6,1,7); rect(Brushes.White,7.5,7.5,4,1); rect(Brushes.White,6.5,10,6,1);
                            dc.DrawGeometry(blue,null,Geometry.Parse("M6,13 Q9.5,10.5 13,13 L9.5,15.5 Z"));
                        }
                        break;
                }
            }
            drawing.ClipGeometry = new RectangleGeometry(new Rect(0,0,30,20),2,2);
            drawing.Freeze();
            return new DrawingImage(drawing);
        }
    }
}
