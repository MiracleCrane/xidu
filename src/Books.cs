using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace LensReader {
    internal sealed class Chapter {
        internal readonly int Offset;
        internal readonly string Title;
        internal Chapter(int offset,string title) {Offset=offset;Title=title;}
        public override string ToString() {return Title;}
    }
    internal sealed class Book {
        internal readonly string Title, PathName, Text;
        internal readonly List<Chapter> Chapters=new List<Chapter>();
        internal readonly bool HasHeadings, HasIntro;
        static readonly Regex Heading=new Regex(@"^(?:第\s*[零〇一二两三四五六七八九十百千万廿卅壹贰叁肆伍陆柒捌玖拾佰仟\d]+\s*[章节卷回部篇集]|(?:Chapter|Book|Part)\s+(?:\d+|[IVXLCDM]+)\b|序章|楔子|终章|尾声|番外|后记|前言|序言)",RegexOptions.IgnoreCase|RegexOptions.Compiled);
        internal Book(string title, string path, string raw, List<Chapter> structure=null) {
            Title = title; PathName = path;
            Text=Normalize(raw);
            if (Text.Length == 0) throw new InvalidDataException("文件中没有可读正文");
            var indexed=new SortedDictionary<int,string>();
            bool markdown=string.Equals(Path.GetExtension(path),".md",StringComparison.OrdinalIgnoreCase);
            for(int pos=0;pos<Text.Length;) {
                int end=Text.IndexOf('\n',pos); if(end<0) end=Text.Length;
                if(end-pos<=100) {
                    string line=Text.Substring(pos,end-pos);
                    if(Heading.IsMatch(line)) indexed[pos]=line;
                    else if(markdown && Regex.IsMatch(line,@"^#{1,6} +\S")) indexed[pos]=line.TrimStart('#',' ').TrimEnd('#',' ');
                }
                pos=end+1;
            }
            if(structure!=null) foreach(var ch in structure) if(ch.Offset<Text.Length) indexed[ch.Offset]=ch.Title;
            HasHeadings=indexed.Count>0;
            HasIntro=HasHeadings && !indexed.ContainsKey(0);
            if(!indexed.ContainsKey(0)) indexed.Add(0,indexed.Count==0?"全文":"开篇");
            foreach(var kv in indexed) Chapters.Add(new Chapter(kv.Key,kv.Value));
        }
        internal int ChapterAt(int offset) {
            int first=0,last=Chapters.Count-1;
            while(first<last) {
                int middle=first+(last-first+1)/2;
                if(Chapters[middle].Offset<=offset) first=middle;else last=middle-1;
            }
            return first;
        }
        internal int ChapterEnd(int index) {return index+1<Chapters.Count?Chapters[index+1].Offset:Text.Length;}
        internal string HeadingPrefix(int index) {
            if(!HasHeadings || (index==0 && HasIntro))return "";
            var chapter=Chapters[index];
            int firstLineEnd=Text.IndexOf('\n',chapter.Offset,Math.Min(ChapterEnd(index)-chapter.Offset,512));
            if(firstLineEnd<0) firstLineEnd=Math.Min(ChapterEnd(index),chapter.Offset+512);
            string firstLine=Text.Substring(chapter.Offset,firstLineEnd-chapter.Offset).Trim('#',' ');
            if(firstLine==chapter.Title || Heading.IsMatch(firstLine))return "◆ ";
            // A navigation entry can point directly to prose without an inline title.
            string name=chapter.Title;
            if(name.Length>28){int cut=char.IsLowSurrogate(name[27])?26:27;name=name.Substring(0,cut)+"…";}
            return "◆ "+name+"\n";
        }
        internal static string Normalize(string raw) {
            string cleaned=Regex.Replace(raw.Replace("\r\n","\n").Replace('\r','\n'),@"[\p{Zs}\t]+"," ");
            return Regex.Replace(cleaned,@" *\n(?: *\n)* *","\n").Trim();
        }
        internal static Book Demo() {
            const string story="渡口的钟慢了七分钟。\n老周知道，却一直没有调。每到傍晚，他总要等对岸那盏灯亮了，才肯解开缆绳。\n那天，天色已经暗透，灯还是没亮。\n一个背书包的小姑娘蹲在岸边，伸手去捞水上的一张船票。老周用桨尖一挑，把票递给她。\n“这是我爷爷的字。”她说。\n老周低下头。票的背面画着一条小鱼，鱼尾巴朝左。镇上只有一个人这样画鱼。\n他把小姑娘拉上船，把桨放进水里。\n七分钟后，对岸亮起了一盏灯。";
            return new Book("末班渡船","",story,new List<Chapter>{new Chapter(0,"渡口"),new Chapter(story.IndexOf("一个背书包",StringComparison.Ordinal),"船票")});
        }
    }
    internal static class Books {
        const int Limit = 32 * 1024 * 1024;
        static readonly HashSet<string> Blocks = new HashSet<string>(new[]{"p","div","section","article","li","br","h1","h2","h3","h4","h5","h6","title","subtitle","tr","stanza","v","empty-line"}, StringComparer.OrdinalIgnoreCase);
        internal static Book Read(string file,string fallbackTitle=null) {
            string ext = Path.GetExtension(file).ToLowerInvariant();
            var title = fallbackTitle??Path.GetFileNameWithoutExtension(file);
            string body;
            var chapters=new List<Chapter>();
            var labels=new List<string>();
            string marker="XIDU"+Guid.NewGuid().ToString("N");
            Func<string,string> mark=name=>{
                labels.Add(Regex.Replace(name,@"\s+"," ").Trim());
                return marker+(labels.Count-1)+";";
            };
            if (ext == ".txt" || ext == ".md" || ext == ".text") {
                if (new FileInfo(file).Length > Limit) throw new InvalidDataException("文本文件超过 32 MB");
                var bytes = File.ReadAllBytes(file);
                using (var r = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false,true), true)) {
                    try { body = r.ReadToEnd(); } catch (DecoderFallbackException) { body = Encoding.GetEncoding(54936).GetString(bytes); }
                }
            } else if (ext == ".fb2") {
                using(var s = File.OpenRead(file)) {
                    var doc = Xml(s);
                    title = Value(doc,"book-title",title);
                    foreach(var node in doc.Descendants().Where(x=>x.Name.LocalName=="title" && x.Parent.Name.LocalName=="section").ToList())
                        node.AddBeforeSelf(new XText(mark(string.Join(" ",node.Descendants().Where(p=>p.Name.LocalName=="p").Select(p=>p.Value)).Trim())));
                    body = string.Join("\n", doc.Descendants().Where(x=>x.Name.LocalName=="body").Select(Plain));
                }
            } else if (ext == ".docx" || ext == ".epub") {
                using(var zip = ZipFile.OpenRead(file)) {
                    long total = 0;
                    if(ext == ".docx") {
                        var doc = Entry(zip, "word/document.xml", ref total);
                        XNamespace w = doc.Root.Name.Namespace;
                        body = string.Join("\n", doc.Descendants(w+"p").Select(p => {
                            string line=string.Concat(p.Descendants().Select(n=>n.Name==w+"t"?n.Value:n.Name==w+"tab"?" ":n.Name==w+"br"||n.Name==w+"cr"?"\n":""));
                            var props=p.Element(w+"pPr");
                            var style=props==null?null:(string)props.Elements(w+"pStyle").Attributes(w+"val").FirstOrDefault();
                            bool heading=props!=null && (props.Element(w+"outlineLvl")!=null || Regex.IsMatch(style??"",@"^(?:Heading|标题)\s*[1-9]$",RegexOptions.IgnoreCase));
                            return heading && line.Trim().Length>0?mark(line)+line:line;
                        }));
                    } else {
                        var container = Entry(zip, "META-INF/container.xml", ref total);
                        string opf = (string)container.Descendants().First(x=>x.Name.LocalName=="rootfile").Attribute("full-path");
                        var book = Entry(zip, opf, ref total);
                        title = Value(book,"title",title);
                        var items = book.Descendants().Where(x=>x.Name.LocalName=="item").ToDictionary(x=>(string)x.Attribute("id"));
                        var toc=ReadToc(zip,opf,items.Values,ref total);
                        var content = new StringBuilder();
                        foreach (var itemRef in book.Descendants().Where(x=>x.Name.LocalName=="itemref")) {
                            XElement item;
                            if(!items.TryGetValue((string)itemRef.Attribute("idref"), out item)) continue;
                            if(!new[]{"application/xhtml+xml","text/html"}.Contains((string)item.Attribute("media-type"))) continue;
                            var address = Resolve(opf,(string)item.Attribute("href"));
                            var page = Entry(zip, Uri.UnescapeDataString(address.AbsolutePath.TrimStart('/')), ref total);
                            var node = page.Descendants().FirstOrDefault(x=>x.Name.LocalName=="body");
                            if(node != null) {
                                string pageTitle;
                                if(toc.TryGetValue(address.AbsolutePath,out pageTitle)) content.Append(mark(pageTitle));
                                int before=labels.Count;
                                foreach(var el in node.DescendantsAndSelf().ToList()) {
                                    string id=(string)el.Attribute("id")??(string)el.Attribute("name");
                                    string label=null;
                                    if(id!=null) toc.TryGetValue(address.AbsolutePath+"#"+id,out label);
                                    if(label==null && Regex.IsMatch(el.Name.LocalName,"^h[1-6]$")) label=el.Value;
                                    if(!string.IsNullOrWhiteSpace(label)) el.AddFirst(new XText(mark(label)));
                                }
                                if(pageTitle==null && labels.Count==before && toc.Count==0) {
                                    string name=Value(page,"title","");
                                    if(name.Length>0) content.Append(mark(name));
                                }
                                content.AppendLine(Plain(node));
                            }
                        }
                        body = content.ToString();
                    }
                }
            } else throw new InvalidDataException("不支持这种文件格式");
            if(labels.Count>0) {
                var clean=new StringBuilder();
                int last=0;string pending=null;
                foreach(Match m in Regex.Matches(body,marker+@"(\d+);")) {
                    AppendSection(clean,body.Substring(last,m.Index-last),pending,chapters);
                    pending=labels[int.Parse(m.Groups[1].Value)];last=m.Index+m.Length;
                }
                AppendSection(clean,body.Substring(last),pending,chapters);
                body=clean.ToString();
            }
            return new Book(title, file, body,chapters);
        }
        static void AppendSection(StringBuilder output,string raw,string label,List<Chapter> chapters) {
            string text=Book.Normalize(raw);if(text.Length==0) return;
            if(output.Length>0) output.Append('\n');
            if(!string.IsNullOrWhiteSpace(label)) chapters.Add(new Chapter(output.Length,label));
            output.Append(text);
        }
        static Uri Resolve(string page,string href) {return new Uri(new Uri("https://reader.invalid/"+page),href);}
        static Dictionary<string,string> ReadToc(ZipArchive zip,string opf,IEnumerable<XElement> items,ref long total) {
            var result=new Dictionary<string,string>();
            foreach(var item in items) {
                bool nav=((string)item.Attribute("properties")??"").Split(' ').Contains("nav");
                if(!nav && (string)item.Attribute("media-type")!="application/x-dtbncx+xml") continue;
                string path=Uri.UnescapeDataString(Resolve(opf,(string)item.Attribute("href")).AbsolutePath.TrimStart('/'));
                if(zip.GetEntry(path)==null) continue;
                XDocument doc;
                try {doc=Entry(zip,path,ref total);} catch(XmlException) {continue;}
                foreach(var link in doc.Descendants().Where(x=>x.Name.LocalName==(nav?"a":"content"))) {
                    if(nav && !link.Ancestors().Any(x=>x.Name.LocalName=="nav" && x.Attributes().Any(a=>a.Name.LocalName=="type" && a.Value.Split(' ').Contains("toc")))) continue;
                    string href=(string)link.Attribute(nav?"href":"src");
                    string label=nav?link.Value:link.Parent.Elements().Where(x=>x.Name.LocalName=="navLabel").Select(x=>x.Value).FirstOrDefault();
                    if(string.IsNullOrWhiteSpace(href)||string.IsNullOrWhiteSpace(label)) continue;
                    var addr=Resolve(path,href);
                    result[addr.AbsolutePath+Uri.UnescapeDataString(addr.Fragment)]=label.Trim();
                }
            }
            return result;
        }
        static string Value(XDocument doc, string local, string fallback) {
            var x = doc.Descendants().FirstOrDefault(n=>n.Name.LocalName==local);
            return x==null || string.IsNullOrWhiteSpace(x.Value) ? fallback : x.Value.Trim();
        }
        static XDocument Entry(ZipArchive zip, string path, ref long total) {
            var e = zip.GetEntry(path);
            if(e == null) throw new InvalidDataException("书籍缺少正文或目录");
            total += e.Length;
            if(total > Limit) throw new InvalidDataException("解压后的书籍正文超过 32 MB");
            using(var s = e.Open()) return Xml(s);
        }
        static XDocument Xml(Stream s) {
            var settings = new XmlReaderSettings { DtdProcessing=DtdProcessing.Ignore, XmlResolver=null, MaxCharactersInDocument=Limit };
            using(var r = XmlReader.Create(s,settings)) return XDocument.Load(r,LoadOptions.PreserveWhitespace);
        }
        static string Plain(XElement root) {
            var result = new StringBuilder();
            using(var reader = root.CreateReader()) {
                while(reader.Read()) {
                    if(reader.NodeType == XmlNodeType.Element && (reader.LocalName=="style" || reader.LocalName=="script")) {
                        if(!reader.IsEmptyElement) { int depth = reader.Depth; while(reader.Read() && reader.Depth>depth) {} }
                    } else if(reader.NodeType==XmlNodeType.Text || reader.NodeType==XmlNodeType.CDATA || reader.NodeType==XmlNodeType.SignificantWhitespace)
                        result.Append(Regex.Replace(reader.Value, @"\s+", " "));
                    else if((reader.NodeType==XmlNodeType.Element || reader.NodeType==XmlNodeType.EndElement) && Blocks.Contains(reader.LocalName)) result.Append('\n');
                    else if(reader.NodeType==XmlNodeType.Whitespace) result.Append(' ');
                }
            }
            return result.ToString();
        }
    }
}
