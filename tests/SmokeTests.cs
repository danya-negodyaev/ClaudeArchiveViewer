using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace ClaudeArchiveViewer
{
    internal static class SmokeTests
    {
        static void Expect(bool condition,string label) { if(!condition) throw new Exception(label); }
        static void Import(Database db,params string[] input) { new Importer(db,s=>{}).Run(input); }
        [STAThread] public static int Main(string[] exports)
        {
            string tmp=Path.Combine(Path.GetTempPath(),"ClaudeArchiveViewer-test-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmp);
            try
            {
                string folder=Path.Combine(tmp,"sample");Directory.CreateDirectory(folder);
                string chats=Path.Combine(folder,"conversations.json");
                File.WriteAllText(chats,"[{\"uuid\":\"chat\",\"name\":\"Пример\",\"chat_messages\":[{\"uuid\":\"message\",\"sender\":\"human\",\"text\":\"Иголка {текст} \\\"цитата\\\"\",\"content\":[]}]}]");
                File.WriteAllText(Path.Combine(folder,"projects.json"),"[{\"uuid\":\"project\",\"name\":\"Проект\",\"prompt_template\":\"Правила\",\"docs\":[{\"uuid\":\"doc\",\"filename\":\"notes.md\",\"content\":\"Текст\"}]}]");
                string frame=Path.Combine(folder,"artifacts","page");Directory.CreateDirectory(frame);
                File.WriteAllText(Path.Combine(frame,"artifact.json"),"{\"id\":\"page\",\"kind\":\"page\",\"active_version\":\"v1\",\"versions\":[{\"id\":\"v1\",\"title\":\"Страница\"}]}");
                File.WriteAllText(Path.Combine(frame,"page.md"),"# Заголовок\n\n| A | B |\n| --- | --- |\n| 1 | 2 |");
                string zip=Path.Combine(tmp,"sample.zip");ZipFile.CreateFromDirectory(folder,zip);
                string dbPath=Path.Combine(tmp,"sample.sqlite");
                using(var db=new Database(dbPath))
                {
                    Import(db,folder); db.Execute("INSERT INTO assignments VALUES('chat','project')");
                    Import(db,zip); Import(db,chats);
                    Expect(db.Value("SELECT count(*) FROM chats")=="1","duplicate chat");
                    Expect(db.Value("SELECT count(*) FROM messages WHERE instr(search,'иголка')>0")=="1","Cyrillic message search");
                    Expect(db.Value("SELECT project FROM assignments")=="project","lost assignment");
                    Expect(db.Value("SELECT body FROM docs")=="Текст","project document missing");
                    Expect(db.Value("SELECT body FROM assets").StartsWith("#"),"missing Markdown");
                    string broken=Path.Combine(tmp,"conversations.json");
                    File.WriteAllText(broken,"[{\"uuid\":\"unexpected\",\"chat_messages\":[]},");
                    try {Import(db,broken);throw new Exception("incomplete JSON accepted");} catch(InvalidDataException) {}
                    Expect(db.Value("SELECT count(*) FROM chats")=="1","partial import committed");
                }
                using(var db=new Database(dbPath))
                using(var xaml=Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
                {
                    var window=(Window)XamlReader.Load(xaml);new Viewer(window,db,dbPath);
                    var library=(ListBox)window.FindName("Library");
                    foreach(string tab in new[]{"Chats","Projects","Artifacts"})
                    {
                        ((Button)window.FindName(tab)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        Expect(library.Items.Count==1,tab+" list");
                        var reader=(StackPanel)window.FindName("Reader");
                        Expect(!reader.Children.OfType<TextBlock>().Any(x=>x.Text.StartsWith("Не удалось")),tab+" display");
                        window.Measure(new Size(1100,750));window.Arrange(new Rect(0,0,1100,750));window.UpdateLayout();
                    }
                    window.Close();
                }
                Console.WriteLine("PASS: file, folder, ZIP, merge, rollback, persistence, search and three WPF views.");
                if(exports.Length>0) RealExports(tmp,exports);
                return 0;
            }
            catch(Exception ex) {Console.Error.WriteLine(ex);return 1;}
            finally {Directory.Delete(tmp,true);}
        }
        static void RealExports(string tmp,string[] exports)
        {
            string[] tables={"chats","messages","projects","docs","artifacts","assets"};
            Func<Database,string[]> counts=db=>tables.Select(t=>db.Value("SELECT count(*) FROM "+t)).ToArray();
            string[] expected;
            using(var db=new Database(Path.Combine(tmp,"folder.sqlite")))
            {
                Import(db,exports); expected=counts(db);
                Console.WriteLine("Folder: "+String.Join(", ",tables.Zip(expected,(t,n)=>t+"="+n)));
            }
            var archives=new List<string>();
            foreach(string path in exports)
            {
                if(File.Exists(path)) {archives.Add(path);continue;}
                string zip=Path.Combine(tmp,Guid.NewGuid().ToString("N")+".zip");
                ZipFile.CreateFromDirectory(path,zip); archives.Add(zip);
            }
            using(var db=new Database(Path.Combine(tmp,"zip.sqlite")))
            {
                Import(db,archives.ToArray());
                Expect(expected.SequenceEqual(counts(db)),"folder and ZIP counts differ");
                Console.WriteLine("PASS: ZIP imports match extracted exports.");
            }
        }
    }
}
