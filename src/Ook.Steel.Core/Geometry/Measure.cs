using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Geometry
{
    /// <summary>Remembers what was read from the elements while the model does not change. Every subtype analyses the same members when a
    /// command starts, so without it each member was measured dozens of times (5 s for 4 beams). Open a scope only around code that changes
    /// nothing in the model; outside a scope everything is read anew.</summary>
    public static class Measure
    {
        static Dictionary<string, object> _kept;
        static Document _doc;

        public static IDisposable Scope(Document doc)
        {
            if (_kept != null) return new End(false);
            _kept = new Dictionary<string, object>(); _doc = doc;
            return new End(true);
        }
        sealed class End : IDisposable
        {
            readonly bool _own;
            public End(bool own) { _own = own; }
            public void Dispose() { if (_own) { _kept = null; _doc = null; } }
        }

        /// <summary>The value read before in this scope, or read now. A refusal (OokException) is remembered too.</summary>
        public static T Of<T>(Element e, string what, Func<T> read)
        {
            if (_kept == null || e == null || !e.Document.Equals(_doc)) return read();
            var key = what + "|" + Ids.Value(e.Id);
            if (_kept.TryGetValue(key, out var v)) return v is OokException old ? throw new OokException(old.Message) : (T)v;
            try { var r = read(); _kept[key] = r; return r; }
            catch (OokException ex) { _kept[key] = ex; throw; }
        }

        /// <summary>The same for something read from the whole model.</summary>
        public static T Of<T>(Document doc, string what, Func<T> read)
        {
            if (_kept == null || !doc.Equals(_doc)) return read();
            if (_kept.TryGetValue(what, out var v)) return (T)v;
            var r = read(); _kept[what] = r; return r;
        }

        /// <summary>One log line per element and subject in a scope.</summary>
        public static void Note(Element e, string what, Func<string> text) => Of(e, "log " + what, () => { Log.Write(text()); return true; });

        /// <summary>Key part of a direction or point.</summary>
        public static string Key(XYZ v) => Math.Round(v.X, 6) + "," + Math.Round(v.Y, 6) + "," + Math.Round(v.Z, 6);
    }
}
