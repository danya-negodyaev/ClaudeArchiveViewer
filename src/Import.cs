using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace ClaudeArchiveViewer
{
    using Map = Dictionary<string,object>;

    internal static class Json
    {
        static JavaScriptSerializer Parser() { return new JavaScriptSerializer { MaxJsonLength=int.MaxValue, RecursionLimit=512 }; }
        public static object Read(string s) { return Parser().DeserializeObject(s); }
        public static string Write(object o) { return Parser().Serialize(o); }
        public static object Get(this Map m,string k) { object v; return m != null && m.TryGetValue(k,out v) ? v : null; }
        public static string S(this Map m,string k) { return m.Get(k) as string ?? ""; }
        public static IEnumerable<Map> Items(object o) { return (o as object[] ?? new object[0]).OfType<Map>(); }
        public static IEnumerable<Map> Items(this Map m,string k) { return Items(m.Get(k)); }
    }

    internal sealed class Importer
    {
        readonly Database db;
        readonly Action<string> progress;
        int chats, projects, artifacts;
        static readonly Regex Ids = new Regex(@"\b[\da-f]{8}(?:-[\da-f]{4}){3}-[\da-f]{12}\b",RegexOptions.IgnoreCase | RegexOptions.Compiled);
        sealed class Entry
        {
            public string Path; public Func<Stream> Open; public bool Selected;
            public string Name { get { return Path.Substring(Path.LastIndexOf('/')+1); } }
            public string Text() { using(var s=Open()) using(var r=new StreamReader(s,Encoding.UTF8,true)) return r.ReadToEnd(); }
        }
        public Importer(Database db,Action<string> progress) { this.db=db; this.progress=progress; }
        public string Run(IEnumerable<string> paths)
        {
            db.Execute("BEGIN IMMEDIATE");
            try
            {
                var loose = new Dictionary<string,Entry>(StringComparer.OrdinalIgnoreCase);
                var archives = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach(string path in paths)
                {
                    if(Directory.Exists(path)) CollectFolder(path,loose,archives);
                    else if(File.Exists(path)) CollectFile(path,loose,archives,true);
                    else throw new FileNotFoundException("Файл не найден",path);
                }
                foreach(string path in archives)
                {
                    progress(Path.GetFileName(path));
                    using(var zip=ZipFile.OpenRead(path))
                        ReadGroup(zip.Entries.Where(z=>z.Name.Length>0).Select(z=>new Entry {Path=z.FullName.Replace('\\','/'),Open=z.Open}).ToList());
                }
                ReadGroup(loose.Values.ToList());
                if(chats+projects+artifacts==0) throw new InvalidDataException("В выбранных файлах не найдены чаты, проекты или артефакты Claude.");
                db.Execute("COMMIT");
                return String.Format("Обработано чатов: {0}   ·   проектов: {1}   ·   артефактов: {2}",chats,projects,artifacts);
            }
            catch { db.Execute("ROLLBACK"); throw; }
        }
        static void CollectFolder(string path,Dictionary<string,Entry> loose,HashSet<string> zips)
        {
            foreach(string f in Directory.EnumerateFiles(path)) CollectFile(f,loose,zips,false);
            foreach(string d in Directory.EnumerateDirectories(path))
                if(!Path.GetFileName(d).StartsWith(".") && (File.GetAttributes(d)&FileAttributes.ReparsePoint)==0)
                    CollectFolder(d,loose,zips);
        }
        static void CollectFile(string path,Dictionary<string,Entry> loose,HashSet<string> zips,bool selected)
        {
            path=Path.GetFullPath(path);
            if(path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase))
            {
                if(selected || Regex.IsMatch(Path.GetFileName(path),@"^(conversations|projects|frames)(-\d+)?\.zip$",RegexOptions.IgnoreCase)) zips.Add(path);
                return;
            }
            string key=path.Replace('\\','/');
            if(!loose.ContainsKey(key)) loose[key]=new Entry {Path=key,Open=()=>File.OpenRead(path)};
            if(selected) loose[key].Selected=true;
            if(selected && Path.GetFileName(path).Equals("artifact.json",StringComparison.OrdinalIgnoreCase))
                CollectFolder(Path.GetDirectoryName(path),loose,zips);
        }
        static bool Named(Entry e,string n) { return String.Equals(e.Name,n,StringComparison.OrdinalIgnoreCase); }
        void ReadGroup(List<Entry> files)
        {
            var artifactRoots = new List<string>();
            foreach(var e in files.Where(f=>Named(f,"artifact.json")))
            {
                string prefix=e.Path.Substring(0,e.Path.Length-e.Name.Length);
                artifactRoots.Add(prefix);
                var a=Json.Read(e.Text()) as Map;
                if(a!=null && a.S("id")!="" && a.ContainsKey("versions")) Artifact(a,files,prefix);
            }
            foreach(var e in files)
            {
                if(!e.Name.EndsWith(".json",StringComparison.OrdinalIgnoreCase) || artifactRoots.Any(p=>e.Path.StartsWith(p,StringComparison.OrdinalIgnoreCase))) continue;
                if(e.Selected || Regex.IsMatch(e.Name,@"^(conversations|projects)(-\d+)?\.json$",RegexOptions.IgnoreCase))
                {
                    progress(e.Name);
                    using(var s=e.Open()) using(var r=new StreamReader(s,Encoding.UTF8,true))
                        foreach(string item in Objects(r)) Record(Json.Read(item) as Map,item);
                }
                else
                {
                    Guid id;
                    if(Guid.TryParse(Path.GetFileNameWithoutExtension(e.Name),out id) || e.Path.IndexOf("/projects/",StringComparison.OrdinalIgnoreCase)>=0)
                    {
                        string raw=e.Text();
                        Record(Json.Read(raw) as Map,raw);
                    }
                }
            }
        }
        // Read one top-level object at a time so long histories do not need a second in-memory copy.
        static int Next(TextReader reader) { int c; do { c=reader.Read(); } while(c>=0 && Char.IsWhiteSpace((char)c)); return c; }
        static IEnumerable<string> Objects(TextReader reader)
        {
            int c=Next(reader);
            bool array=c=='[';
            if(array) { c=Next(reader); if(c==']') { if(Next(reader)!=-1) throw new InvalidDataException("Лишние данные после JSON."); yield break; } }
            while(true)
            {
                if(c!='{') throw new InvalidDataException("Ожидалась запись JSON.");
                var raw=new StringBuilder("{");
                int depth=1; bool quoted=false,escape=false;
                while(depth>0)
                {
                    c=reader.Read(); if(c<0) throw new InvalidDataException("Файл JSON обрывается внутри записи.");
                    char ch=(char)c; raw.Append(ch);
                    if(quoted)
                    {
                        if(escape) escape=false;
                        else if(ch=='\\') escape=true;
                        else if(ch=='"') quoted=false;
                    }
                    else if(ch=='"') quoted=true;
                    else if(ch=='{') depth++;
                    else if(ch=='}') depth--;
                }
                yield return raw.ToString();
                c=Next(reader);
                if(!array || c==']') break;
                if(c!=',') throw new InvalidDataException("Некорректный массив JSON.");
                c=Next(reader);
            }
            if((!array && c!=-1) || (array && Next(reader)!=-1)) throw new InvalidDataException("Лишние данные после JSON.");
        }
        bool IsOlder(string table,string id,string stamp)
        {
            DateTimeOffset previous,current;
            return DateTimeOffset.TryParse(db.Value("SELECT updated FROM "+table+" WHERE id=?",id),out previous)
                && DateTimeOffset.TryParse(stamp,out current) && previous>current;
        }
        void Record(Map x,string raw)
        {
            if(x==null || x.S("uuid")=="") return;
            string id=x.S("uuid"),stamp=x.S("updated_at");
            if(x.ContainsKey("chat_messages"))
            {
                chats++;
                if(IsOlder("chats",id,stamp)) return;
                string refs=String.Join(" ",Ids.Matches(raw).Cast<Match>().Select(m=>m.Value.ToLowerInvariant()).Distinct());
                db.Execute("INSERT OR REPLACE INTO chats VALUES(?,?,?,?,?)",id,x.S("name"),stamp,refs,x.S("project_uuid"));
                db.Execute("DELETE FROM messages WHERE chat=?",id);
                int seq=0;
                foreach(var m in x.Items("chat_messages"))
                {
                    string body=String.Join("\n\n",m.Items("content").Where(b=>b.S("type")=="text").Select(b=>b.S("text")));
                    if(String.IsNullOrWhiteSpace(body)) body=m.S("text");
                    db.Execute("INSERT INTO messages VALUES(?,?,?,?,?,?,?,?)",id,(seq++).ToString(),m.S("uuid"),m.S("sender"),m.S("created_at"),body,body.ToLowerInvariant(),Json.Write(m));
                }
                if(chats%10==0) progress("Прочитано чатов: "+chats);
            }
            else if(x.ContainsKey("docs") || x.ContainsKey("prompt_template"))
            {
                projects++;
                if(IsOlder("projects",id,stamp)) return;
                db.Execute("INSERT OR REPLACE INTO projects VALUES(?,?,?,?,?)",id,x.S("name"),stamp,x.S("description"),x.S("prompt_template"));
                db.Execute("DELETE FROM docs WHERE project=?",id);
                foreach(var doc in x.Items("docs"))
                    db.Execute("INSERT OR REPLACE INTO docs VALUES(?,?,?,?)",id,doc.S("uuid"),doc.S("filename"),doc.S("content"));
            }
        }
        void Artifact(Map a,List<Entry> files,string prefix)
        {
            artifacts++;
            string id=a.S("id"),active=a.S("active_version");
            if(IsOlder("artifacts",id,a.S("updated_at"))) return;
            var versions=a.Items("versions");
            var version=versions.FirstOrDefault(v=>v.S("id")==active) ?? versions.FirstOrDefault();
            db.Execute("INSERT OR REPLACE INTO artifacts VALUES(?,?,?,?,?,?)",id,version.S("title"),a.S("updated_at"),a.S("kind"),active,Json.Write(a.Get("versions")));
            foreach(var e in files.Where(f=>f.Path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase)))
            {
                string relative=e.Path.Substring(prefix.Length);
                if(relative=="page.md" || relative=="comments.json" || (relative.StartsWith("versions/") && Regex.IsMatch(relative,@"\.(md|html?|js|css|json|txt|svg|tsx?|jsx|py)$",RegexOptions.IgnoreCase)))
                    db.Execute("INSERT OR REPLACE INTO assets VALUES(?,?,?)",id,relative,e.Text());
            }
        }
    }
}
