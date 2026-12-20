using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Threading;
using Autodesk.Revit.UI;

namespace Ook.Steel.Core
{
    /// <summary>Testing without the mouse: once any Ook command has run in this Revit session, a timer checks
    /// dlls/&lt;version&gt;/ook-command.txt every 2 s. The file is deleted and each line (a command, e.g. SelfTestFile) runs in
    /// Revit's API context through an ExternalEvent, always with the newest loaded Ook.Steel.dll. Results go to the log.</summary>
    public static class CommandFile
    {
        const string Key = "OokSteel.CommandFile";

        public static void Ensure(string folder)
        {
            var dom = AppDomain.CurrentDomain;
            if (dom.GetData(Key) != null) return; // one watcher per session, even after hot reloads of the DLL
            var path = Path.Combine(folder, "ook-command.txt");
            var ev = ExternalEvent.Create(new Handler { Path = path, Folder = folder });
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            string last = null;
            timer.Tick += (s, e) =>
            {
                try
                {
                    if (!File.Exists(path)) { last = null; return; }
                    var r = ev.Raise().ToString();
                    if (r != last) { Log.Write("Command file found, raise: " + r); last = r; }
                }
                catch (Exception ex) { Log.Write("Command watcher: " + ex.Message); }
            };
            timer.Start();
            dom.SetData(Key, new object[] { timer, ev });
            Log.Write("Command watcher started: " + path);
        }

        class Handler : IExternalEventHandler
        {
            public string Path, Folder;
            public string GetName() => "Ook command file";
            public void Execute(UIApplication app)
            {
                string[] cmds;
                try { cmds = File.ReadAllLines(Path).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray(); File.Delete(Path); }
                catch (Exception ex) { Log.Write("Command file: " + ex.Message); return; }
                // newest DLL: the one the pyRevit loader put in the AppDomain last
                var asm = AppDomain.CurrentDomain.GetData("OokSteel.Core") as Assembly;
                var run = asm?.GetType("Ook.Steel.Core.Loader")?.GetMethod("Run");
                foreach (var c in cmds)
                {
                    Log.Write("Command file: " + c);
                    if (app.ActiveUIDocument == null) { Log.Write("Command file: no open document"); break; }
                    try
                    {
                        if (run != null) run.Invoke(null, new object[] { app, Folder, c });
                        else Loader.Run(app, Folder, c);
                    }
                    catch (Exception ex) { Log.Write("Command file error: " + (ex.InnerException ?? ex)); }
                }
                Log.Write("Command file: done");
            }
        }
    }
}
