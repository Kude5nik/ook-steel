using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Keeps an updated installation tidy. A ZIP copied over an older version leaves the button folders that the new version
    /// no longer has, and pyRevit shows them even when the panel layout does not list them (Pavel 2026-12-23).
    /// </summary>
    static class Installation
    {
        /// <summary>Buttons of earlier versions, relative to Ook.tab. Add a line whenever a button folder is removed or renamed.</summary>
        static readonly string[] Retired = { @"Steel Tools.panel\Connection Status.pushbutton", @"Steel Tools.panel\Dimensions.pushbutton" };
        static readonly string[] ButtonFiles = { "bundle.yaml", "icon.png", "script.py" };
        const string SaidKey = "OokSteel.CopiesSaid";

        public static string Version { get { var v = typeof(Installation).Assembly.GetName().Version; return v.Major + "." + v.Minor; } }

        /// <param name="dlls">…\OokSteel.extension\dlls\2022</param>
        static string Root(string dlls) => Path.GetDirectoryName(Path.GetDirectoryName(dlls.TrimEnd('\\', '/')));

        public static void RemoveRetired(string dlls)
        {
            foreach (var r in Retired)
                try
                {
                    var d = Path.Combine(Root(dlls), "Ook.tab", r);
                    if (!Directory.Exists(d)) continue;
                    var other = Directory.GetFileSystemEntries(d).Select(Path.GetFileName).Where(n => !ButtonFiles.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList();
                    if (other.Count > 0) { Log.Write($"Old button kept, it holds other files ({string.Join(", ", other)}): {d}"); continue; }
                    foreach (var f in ButtonFiles) File.Delete(Path.Combine(d, f));
                    Directory.Delete(d);
                    Log.Write("Old button removed, it goes from the ribbon at the next pyRevit Reload: " + d);
                }
                catch (Exception ex) { Log.Write("Old button not removed: " + ex.Message); }
        }

        /// <summary>Other copies of the plugin in the folders pyRevit loads extensions from.</summary>
        static List<string> Copies(string dlls)
        {
            var own = Path.GetFullPath(Root(dlls));
            var app = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var places = new List<string> { Path.GetDirectoryName(own), Path.Combine(app, "pyRevit", "Extensions"), Path.Combine(app, "pyRevit-Master", "extensions") };
            var ini = Path.Combine(app, "pyRevit", "pyRevit_config.ini");
            if (File.Exists(ini))
                foreach (var line in File.ReadAllLines(ini).Where(l => Regex.IsMatch(l, @"^\s*userextensions\s*=", RegexOptions.IgnoreCase)))
                    places.AddRange(Regex.Matches(line, "\"([^\"]+)\"").Cast<Match>().Select(m => m.Groups[1].Value.Replace(@"\\", @"\")));
            var found = new List<string>();
            foreach (var p in places)
                try
                {
                    if (Directory.Exists(p))
                        found.AddRange(Directory.GetDirectories(p, "*.extension").Where(d => File.Exists(Path.Combine(d, "lib", "ook_steel_loader.py"))).Select(Path.GetFullPath));
                }
                catch (Exception ex) { Log.Write($"Copies, {p}: {ex.Message}"); }
            return found.Distinct(StringComparer.OrdinalIgnoreCase).Where(d => !d.Equals(own, StringComparison.OrdinalIgnoreCase)).ToList();
        }

        /// <summary>Says once per Revit session that a second copy is installed. It is never deleted by the plugin.</summary>
        public static void WarnCopies(string dlls)
        {
            try
            {
                if (AppDomain.CurrentDomain.GetData(SaidKey) != null) return;
                AppDomain.CurrentDomain.SetData(SaidKey, true);
                var copies = Copies(dlls);
                Log.Write($"Version {Version}, other copies: {(copies.Count == 0 ? "none" : string.Join("; ", copies))}");
                if (copies.Count == 0) return;
                UI.Msg.Info(Lang.T("Ook Steel is installed more than once, so old buttons or an old version may appear. Keep one folder, delete the others and press pyRevit → Reload.")
                    + $"\n\n{Lang.T("In use now")} ({Version}):\n{Root(dlls)}\n\n{Lang.T("Other copies")}:\n{string.Join("\n", copies)}");
            }
            catch (Exception ex) { Log.Write("Copies: " + ex.Message); }
        }
    }
}
