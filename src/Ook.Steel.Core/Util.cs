using System;
using System.Globalization;
using System.IO;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core
{
    /// <summary>Unit conversion: Revit works in feet, the plugin in millimetres.</summary>
    public static class U
    {
        public const double MmPerFt = 304.8;
        public static double Ft(double mm) => mm / MmPerFt;
        public static double Mm(double ft) => ft * MmPerFt;
        public static double Ceil5(double mm) => Math.Ceiling(mm / 5.0 - 1e-9) * 5.0;
        /// <summary>.NET 8 and 10 (Revit 2025+) write a tiny negative number as "-0", .NET Framework wrote "0".</summary>
        public static string F(double v) { var s = v.ToString("0.##", CultureInfo.InvariantCulture); return s == "-0" ? "0" : s; }
        public static bool TryParse(string s, out double v) =>
            double.TryParse((s ?? "").Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    public static class Ids
    {
#if REVIT2024_OR_GREATER
        public static long Value(ElementId id) => id.Value;
        public static ElementId Make(long v) => new ElementId(v);
#else
        public static long Value(ElementId id) => id.IntegerValue;
        public static ElementId Make(long v) => new ElementId((int)v);
#endif
    }

    public static class Views
    {
        /// <summary>The view the user works in. Document.ActiveView can also be the Project Browser: after a click there the commands took it for the
        /// open view (Pavel 2026-12-24).</summary>
        public static View Open(Document doc)
        {
            try { if (new Autodesk.Revit.UI.UIDocument(doc).ActiveGraphicalView is View v) return v; } catch (Exception ex) { Log.Write("Open view: " + ex.Message); }
            return doc.ActiveView;
        }
    }

    /// <summary>Simple log next to the add-in, used during testing.</summary>
    public static class Log
    {
        static string _path;
        public static void SetFolder(string dir) { _path = System.IO.Path.Combine(dir, "OokSteel.log"); }
        public static string PathName
        {
            get
            {
                if (_path != null) return _path;
                try
                {
                    var dir = System.IO.Path.GetDirectoryName(typeof(Log).Assembly.Location);
                    _path = System.IO.Path.Combine(dir, "OokSteel.log");
                    File.AppendAllText(_path, "");
                }
                catch { _path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "OokSteel.log"); }
                return _path;
            }
        }
        /// <summary>Above this size the log starts anew; the one before it stays beside it as OokSteel.old.log.</summary>
        const long MostBytes = 5 * 1024 * 1024;
        static int _lines;
        static void Turn()
        {
            if (_lines++ % 1000 != 0) return;
            try
            {
                var f = new FileInfo(PathName); if (!f.Exists || f.Length < MostBytes) return;
                var old = System.IO.Path.ChangeExtension(PathName, ".old.log"); if (File.Exists(old)) File.Delete(old);
                File.Move(PathName, old);
            }
            catch { }   // another Revit is writing: next time
        }
        public static void Write(string msg)
        {
            Turn();
            try { File.AppendAllText(PathName, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss ") + msg + Environment.NewLine); } catch { }
        }
        public static string P(XYZ p) => p == null ? "null" : $"({U.F(U.Mm(p.X))}, {U.F(U.Mm(p.Y))}, {U.F(U.Mm(p.Z))})";
    }

    public class OokException : Exception { public OokException(string m) : base(m) { } }

    /// <summary>After the corrections made by hand no part of the connection is left.</summary>
    public class NothingLeftException : OokException { public NothingLeftException() : base("Nothing is left of this connection.") { } }

    /// <summary>Members no connection type is made for yet (tube beams, a beam beside the column, a column leaning sideways): when nothing fits, one
    /// short notice is shown instead of the reasons of every type (Pavel 2026-12-25). The message stays on the greyed card and in the log.</summary>
    public class NotReadyException : OokException
    {
        public const string Notice = "This connection is not ready yet. Watch for updates.";
        public NotReadyException(string m = Notice) : base(m) { }
    }

    /// <summary>A reason the user can remove in the model (slope, angle in plan, gap): shown even when no type fits. Of the reasons of one
    /// kind only the one with the widest limit is told.</summary>
    public class FixableException : OokException
    {
        public readonly string Kind; public readonly double Limit;
        public FixableException(string m, string kind = null, double limit = 0) : base(m) { Kind = kind ?? m; Limit = limit; }
    }
}
