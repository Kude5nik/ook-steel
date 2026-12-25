using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Ook.Steel.Core.UI
{
    /// <summary>
    /// Our ribbon buttons look alike (Pavel 2026-12-25). Two things pyRevit has no setting for: it gives a split button a 24 px icon instead of 32,
    /// and Revit makes a button as wide as its longest line of text. The ribbon of Revit is AdWindows.dll, reached here by names only: when a
    /// version of Revit has no such property, the buttons stay as they were. pyRevit builds the buttons after its startup scripts and
    /// again at every Reload, so for a while after the start the buttons are looked at every two seconds.
    /// </summary>
    public static class RibbonLook
    {
        const double Least = 68, Icon = 32;   // px at 100 %
        const int Looks = 45;
        static DispatcherTimer _timer; static int _left; static bool _failed; static string _last;

        /// <summary>From the start of Revit and pyRevit Reload.</summary>
        public static void Watch(string folder)
        {
            _left = Looks; _failed = false;
            if (_timer != null) return;
            _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += (s, e) => { Apply(folder); if (--_left <= 0 || _failed) { _timer.Stop(); _timer = null; } };
            _timer.Start();
        }

        /// <summary>Also at every press of a button of ours: costs next to nothing when all is right.</summary>
        public static void Apply(string folder)
        {
            if (_failed) return;
            try
            {
                var type = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "AdWindows")?.GetType("Autodesk.Windows.ComponentManager");
                var ribbon = type?.GetProperty("Ribbon")?.GetValue(null); if (ribbon == null) return;
                int seen = 0, done = 0;
                foreach (var tab in Each(Of(ribbon, "Tabs")).Where(t => Of(t, "Title") as string == "Ook"))
                    foreach (var panel in Each(Of(tab, "Panels")).Select(p => Of(p, "Source")).Where(p => (Of(p, "Title") as string ?? "").StartsWith("Steel ", StringComparison.Ordinal)))
                        foreach (var b in Each(Of(panel, "Items")).Where(IsButton))
                        {
                            seen++;
                            if (Of(b, "MinWidth") is double w && !(w >= Least) && Give(b, "MinWidth", Least)) done++;
                            if (Of(b, "Items") is IEnumerable inner && Bigger(b, inner, folder)) done++;
                        }
                if (done == 0) return;
                var text = $"Ribbon: {seen} buttons, {done} changes"; if (text != _last) Log.Write(text); _last = text;
            }
            catch (Exception ex) { _failed = true; Log.Write("Ribbon look: " + ex.Message); }
        }

        /// <summary>The icon of a button with a list under it (Dimensions).</summary>
        static bool Bigger(object button, IEnumerable inner, string folder)
        {
            var all = new List<object> { button };
            if (Of(button, "IsSynchronizedWithCurrentItem") is bool same && same && Of(button, "Current") is object now) all.Add(now);
            bool any = false;
            foreach (var b in all)
            {
                if (!(Of(b, "LargeImage") is BitmapSource have) || have.Width >= Icon - 1) continue;
                var image = Picture(folder, Of(button, "Text") as string); if (image == null) return any;
                any |= Give(b, "LargeImage", image);
            }
            return any;
        }

        static readonly Dictionary<string, BitmapSource> Pictures = new Dictionary<string, BitmapSource>();
        static BitmapSource Picture(string folder, string title)
        {
            title = (title ?? "").Replace("\r", "").Replace("\n", " ").Trim(); if (title == "") return null;
            if (Pictures.TryGetValue(title, out var got)) return got;
            var ext = Path.GetDirectoryName(Path.GetDirectoryName(folder.TrimEnd('\\', '/')));   // …extension\dlls\2027
            var file = Directory.GetDirectories(ext, title + ".split*", SearchOption.AllDirectories).Select(d => Path.Combine(d, "icon.png")).FirstOrDefault(File.Exists);
            BitmapSource res = null;
            if (file != null)
            {
                // twice the pixels at twice the density, as pyRevit does it: sharp on a screen with 200 %
                var b = new BitmapImage(); int px = (int)Icon * 2;
                using (var s = File.OpenRead(file)) { b.BeginInit(); b.CacheOption = BitmapCacheOption.OnLoad; b.DecodePixelWidth = px; b.DecodePixelHeight = px; b.StreamSource = s; b.EndInit(); }
                int stride = px * 4; var data = new byte[stride * px];
                var plain = new FormatConvertedBitmap(b, System.Windows.Media.PixelFormats.Bgra32, null, 0); plain.CopyPixels(data, stride, 0);
                res = BitmapSource.Create(px, px, 192, 192, System.Windows.Media.PixelFormats.Bgra32, null, data, stride); res.Freeze();
            }
            return Pictures[title] = res;
        }

        static bool IsButton(object o) { for (var t = o.GetType(); t != null; t = t.BaseType) if (t.Name == "RibbonButton") return true; return false; }
        static IEnumerable<object> Each(object list) => list is IEnumerable e ? e.Cast<object>().Where(x => x != null).ToList() : new List<object>();
        static object Of(object o, string name)
        {
            if (o == null) return null;
            // the nearest class wins: some properties are declared again in a derived class
            for (var t = o.GetType(); t != null; t = t.BaseType)
            {
                var p = t.GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly);
                if (p != null && p.CanRead && p.GetIndexParameters().Length == 0) return p.GetValue(o);
            }
            return null;
        }
        static bool Give(object o, string name, object value)
        {
            for (var t = o.GetType(); t != null; t = t.BaseType)
            {
                var p = t.GetProperty(name, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly);
                if (p != null && p.GetSetMethod() != null) { p.SetValue(o, value); return true; }
            }
            return false;
        }
    }
}
