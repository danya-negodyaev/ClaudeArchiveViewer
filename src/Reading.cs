using System;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace ClaudeArchiveViewer
{
    internal static class Reading
    {
        public static Brush Color(string hex) { return (Brush)new BrushConverter().ConvertFromString(hex); }
        static readonly Regex Inline = new Regex(@"(\*\*[^*\n]+\*\*|`[^`\n]+`|\[[^\]\n]+\]\([^\s)]+\))");
        static void Format(Paragraph p,string line)
        {
            foreach(string part in Inline.Split(line))
            {
                if(part.StartsWith("**") && part.EndsWith("**") && part.Length>4) p.Inlines.Add(new Bold(new Run(part.Substring(2,part.Length-4))));
                else if(part.StartsWith("`") && part.EndsWith("`") && part.Length>=2)
                    p.Inlines.Add(new Run(part.Trim('`')) { FontFamily=new FontFamily("Consolas"),Background=Color("#EEECE3") });
                else p.Inlines.Add(new Run(part));
            }
        }
        static Paragraph P() { return new Paragraph {Margin=new Thickness(0,0,0,7)}; }
        static void Code(FlowDocument d,string body)
        {
            var p=P(); p.FontFamily=new FontFamily("Consolas"); p.FontSize=13; p.Background=Color("#ECEBE4"); p.Padding=new Thickness(10);
            p.Inlines.Add(new Run(body.TrimEnd('\n'))); d.Blocks.Add(p);
        }
        static bool TableRule(string s) { return s.Contains("|") && Regex.IsMatch(s,@"^\s*\|?\s*:?-{2,}:?\s*(\|\s*:?-{2,}:?\s*)+\|?\s*$"); }
        static string[] Cells(string s) { return s.Trim().Trim('|').Split('|'); }
        static void Row(TableRowGroup group,string[] cells,bool header)
        {
            var r=new TableRow(); group.Rows.Add(r);
            foreach(string cell in cells)
            {
                var p=P(); Format(p,cell.Trim());
                var c=new TableCell(p) {Padding=new Thickness(5), BorderThickness=new Thickness(0,0,0,1),BorderBrush=Color("#D5D1C4")};
                if(header) { c.FontWeight=FontWeights.SemiBold; c.Background=Color("#EEECE4"); }
                r.Cells.Add(c);
            }
        }
        public static FrameworkElement Markdown(string value)
        {
            var doc=new FlowDocument { PagePadding=new Thickness(0),FontFamily=new FontFamily("Segoe UI"),FontSize=15,Foreground=Color("#302F29") };
            string[] lines=(value??"").Replace("\r\n","\n").Split('\n');
            var code=new StringBuilder(); bool fenced=false;
            Paragraph paragraph=null;
            for(int i=0;i<lines.Length;i++)
            {
                string line=lines[i], trimmed=line.TrimStart();
                if(trimmed.StartsWith("```"))
                {
                    if(fenced) { Code(doc,code.ToString()); code.Clear(); }
                    fenced=!fenced; paragraph=null; continue;
                }
                if(fenced) { code.AppendLine(line); continue; }
                if(trimmed.Length==0) { paragraph=null; continue; }
                if(i+1<lines.Length && line.Contains("|") && TableRule(lines[i+1]))
                {
                    var table=new Table { CellSpacing=0,Margin=new Thickness(0,4,0,9) };
                    var group=new TableRowGroup(); table.RowGroups.Add(group); Row(group,Cells(line),true); i++;
                    while(i+1<lines.Length && lines[i+1].Contains("|")) Row(group,Cells(lines[++i]),false);
                    doc.Blocks.Add(table); paragraph=null; continue;
                }
                var head=Regex.Match(line,@"^(#{1,6})\s+(.+)$");
                if(head.Success || Regex.IsMatch(trimmed,@"^([-*+]\s|\d+[.)]\s|>\s)"))
                {
                    var p=P();
                    if(head.Success)
                    {
                        p.FontSize=Math.Max(16,25-head.Groups[1].Length*2); p.FontWeight=FontWeights.SemiBold; Format(p,head.Groups[2].Value);
                    }
                    else { p.Margin=new Thickness(10,0,0,4); Format(p,Regex.Replace(trimmed,@"^[-*+]\s+","•  ")); }
                    doc.Blocks.Add(p); paragraph=null; continue;
                }
                if(paragraph==null) { paragraph=P(); doc.Blocks.Add(paragraph); }
                else paragraph.Inlines.Add(new LineBreak());
                Format(paragraph,line);
            }
            if(fenced) Code(doc,code.ToString());
            return new RichTextBox(doc) { IsReadOnly=true,IsDocumentEnabled=false,BorderThickness=new Thickness(0),Padding=new Thickness(0),Background=Brushes.Transparent,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled };
        }
        public static TextBox Source(string text)
        {
            return new TextBox {Text=text, IsReadOnly=true,TextWrapping=TextWrapping.Wrap,FontFamily=new FontFamily("Consolas"),
                FontSize=13,MaxHeight=420,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Padding=new Thickness(9),BorderThickness=new Thickness(0),Background=Color("#EEECE5")};
        }
        // Recreate only basic text markup. Exported HTML never enters a browser control.
        public static FrameworkElement HtmlPreview(string html)
        {
            string s=Regex.Replace(html,@"<(script|style|head|svg)\b[^>]*>.*?</\1\s*>","",RegexOptions.IgnoreCase|RegexOptions.Singleline);
            s=Regex.Replace(s,@"<(br\b[^>]*|/(p|div|li|h[1-6]|tr|section))\s*/?>","\n",RegexOptions.IgnoreCase);
            s=WebUtility.HtmlDecode(Regex.Replace(s,@"<[^>]+>",""));
            s=Regex.Replace(s,@"(\r?\n\s*){3,}","\n\n").Trim();
            return Markdown(s.Length==0 ? "В статической разметке нет текста. Исходный код доступен ниже." : s);
        }
    }
}
