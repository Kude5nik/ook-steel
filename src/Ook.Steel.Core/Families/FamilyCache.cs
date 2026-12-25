using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Families
{
    /// <summary>
    /// The files inside the plugin are saved in Revit 2022 (an older Revit cannot open newer ones), so a newer Revit upgrades them, with its own
    /// "upgrade" window, every time one is loaded or opened: for each new project and for each new weld size (Pavel 2026-12-23: families must be
    /// updated once and that is it). Here all of them are upgraded together, once per Revit version, and kept in
    /// %AppData%\Ook\SteelConnections\families\&lt;year&gt;. A file that a new version of the plugin does not change is not upgraded again.
    /// Files that are already upgraded can lie in the plugin itself, dlls\&lt;year&gt;\families (command FamilyCacheShip): then nothing is upgraded at all.
    /// For the other versions it is done when the plugin is loaded, at once after its installation, not in the middle of the first connection (Pavel 2026-12-25).
    /// </summary>
    public static class FamilyCache
    {
        static readonly string[] Files = { "Plate.rfa", "Bolts.rfa", "WeldBase.rfa", "Cutter.rfa", "BreakLine.rfa", "AngleEqual.rfa", "AngleUnequal.rfa", "Schedules.rvt" };

        static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ook", "SteelConnections", "families",
            "20" + typeof(Document).Assembly.GetName().Version.Major);

        static string Shipped => Path.Combine(Path.GetDirectoryName(Log.PathName), "families");

        /// <summary>Is there still something to upgrade in this Revit?</summary>
        public static bool Missing() => !_done && Files.Any(f => Find(f) == null && Tries(f) < 2);

        /// <summary>Developer command "FamilyCacheShip": puts the upgraded files of this Revit version beside the DLL; from there they go into the
        /// repository, extension/OokSteel.extension/dlls/&lt;year&gt;/families, and to the users.</summary>
        public static Autodesk.Revit.UI.Result Ship(Autodesk.Revit.UI.UIApplication ui)
        {
            Directory.CreateDirectory(Shipped); int n = 0;
            foreach (var old in Directory.GetFiles(Shipped)) File.Delete(old);
            foreach (var f in Files) { var p = PathOf(f); if (File.Exists(p)) { File.Copy(p, Path.Combine(Shipped, Path.GetFileName(p)), true); n++; } }
            Log.Write($"Family cache: {n} of {Files.Length} files put into {Shipped}"); return Autodesk.Revit.UI.Result.Succeeded;
        }

        /// <summary>Developer command "FamilyCacheIdle": forgets the copies of this Revit version, so the next idle moment makes them as after an installation.</summary>
        internal static void Forget() { foreach (var f in Files) File.Delete(PathOf(f)); _done = false; }

        static readonly Dictionary<string, string> _paths = new Dictionary<string, string>();
        /// <summary>Upgraded copy of a file inside the plugin; the name holds a check sum, so a changed file gets a copy of its own.</summary>
        static string PathOf(string res)
        {
            if (_paths.TryGetValue(res, out var p)) return p;
            using (var s = typeof(FamilyCache).Assembly.GetManifestResourceStream("Ook.Steel.Core." + res))
            using (var h = SHA256.Create())
            {
                if (s == null) throw new OokException("Embedded family not found: " + res);
                var sum = string.Concat(h.ComputeHash(s).Take(5).Select(b => b.ToString("x2")));
                return _paths[res] = Path.Combine(Folder, Path.GetFileNameWithoutExtension(res) + "-" + sum + Path.GetExtension(res));
            }
        }

        /// <summary>The upgraded copy when there is one, else null: then the file inside the plugin is used and Revit upgrades it.</summary>
        internal static string Find(string res)
        {
            if (!Files.Contains(res)) return null;
            var p = PathOf(res); if (File.Exists(p)) return p;
            p = Path.Combine(Shipped, Path.GetFileName(p)); return File.Exists(p) ? p : null;
        }

        /// <summary>Notes that a file is being upgraded; the note is removed afterwards. Revit itself has closed once during these upgrades (2027.2, a fault in
        /// its usage reporting, AdpSDKCore.dll, on a thread of its own), so a file that Revit has not survived twice is left alone: it is then
        /// upgraded by Revit on loading, as before.</summary>
        static int Tries(string res) => File.Exists(PathOf(res) + ".try") ? File.ReadAllText(PathOf(res) + ".try").Length : 0;

        static bool _done;
        /// <summary>Upgrades what is missing. OUTSIDE a transaction, before the first command of a Revit session. A failure is only logged.</summary>
        public static void Prepare(Application app)
        {
            if (_done) return;
            _done = true; // one try per session: a failure must not slow down every click
            List<string> todo;
            try { todo = Files.Where(f => Find(f) == null && Tries(f) < 2).ToList(); if (todo.Count == 0) return; }
            catch (Exception ex) { Log.Write("Family cache: " + ex.Message); return; }
            var time = System.Diagnostics.Stopwatch.StartNew(); UI.ProgressWindow win = null; int n = 0;
            var tmp = Path.Combine(Path.GetTempPath(), "OokSteel", "upgrade-" + System.Diagnostics.Process.GetCurrentProcess().Id);
            try
            {
                Directory.CreateDirectory(tmp); Directory.CreateDirectory(Folder);
                foreach (var res in todo)
                    try
                    {
                        var src = Path.Combine(tmp, res); FamilyService.CopyResource(res, src);
                        bool current; using (var info = BasicFileInfo.Extract(src)) current = info.IsSavedInCurrentVersion;
                        var ready = src;
                        if (!current)
                        {
                            if (win == null) win = new UI.ProgressWindow(todo.Count, "Preparing the families for this Revit version, once", false);
                            win.Report(n, Path.GetFileNameWithoutExtension(res));
                            File.AppendAllText(PathOf(res) + ".try", "x");
                            ready = Path.Combine(tmp, "new-" + res); var d = app.OpenDocumentFile(src);
                            try { d.SaveAs(ready, new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1 }); } finally { d.Close(false); }
                        }
                        var part = PathOf(res) + ".part"; File.Copy(ready, part, true); // a power cut never leaves half a family under the final name
                        if (Find(res) == null) File.Move(part, PathOf(res)); else File.Delete(part);
                        File.Delete(PathOf(res) + ".try"); n++;
                    }
                    catch (Exception ex) { Log.Write("Family cache, " + res + ": " + ex); }
                // copies of older versions of the plugin
                var keep = new HashSet<string>(Files.SelectMany(f => new[] { PathOf(f), PathOf(f) + ".try" }), StringComparer.OrdinalIgnoreCase);
                foreach (var old in Directory.GetFiles(Folder).Where(f => !keep.Contains(f) && File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-2))) File.Delete(old);
            }
            catch (Exception ex) { Log.Write("Family cache: " + ex); }
            finally
            {
                win?.Dispose();
                try { Directory.Delete(tmp, true); } catch (Exception ex) { Log.Write("Family cache, temporary files: " + ex.Message); }
            }
            Log.Write($"Family cache: {n} of {todo.Count} file(s) prepared for Revit {app.VersionNumber}, {time.ElapsedMilliseconds} ms");
        }

        /// <summary>Developer command "FamilyCacheTest": makes the cache anew and logs the Revit version of every copy and the time to open the
        /// base of the welds from the plugin and from the cache.</summary>
        public static Autodesk.Revit.UI.Result Test(Autodesk.Revit.UI.UIApplication ui)
        {
            var app = ui.Application; long Open(string path) { var t = System.Diagnostics.Stopwatch.StartNew(); var d = app.OpenDocumentFile(path); d.Close(false); return t.ElapsedMilliseconds; }
            foreach (var f in Files) { var p = PathOf(f); if (File.Exists(p)) File.Delete(p); }
            _done = false; Prepare(app); _done = false; Prepare(app); // the second call has nothing to do
            foreach (var res in Files)
            {
                var raw = Path.Combine(Path.GetTempPath(), "OokSteel", "test-" + res); FamilyService.CopyResource(res, raw); var made = Find(res);
                using (var a = BasicFileInfo.Extract(raw))
                    if (made == null) Log.Write($"CACHE FAIL {res}: no copy");
                    else using (var b = BasicFileInfo.Extract(made)) Log.Write($"CACHE {(b.IsSavedInCurrentVersion ? "PASS" : "FAIL")} {res}: {a.Format} -> {b.Format}, opened in {Open(raw)} ms before, {Open(made)} ms now");
                File.Delete(raw);
            }
            return Autodesk.Revit.UI.Result.Succeeded;
        }
    }
}
