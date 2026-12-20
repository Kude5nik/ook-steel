using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Autodesk.Revit.UI;

namespace Ook.Steel.Core
{
    /// <summary>Implemented once per connection plugin assembly (e.g. Beam to Column).</summary>
    public interface IOokPlugin { void Register(); }

    /// <summary>
    /// Entry point called from the pyRevit buttons. The DLLs are loaded from bytes, so files are never locked
    /// and a new version is picked up on the next click, without restarting Revit.
    /// </summary>
    public static class Loader
    {
        public static readonly Dictionary<string, Func<UIApplication, Result>> Commands = new Dictionary<string, Func<UIApplication, Result>>();
        static Dictionary<string, Assembly> _asm;

        public static void Run(UIApplication ui, string folder, string command)
        {
            try
            {
                Init(folder);
                if (!Commands.TryGetValue(command, out var f)) { TaskDialog.Show("Ook", "Unknown command: " + command); return; }
                f(ui);
            }
            catch (Exception ex) { Log.Write(ex.ToString()); TaskDialog.Show("Ook", "Error: " + ex.Message); }
        }

        static void Init(string folder)
        {
            if (_asm != null) return;
            Log.SetFolder(folder);
            _asm = new Dictionary<string, Assembly> { [typeof(Loader).Assembly.GetName().Name] = typeof(Loader).Assembly };
            AppDomain.CurrentDomain.AssemblyResolve += Resolve;
            Commands["Edit"] = Flow.Edit;
            foreach (var file in Directory.GetFiles(folder, "Ook.Steel.*.dll").Where(x => !x.EndsWith("Ook.Steel.Core.dll", StringComparison.OrdinalIgnoreCase)))
            {
                var a = Assembly.Load(File.ReadAllBytes(file));
                _asm[a.GetName().Name] = a;
            }
            foreach (var a in _asm.Values.ToList())
                foreach (var t in a.GetTypes().Where(t => typeof(IOokPlugin).IsAssignableFrom(t) && !t.IsAbstract && !t.IsInterface))
                    ((IOokPlugin)Activator.CreateInstance(t)).Register();
            Log.Write("Ook Steel loaded from " + folder + ": " + string.Join(", ", _asm.Keys));
        }

        static Assembly Resolve(object sender, ResolveEventArgs e)
        {
            var name = new AssemblyName(e.Name).Name;
            // older copies of the core stay in memory after an update: only the current one answers
            if (!ReferenceEquals(AppDomain.CurrentDomain.GetData("OokSteel.Core"), typeof(Loader).Assembly)) return null;
            return _asm != null && _asm.TryGetValue(name, out var a) ? a : null;
        }
    }
}
