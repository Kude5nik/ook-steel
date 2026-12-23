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

        /// <summary>The watcher runs only where the developer extension is installed (OokSteelDev.extension next to
        /// OokSteel.extension; folder = OokSteel.extension/dlls/&lt;version&gt;). It is not shipped to users.</summary>
        public static bool DevMode(string folder)
        {
            var extensions = Directory.GetParent(folder)?.Parent?.Parent?.FullName;
            return extensions != null && Directory.Exists(Path.Combine(extensions, "OokSteelDev.extension"));
        }

        public static void Ensure(string folder)
        {
            var dom = AppDomain.CurrentDomain;
            // one watcher per session; a newer build of this DLL replaces the watcher of an older one
            var ver = typeof(CommandFile).Assembly.ManifestModule.ModuleVersionId.ToString();
            if (dom.GetData(Key) is object[] old)
            {
                if (old.Length > 2 && (old[2] as string) == ver) return;
                try { (old[0] as DispatcherTimer)?.Stop(); } catch { }
            }
            var path = Path.Combine(folder, "ook-command.txt");
            var ev = ExternalEvent.Create(new Handler { Path = path, Folder = folder });
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            string last = null; DateTime since = DateTime.MinValue, told = DateTime.MinValue;
            timer.Tick += (s, e) =>
            {
                try
                {
                    if (!File.Exists(path)) { last = null; since = DateTime.MinValue; return; }
                    if (since == DateTime.MinValue) since = told = DateTime.Now;
                    var r = ev.Raise().ToString();
                    if (r != last) { Log.Write("Command file found, raise: " + r); last = r; }
                    if (DateTime.Now - told > TimeSpan.FromSeconds(30))
                    {
                        told = DateTime.Now;
                        Log.Write($"Command file: still waiting {(int)(DateTime.Now - since).TotalSeconds} s, Revit is busy (an open Ook window, a pick in progress or another command)");
                    }
                }
                catch (Exception ex) { Log.Write("Command watcher: " + ex.Message); }
            };
            timer.Start();
            dom.SetData(Key, new object[] { timer, ev, ver });
            Log.Write("Command watcher started: " + path);
        }

        class Handler : IExternalEventHandler
        {
            public string Path, Folder;
            public string GetName() => "Ook command file";
            public void Execute(UIApplication app)
            {
                if (app.ActiveUIDocument == null) return; // the file waits for a model to be opened
                string[] cmds;
                try { cmds = File.ReadAllLines(Path).Select(l => l.Trim()).Where(l => l.Length > 0).ToArray(); File.Delete(Path); }
                catch (Exception ex) { Log.Write("Command file: " + ex.Message); return; }
                // newest DLL: load it from bytes if the file changed (same keys as the pyRevit loader, lib/ook_steel_loader.py)
                var dom = AppDomain.CurrentDomain;
                var dll = System.IO.Path.Combine(Folder, "Ook.Steel.dll");
                var stamp = Folder + "|" + File.GetLastWriteTimeUtc(dll).Ticks;
                var asm = dom.GetData("OokSteel.Core") as Assembly;
                if (asm == null || (dom.GetData("OokSteel.Stamp") as string) != stamp)
                {
                    try { asm = Assembly.Load(File.ReadAllBytes(dll)); dom.SetData("OokSteel.Core", asm); dom.SetData("OokSteel.Stamp", stamp); Log.Write("Command file: loaded the new Ook.Steel.dll"); }
                    catch (Exception ex) { Log.Write("Command file: DLL load failed: " + ex.Message); }
                }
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
