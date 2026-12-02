using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Map = System.Collections.Generic.Dictionary<string,object>;

namespace ClaudeArchiveViewer
{
    public sealed class LibraryItem
    {
        public string Id {get;set;} public string Title {get;set;} public string Detail {get;set;}
        public string Target {get;set;}
        public override string ToString() {return Title;}
    }

    internal sealed class Viewer
    {
        readonly Window window;
        readonly Database db;
        readonly string dbPath;
        readonly StackPanel reader;
        readonly ListBox library;
        readonly TextBox search;
        readonly DispatcherTimer timer=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(240)};
        string section="chats"; bool importing,refreshing;
        static readonly string[] Tables={"chats","projects","artifacts"};
        static readonly string[] Tabs={"Chats","Projects","Artifacts"};
        static readonly string[] SearchLabels={"Поиск по чатам и сообщениям","Поиск по проектам и документам","Поиск по названиям артефактов"};
        T Find<T>(string name) where T:class {return window.FindName(name) as T;}
        public Viewer(Window window, Database db, string path)
        {
            this.window=window; this.db=db; dbPath=path;
            reader=Find<StackPanel>("Reader");library=Find<ListBox>("Library");search=Find<TextBox>("Search");
            for(int i=0;i<Tabs.Length;i++)
            {
                string table=Tables[i];
                Find<Button>(Tabs[i]).Click+=(s,e)=>Switch(table);
            }
            Find<Button>("ImportFiles").Click+=(s,e)=>PickFiles();
            Find<Button>("ImportFolder").Click+=(s,e)=>PickFolder();
            window.DragOver+=(s,e)=>{ e.Effects=!importing && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled=true; };
            window.Drop+=(s,e)=>{ if(e.Data.GetDataPresent(DataFormats.FileDrop)) Import((string[])e.Data.GetData(DataFormats.FileDrop)); };
            window.PreviewKeyDown+=(s,e)=>{if(e.Key==Key.F && Keyboard.Modifiers==ModifierKeys.Control) { search.Focus();search.SelectAll();e.Handled=true; }};
            window.Closing+=(s,e)=>{if(importing) {e.Cancel=true; Status("Завершите импорт перед закрытием окна.");}};
            search.TextChanged+=(s,e)=>{timer.Stop();if(!refreshing)timer.Start();};
            timer.Tick+=(s,e)=>{timer.Stop();Refresh(null);};
            library.SelectionChanged+=(s,e)=>{if(!refreshing && library.SelectedItem!=null) Show((LibraryItem)library.SelectedItem);};
            Switch("chats"); Status("Локальная библиотека   ·   "+path);
        }
        void Status(string text) { Find<TextBlock>("Status").Text=text; }
        void PickFiles()
        {
            var d=new OpenFileDialog {Multiselect=true,Title="Выберите архивы Claude или распакованные JSON",Filter="Экспорт Claude (*.zip;*.json)|*.zip;*.json|Все файлы|*.*"};
            if(d.ShowDialog(window)==true) Import(d.FileNames);
        }
        void PickFolder()
        {
            using(var d=new System.Windows.Forms.FolderBrowserDialog {Description="Выберите папку экспорта Claude",ShowNewFolderButton=false})
                if(d.ShowDialog()==System.Windows.Forms.DialogResult.OK) Import(new[]{d.SelectedPath});
        }
        async void Import(string[] paths)
        {
            if(importing || paths==null || paths.Length==0) return;
            importing=true; Find<ProgressBar>("Busy").Visibility=Visibility.Visible;
            Find<Button>("ImportFiles").IsEnabled=Find<Button>("ImportFolder").IsEnabled=false;
            Status("Чтение экспорта…");
            try
            {
                var progress=new Progress<string>(s=>Status(s));
                string result=await Task.Run(()=>{using(var connection=new Database(dbPath)) return new Importer(connection,((IProgress<string>)progress).Report).Run(paths);});
                if(db.Value("SELECT count(*) FROM "+section)=="0")
                    Switch(Tables.First(t=>db.Value("SELECT count(*) FROM "+t)!="0"));
                else Refresh(null);
                Status(result);
            }
            catch(Exception ex) {Status("Не удалось завершить импорт.");MessageBox.Show(window,ex.Message,"Импорт",MessageBoxButton.OK,MessageBoxImage.Warning);}
            finally {importing=false;Find<ProgressBar>("Busy").Visibility=Visibility.Collapsed;Find<Button>("ImportFiles").IsEnabled=Find<Button>("ImportFolder").IsEnabled=true;}
        }
        void Switch(string table,string id=null)
        {
            timer.Stop();refreshing=true;section=table;search.Clear();refreshing=false;
            for(int i=0;i<Tables.Length;i++)
            {
                bool active=Tables[i]==table;
                Find<Button>(Tabs[i]).Background=Reading.Color(active?"#DAD6C9":"#F8F7F2");
                if(active) Find<TextBlock>("ListTitle").Text=SearchLabels[i];
            }
            Refresh(id);
        }
        static string Date(string text)
        {
            DateTimeOffset value;
            return DateTimeOffset.TryParse(text,out value) ? value.ToLocalTime().ToString("dd.MM.yyyy HH:mm") : text;
        }
        void Refresh(string select)
        {
            string q=search.Text.Trim().ToLowerInvariant();
            var hits=new Dictionary<string,string>();
            if(q!="" && section=="chats")
                foreach(var row in db.Query("SELECT chat,min(seq) FROM messages WHERE instr(search,?)>0 GROUP BY chat",q)) hits[row[0]]=row[1];
            if(q!="" && section=="projects")
            {
                foreach(var row in db.Query("SELECT id,description,instructions FROM projects"))
                    if((row[1]+" "+row[2]).ToLowerInvariant().Contains(q)) hits[row[0]]="";
                foreach(var row in db.Query("SELECT project,id,title,body FROM docs"))
                    if((row[2]+" "+row[3]).ToLowerInvariant().Contains(q)) hits[row[0]]=row[1];
            }
            var items=new List<LibraryItem>();
            foreach(var row in db.Query("SELECT id,title,updated FROM "+section+" ORDER BY updated DESC,id"))
            {
                string target; bool match=hits.TryGetValue(row[0],out target);
                string title=row[1].Length>0?row[1]:"Без названия";
                if(q!="" && !match && !title.ToLowerInvariant().Contains(q)) continue;
                items.Add(new LibraryItem {Id=row[0],Title=title,Detail=Date(row[2])+(match?"   ·   найдено в тексте":""),Target=target});
            }
            refreshing=true;library.ItemsSource=items;
            var item=items.FirstOrDefault(x=>x.Id==select) ?? items.FirstOrDefault();
            library.SelectedItem=item;refreshing=false;
            Find<TextBlock>("ListCount").Text=(q!=""?"Найдено: ":"Всего: ")+items.Count;
            if(item!=null) {Show(item);library.ScrollIntoView(item);}
            else Empty(q.Length>0);
        }
        static TextBlock Text(string text,double size=14,string color="#332F29")
        {
            return new TextBlock {Text=text,FontSize=size,Foreground=Reading.Color(color),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,0,0,7)};
        }
        static Button ActionButton(string text,Action action)
        {
            var b=new Button {Content=text,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,3,7,5)};
            b.Click+=(s,e)=>action();return b;
        }
        void Heading(string label,string title)
        {
            reader.Children.Add(Text(label,12,"#8A4F38"));
            var t=Text(title,30);t.FontFamily=new FontFamily("Georgia");t.Margin=new Thickness(0,0,0,15);reader.Children.Add(t);
        }
        void Empty(bool filtering)
        {
            reader.Children.Clear();
            if(filtering) {Heading("Поиск","Совпадений нет");reader.Children.Add(Text("Попробуйте другое слово или выберите другой раздел."));return;}
            bool empty=Tables.All(t=>db.Value("SELECT count(*) FROM "+t)=="0");
            Heading("Личная библиотека",empty?"Откройте свой архив Claude":"В этом разделе пока пусто");
            reader.Children.Add(Text("Перетащите ZIP-архивы или распакованную папку в это окно. Можно выбрать несколько архивов за один раз.",16));
            reader.Children.Add(ActionButton("Выбрать файлы…",PickFiles));reader.Children.Add(ActionButton("Выбрать папку…",PickFolder));
        }
        static Expander Fold(string title,Func<FrameworkElement> build)
        {
            var e=new Expander {Header=title};
            e.Expanded+=(s,args)=>{if(e.Content==null) e.Content=build();};
            return e;
        }
        void Show(LibraryItem item)
        {
            reader.Children.Clear(); Find<ScrollViewer>("Scroll").ScrollToHome();
            try
            {
                if(section=="chats") Chat(item);
                else if(section=="projects") Project(item);
                else Artifact(item);
            }
            catch(Exception ex) {reader.Children.Add(Text("Не удалось открыть запись. "+ex.Message));}
        }
        void Chat(LibraryItem item)
        {
            var chat=db.Query("SELECT updated,refs,COALESCE((SELECT project FROM assignments WHERE chat=chats.id),project) FROM chats WHERE id=?",item.Id).Single();
            Heading("Чат   /   "+Date(chat[0]),item.Title);
            var choices=new List<LibraryItem>{new LibraryItem{Id="",Title="Без проекта"}};
            choices.AddRange(db.Query("SELECT id,title FROM projects ORDER BY title").Select(r=>new LibraryItem{Id=r[0],Title=r[1]}));
            var bar=new WrapPanel();bar.Children.Add(Text("Проект   ",14));
            var combo=new ComboBox {ItemsSource=choices,SelectedItem=choices.FirstOrDefault(x=>x.Id==chat[2])??choices[0],MinWidth=150,MaxWidth=340};
            combo.SetBinding(UIElement.IsEnabledProperty,new System.Windows.Data.Binding("IsEnabled"){Source=Find<Button>("ImportFiles")});
            combo.SelectionChanged+=(s,e)=>{
                var p=combo.SelectedItem as LibraryItem;
                if(p==null) return;
                try {db.Execute("INSERT OR REPLACE INTO assignments VALUES(?,?)",item.Id,p.Id);}
                catch(IOException ex) {MessageBox.Show(window,ex.Message,"Не удалось сохранить проект");Show(item);}
            };
            bar.Children.Add(combo);reader.Children.Add(bar);
            var related=db.Query("SELECT id,title FROM artifacts WHERE instr(?,lower(id))>0",chat[1]);
            if(related.Count>0) reader.Children.Add(Fold("Связанные артефакты · "+related.Count,()=>Links(related,"artifacts")));
            foreach(var row in db.Query("SELECT seq,sender,stamp,body FROM messages WHERE chat=? ORDER BY seq",item.Id))
            {
                bool human=row[1]=="human";var panel=new StackPanel();
                panel.Children.Add(Text((human?"Вы":"Claude")+"   ·   "+Date(row[2]),12,"#756655"));
                if(row[3].Length>0) panel.Children.Add(Reading.Markdown(row[3]));
                string seq=row[0]; panel.Children.Add(Fold("Вложения и детали сообщения",()=>Details(item.Id,seq)));
                var box=new Border {Child=panel,Padding=new Thickness(14,11,14,9),CornerRadius=new CornerRadius(8),
                    Background=Reading.Color(human?"#EEECE3":"#FAF9F5"),Margin=new Thickness(human?20:0,12,0,2)};
                reader.Children.Add(box);
                if(seq==item.Target)
                {
                    box.BorderBrush=Reading.Color("#B76D50");box.BorderThickness=new Thickness(2);
                    box.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(()=>box.BringIntoView(new Rect(0,0,1,1))));
                }
            }
        }
        FrameworkElement Details(string id,string seq)
        {
            var m=Json.Read(db.Value("SELECT data FROM messages WHERE chat=? AND seq=?",id,seq)) as Map;
            var panel=new StackPanel();panel.Children.Add(Text("Сообщение  "+m.S("uuid"),11));
            foreach(var f in m.Items("files")) panel.Children.Add(Text("Файл   "+f.S("file_name"),13));
            foreach(var f in m.Items("attachments")) panel.Children.Add(Fold("Вложение   "+f.S("file_name"),()=>Reading.Source(f.S("extracted_content"))));
            // Instantiate only the selected block, including for chats with thousands of tool events.
            var blocks=m.Items("content").Where(b=>b.S("type")!="text").ToList();
            if(blocks.Count>0)
            {
                var pick=new ComboBox {MaxDropDownHeight=280,ItemsSource=blocks.Select((b,i)=>(i+1)+". "+b.S("type")+"  "+b.S("name")).ToList()};
                var detail=new ContentControl();pick.SelectionChanged+=(s,e)=>{if(pick.SelectedIndex>=0) detail.Content=Reading.Source(Json.Write(blocks[pick.SelectedIndex]));};
                panel.Children.Add(Text("Блоки сообщения · "+blocks.Count,13));panel.Children.Add(pick);panel.Children.Add(detail);
            }
            return panel;
        }
        FrameworkElement Links(List<string[]> rows,string table)
        {
            var p=new StackPanel();foreach(var r in rows) p.Children.Add(ActionButton(r[1].Length==0?"Без названия":r[1],()=>Switch(table,r[0])));return p;
        }
        void Project(LibraryItem item)
        {
            var p=db.Query("SELECT description,instructions,updated FROM projects WHERE id=?",item.Id).Single();
            Heading("Проект   /   "+Date(p[2]),item.Title);
            if(p[0]!="") reader.Children.Add(Reading.Markdown(p[0]));
            reader.Children.Add(Text("Инструкции проекта",20));
            reader.Children.Add(Reading.Markdown(p[1]==""?"Инструкции в экспорте пусты.":p[1]));
            var docs=db.Query("SELECT id,title FROM docs WHERE project=? ORDER BY title",item.Id);
            reader.Children.Add(Text("База знаний · "+docs.Count,20));
            foreach(var d in docs)
            {
                var fold=Fold(d[1],()=>Reading.Markdown(db.Value("SELECT body FROM docs WHERE project=? AND id=?",item.Id,d[0])));
                reader.Children.Add(fold);if(d[0]==item.Target) fold.IsExpanded=true;
            }
            var chats=db.Query("SELECT c.id,c.title FROM chats c LEFT JOIN assignments a ON a.chat=c.id WHERE COALESCE(a.project,c.project)=? ORDER BY c.updated DESC",item.Id);
            reader.Children.Add(Text("Чаты проекта · "+chats.Count,20));
            if(chats.Count==0) reader.Children.Add(Text("Чтобы привязать чат, откройте его и выберите проект под заголовком."));
            else reader.Children.Add(Links(chats,"chats"));
        }
        void Artifact(LibraryItem item)
        {
            var a=db.Query("SELECT kind,active,versions FROM artifacts WHERE id=?",item.Id).Single();
            Heading(a[0]=="page"?"Страница":"Артефакт",item.Title);
            var versions=Json.Items(Json.Read(a[2])).ToList();
            var selector=new ComboBox {ItemsSource=versions.Select(v=>Date(v.S("created_at"))+"   ·   "+v.S("title")).ToList(),Margin=new Thickness(0,0,0,12)};
            reader.Children.Add(Text("Версии · "+versions.Count));reader.Children.Add(selector);
            var content=new StackPanel();reader.Children.Add(content);
            selector.SelectionChanged+=(s,e)=>{
                if(selector.SelectedIndex<0) return;
                var version=versions[selector.SelectedIndex];string v=version.S("id");content.Children.Clear();
                if(version.S("description")!="") content.Children.Add(Text(version.S("description")));
                if(a[0]=="page")
                {
                    if(v==a[1]) content.Children.Add(Reading.Markdown(db.Value("SELECT body FROM assets WHERE artifact=? AND path='page.md'",item.Id)));
                    else content.Children.Add(Text("Для этой версии в экспорте сохранились только метаданные."));
                }
                else
                {
                    string prefix="versions/"+v+"/";
                    var paths=db.Query("SELECT path FROM assets WHERE artifact=? AND instr(path,?)=1 ORDER BY path",item.Id,prefix);
                    string html=db.Value("SELECT body FROM assets WHERE artifact=? AND path=?",item.Id,prefix+"index.html");
                    if(html.Length>0) content.Children.Add(Fold("Текст страницы HTML",()=>Reading.HtmlPreview(html)));
                    content.Children.Add(Text("Файлы версии · "+paths.Count,18));
                    foreach(var path in paths) content.Children.Add(Fold(path[0].Substring(prefix.Length),()=>Reading.Source(db.Value("SELECT body FROM assets WHERE artifact=? AND path=?",item.Id,path[0]))));
                }
            };
            if(versions.Count>0) selector.SelectedIndex=Math.Max(0,versions.FindIndex(v=>v.S("id")==a[1]));
            string comments=db.Value("SELECT body FROM assets WHERE artifact=? AND path='comments.json'",item.Id);
            if(comments.Length>0 && Json.Items(Json.Read(comments)).Any()) reader.Children.Add(Fold("Комментарии к странице",()=>Reading.Source(comments)));
        }
    }
}
