using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace ClaudeArchiveViewer
{
    // Windows 10 and 11 ship the SQLite C API in winsqlite3.dll.
    internal sealed class Database : IDisposable
    {
        const string Library = "winsqlite3";
        const CallingConvention Call = CallingConvention.Cdecl;
        [DllImport(Library, CallingConvention=Call)] static extern int sqlite3_open_v2(byte[] path, out IntPtr db, int flags, IntPtr vfs);
        [DllImport(Library, CallingConvention=Call)] static extern int sqlite3_close(IntPtr db);
        [DllImport(Library, CallingConvention=Call)] static extern int sqlite3_busy_timeout(IntPtr db, int milliseconds);
        [DllImport(Library, CallingConvention=Call)] static extern int sqlite3_prepare_v2(IntPtr db, byte[] sql, int size, out IntPtr stmt, IntPtr tail);
        [DllImport(Library, CallingConvention=Call)] static extern int sqlite3_bind_text(IntPtr stmt, int index, byte[] text, int size, IntPtr destructor);
        [DllImport(Library, CallingConvention=Call)] static extern int sqlite3_step(IntPtr stmt);
        [DllImport(Library, CallingConvention=Call)] static extern int sqlite3_finalize(IntPtr stmt);
        [DllImport(Library, CallingConvention=Call)] static extern int sqlite3_column_count(IntPtr stmt);
        [DllImport(Library, CallingConvention=Call)] static extern IntPtr sqlite3_column_text(IntPtr stmt, int index);
        [DllImport(Library, CallingConvention=Call)] static extern int sqlite3_column_bytes(IntPtr stmt, int index);
        [DllImport(Library, CallingConvention=Call)] static extern IntPtr sqlite3_errmsg16(IntPtr db);
        IntPtr handle;

        static byte[] Utf8(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }
        void Check(int rc)
        {
            if (rc != 0) throw new IOException("SQLite (" + rc + ") " + Marshal.PtrToStringUni(sqlite3_errmsg16(handle)));
        }
        public Database(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            try
            {
                Check(sqlite3_open_v2(Utf8(path), out handle, 6, IntPtr.Zero));
                Check(sqlite3_busy_timeout(handle, 10000));
                Query("PRAGMA journal_mode=WAL");
                foreach (string command in Schema.Split(';'))
                    if (command.Trim().Length != 0) Execute(command);
            }
            catch { Dispose(); throw; }
        }
        const string Schema = @"
          CREATE TABLE IF NOT EXISTS chats(id TEXT PRIMARY KEY,title TEXT,updated TEXT,refs TEXT,project TEXT);
          CREATE TABLE IF NOT EXISTS messages(chat TEXT,seq INTEGER,id TEXT,sender TEXT,stamp TEXT,body TEXT,search TEXT,data TEXT,PRIMARY KEY(chat,seq));
          CREATE TABLE IF NOT EXISTS projects(id TEXT PRIMARY KEY,title TEXT,updated TEXT,description TEXT,instructions TEXT);
          CREATE TABLE IF NOT EXISTS docs(project TEXT,id TEXT,title TEXT,body TEXT,PRIMARY KEY(project,id));
          CREATE TABLE IF NOT EXISTS artifacts(id TEXT PRIMARY KEY,title TEXT,updated TEXT,kind TEXT,active TEXT,versions TEXT);
          CREATE TABLE IF NOT EXISTS assets(artifact TEXT,path TEXT,body TEXT,PRIMARY KEY(artifact,path));
          CREATE TABLE IF NOT EXISTS assignments(chat TEXT PRIMARY KEY,project TEXT)";

        public List<string[]> Query(string sql, params string[] args)
        {
            var rows = new List<string[]>();
            IntPtr statement;
            Check(sqlite3_prepare_v2(handle, Utf8(sql), -1, out statement, IntPtr.Zero));
            try
            {
                for (int i=0; i<args.Length; i++)
                {
                    byte[] bytes = Utf8(args[i] ?? "");
                    Check(sqlite3_bind_text(statement, i + 1, bytes, bytes.Length - 1, new IntPtr(-1)));
                }
                int rc;
                while ((rc = sqlite3_step(statement)) == 100)
                {
                    var row = new string[sqlite3_column_count(statement)];
                    for (int i=0; i<row.Length; i++)
                    {
                        IntPtr ptr = sqlite3_column_text(statement,i);
                        var bytes = new byte[sqlite3_column_bytes(statement,i)];
                        if (bytes.Length > 0) Marshal.Copy(ptr,bytes,0,bytes.Length);
                        row[i] = Encoding.UTF8.GetString(bytes);
                    }
                    rows.Add(row);
                }
                if (rc != 101) Check(rc);
                return rows;
            }
            finally { sqlite3_finalize(statement); }
        }
        public void Execute(string sql, params string[] args) { Query(sql,args); }
        public string Value(string sql, params string[] args) { return Query(sql,args).Select(r=>r[0]).FirstOrDefault() ?? ""; }
        public void Dispose()
        {
            if (handle != IntPtr.Zero) { sqlite3_close(handle); handle = IntPtr.Zero; }
        }
    }
}
