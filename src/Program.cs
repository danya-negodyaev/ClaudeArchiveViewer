using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Markup;

namespace ClaudeArchiveViewer
{
    internal static class Program
    {
        [STAThread]
        public static void Main()
        {
            try
            {
                string path=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClaudeArchiveViewer","library.sqlite");
                using(var db=new Database(path))
                using(var xaml=Assembly.GetExecutingAssembly().GetManifestResourceStream("MainWindow.xaml"))
                {
                    var app=new Application();
                    var window=(Window)XamlReader.Load(xaml);
                    new Viewer(window,db,path);
                    app.Run(window);
                }
            }
            catch(Exception ex) {MessageBox.Show(ex.Message,"Claude Archive Viewer",MessageBoxButton.OK,MessageBoxImage.Error);}
        }
    }
}
