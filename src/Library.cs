using System;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace LensReader {
    internal sealed class LibraryEntry {
        internal string Key, Source, Name, Chapter;
        internal int Offset, Length;
        public string Title {get {return Name;}}
        public string Detail {get {
            string format=Path.GetExtension(Source).TrimStart('.').ToUpperInvariant();
            return format+"   ·   "+(Length>0?Math.Min(100,100L*Offset/Length):0)+"%"+(string.IsNullOrEmpty(Chapter)?"":"   ·   "+Chapter);
        }}
        internal XElement ToXml() {return new XElement("book",new XAttribute("key",Key),new XAttribute("source",Source),
            new XAttribute("title",Name),new XAttribute("offset",Offset),new XAttribute("length",Length),new XAttribute("chapter",Chapter??""));}
        internal static LibraryEntry FromXml(XElement x) {
            var key=(string)x.Attribute("key");
            if(!Regex.IsMatch(key??"",@"\A[0-9a-f]{64}\.(?:txt|text|md|docx|fb2|epub)\z"))return null;
            return new LibraryEntry {Key=key,Source=(string)x.Attribute("source")??key,Name=(string)x.Attribute("title")??key,
                Offset=(int?)x.Attribute("offset")??0,Length=(int?)x.Attribute("length")??0,Chapter=(string)x.Attribute("chapter")??""};
        }
    }

    internal static class Library {
        internal static void RecoverPackagedState(string destination,string packagedFolder) {
            string oldState=Path.Combine(packagedFolder,"reading.xml");
            if(File.Exists(destination) || !File.Exists(oldState))return;
            string folder=Path.GetDirectoryName(destination);
            Directory.CreateDirectory(folder);
            var snapshot=XElement.Load(oldState);
            // A previous packaged run may already have a shelf. Copy its referenced
            // books before publishing the index so a failed migration can be retried.
            foreach(var node in snapshot.Elements("library").Elements("book")) {
                var entry=LibraryEntry.FromXml(node);
                if(entry==null)continue;
                string target=Path.Combine(folder,"Books",entry.Key);
                if(File.Exists(target))continue;
                string oldCopy=Path.Combine(packagedFolder,"Books",entry.Key);
                string original=File.Exists(oldCopy)?oldCopy:entry.Source;
                if(!File.Exists(original))continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                string partial=target+".migrating";
                File.Copy(original,partial,true);
                using(var stream=File.OpenRead(partial))
                using(var hash=SHA256.Create()) {
                    string digest=BitConverter.ToString(hash.ComputeHash(stream)).Replace("-","");
                    if(!digest.Equals(Path.GetFileNameWithoutExtension(entry.Key),StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("迁移书籍时内容校验失败。");
                }
                File.Move(partial,target);
            }
            string temp=destination+".migrating";
            snapshot.Save(temp);File.Move(temp,destination);
        }
        // Validate an exact snapshot before publishing the immutable library copy.
        internal static Book Import(string folder,string source,out string key) {
            Directory.CreateDirectory(folder);
            string ext=Path.GetExtension(source).ToLowerInvariant();
            string temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+ext);
            try {
                File.Copy(source,temp);
                var book=Books.Read(temp,Path.GetFileNameWithoutExtension(source));
                using(var file=File.OpenRead(temp))
                using(var hash=SHA256.Create())
                    key=BitConverter.ToString(hash.ComputeHash(file)).Replace("-","").ToLowerInvariant()+ext;
                string target=Path.Combine(folder,key);
                if(!File.Exists(target))File.Move(temp,target);
                return book;
            } finally {if(File.Exists(temp))File.Delete(temp);}
        }
    }
}
