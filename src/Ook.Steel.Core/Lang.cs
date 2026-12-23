using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Interface language. The plugin is written in English; every text shown to the user goes through T(),
    /// which looks it up in a translation table for the current language. Tables are plain text files
    /// "English => Translation", one per language (Lang/ru.txt embedded; a file dlls/lang/xx.txt next to the
    /// DLL is read too, so a language can be added or corrected without a new build).
    /// The language follows pyRevit's interface language (which by default follows Revit), else Revit's own.
    /// Unknown language → English.
    /// Whole texts are matched first; otherwise known phrases inside a longer text are replaced
    /// (check messages with numbers, lists of reasons), so numbers and element ids stay as they are.
    /// </summary>
    public static class Lang
    {
        public static string Code { get; private set; } = "en";
        static Dictionary<string, string> _map = new Dictionary<string, string>();
        static Regex _rx;
        /// <summary>Common words that are headings of the Schedules window: translated only when they are the whole text, never inside a sentence.</summary>
        static readonly HashSet<string> WholeOnly = new HashSet<string> { "Standard", "Name", "Class", "Count", "Example", "Schedule", "Schedules" };
        static string _folder;

        /// <summary>Called once per command. locale: pyRevit locale code (e.g. "ru", "de_de", "uk") or null.</summary>
        public static void Init(Autodesk.Revit.ApplicationServices.Application app, string folder, string locale)
        {
            _folder = folder;
            string code = FromLocale(locale);
            if (code == null && app != null) code = FromRevit(app.Language.ToString());
            Set(code ?? "en");
        }

        static string FromLocale(string loc)
        {
            if (string.IsNullOrWhiteSpace(loc)) return null;
            loc = loc.Trim().ToLowerInvariant();
            int i = loc.IndexOfAny(new[] { '_', '-' });
            return i > 0 ? loc.Substring(0, i) : loc;
        }

        static string FromRevit(string lt)
        {
            switch (lt)
            {
                case "Russian": return "ru";
                case "German": return "de";
                case "French": return "fr";
                case "Spanish": return "es";
                case "Italian": return "it";
                case "Polish": return "pl";
                case "Czech": return "cs";
                case "Hungarian": return "hu";
                case "Dutch": return "nl";
                case "Brazilian_Portuguese": return "pt";
                default: return "en";
            }
        }

        public static void Set(string code)
        {
            Code = code ?? "en";
            _map = new Dictionary<string, string>(StringComparer.Ordinal);
            _rx = null;
            if (Code == "en") return;
            Load(ReadEmbedded(Code));
            try
            {
                var f = _folder == null ? null : Path.Combine(_folder, "lang", Code + ".txt");
                if (f != null && File.Exists(f)) Load(File.ReadAllText(f, Encoding.UTF8));
            }
            catch (Exception ex) { Log.Write("Lang: " + ex.Message); }
            if (_map.Count == 0) { Code = "en"; return; }
            var keys = _map.Keys.Where(k => k.Length > 1 && !WholeOnly.Contains(k)).OrderByDescending(k => k.Length).Select(Regex.Escape);
            _rx = new Regex(@"(?<![\p{L}\p{N}])(" + string.Join("|", keys) + @")(?![\p{L}\p{N}])", RegexOptions.CultureInvariant);
        }

        static string ReadEmbedded(string code)
        {
            var asm = typeof(Lang).Assembly;
            var name = asm.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith(".Lang." + code + ".txt", StringComparison.OrdinalIgnoreCase));
            if (name == null) return null;
            using (var s = asm.GetManifestResourceStream(name))
            using (var r = new StreamReader(s, Encoding.UTF8)) return r.ReadToEnd();
        }

        /// <summary>A text in all languages of the plugin: names in a project may come from a colleague with another Revit language.</summary>
        public static List<string> InAll(string en)
        {
            var res = new List<string> { en, T(en) };
            foreach (var code in new[] { "ru", "de", "fr", "pl" })
                foreach (var l in (ReadEmbedded(code) ?? "").Split('\n')) if (l.StartsWith(en + " => ", StringComparison.Ordinal)) res.Add(l.Substring(en.Length + 4).Trim());
            return res.Distinct().ToList();
        }

        /// <summary>Lines "English => Translation"; '#' starts a comment; "\n" in a line means a line break.</summary>
        static void Load(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            foreach (var raw in text.Split('\n'))
            {
                var line = raw.TrimEnd('\r');
                if (line.TrimStart().StartsWith("#") || line.Trim().Length == 0) continue;
                int i = line.IndexOf(" => ", StringComparison.Ordinal);
                if (i <= 0) continue;
                var en = line.Substring(0, i).Trim().Replace("\\n", "\n");
                var tr = line.Substring(i + 4).Trim().Replace("\\n", "\n");
                if (en.Length > 0 && tr.Length > 0) _map[en] = tr;
            }
        }

        /// <summary>Translates a text for display. Never use the result as a stored value.</summary>
        public static string T(string s)
        {
            if (string.IsNullOrEmpty(s) || _rx == null) return s;
            if (_map.TryGetValue(s, out var whole)) return whole;
            return _rx.Replace(s, m => _map.TryGetValue(m.Value, out var t) ? t : m.Value);
        }

        /// <summary>Translates the fixed texts of a WPF window built in code (titles, labels, buttons, tooltips).</summary>
        public static void Apply(System.Windows.DependencyObject root)
        {
            if (_rx == null || root == null) return;
            switch (root)
            {
                case System.Windows.Window w: w.Title = T(w.Title); break;
                case System.Windows.Controls.TextBlock tb: if (tb.Inlines.Count <= 1) tb.Text = T(tb.Text); break;
                case System.Windows.Controls.HeaderedContentControl h when h.Header is string hs: h.Header = T(hs); break;
            }
            if (root is System.Windows.Controls.ContentControl cc && cc.Content is string cs) cc.Content = T(cs);
            if (root is System.Windows.FrameworkElement fe && fe.ToolTip is string tt) fe.ToolTip = T(tt);
            foreach (var child in System.Windows.LogicalTreeHelper.GetChildren(root).OfType<System.Windows.DependencyObject>())
                Apply(child);
        }
    }
}
