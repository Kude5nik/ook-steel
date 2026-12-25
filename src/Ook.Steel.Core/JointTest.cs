using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>Developer command "JointTest" (Pavel 2026-12-25: the haunch flange had no weld to its web): plates, angles and members of every connection that
    /// lie on each other with neither a weld nor a bolt that touches both. Only reads the model. Equal findings of a type are one line of the log.</summary>
    public static class JointTest
    {
        const double Gap = 0.6, MinArea = 200;   // mm, mm²

        sealed class Part { public Element E; public string Name; public BoundingBoxXYZ Box; public List<PlanarFace> Flat; public List<Face> All; }

        public static void Run(UIApplication ui, string arg)
        {
            var doc = ui.ActiveUIDocument.Document; var recs = ConnectionStore.All(doc); var found = new Dictionary<string, (int n, string first)>(); int pairs = 0, no = 0; var watch = System.Diagnostics.Stopwatch.StartNew();
            var only = string.IsNullOrWhiteSpace(arg) ? null : new HashSet<string>(arg.Trim().Split(','));
            foreach (var r in recs)
            {
                string code = Registry.Code(r.Kind) ?? r.Kind; if (only != null && !only.Contains(code)) continue;
                try
                {
                    var open = Open(doc, r, out int all); pairs += all; no += open.Count;
                    foreach (var o in open) found[code + ": " + o.key] = found.TryGetValue(code + ": " + o.key, out var was) ? (was.n + 1, was.first) : (1, o.what);
                }
                catch (Exception ex) { Log.Write($"JOINT {code}: {ex.Message}"); }
            }
            foreach (var kv in found.OrderBy(k => k.Key, StringComparer.Ordinal)) Log.Write($"JOINT no weld or bolt, {kv.Key}: {kv.Value.n} times, first {kv.Value.first}");
            Log.Write($"JOINT done: {recs.Count} connections, {pairs} contacts, {no} without a weld or bolt, {watch.Elapsed.TotalSeconds:0} s");
        }

        /// <summary>Contacts of one connection without a weld or bolt; all: how many contacts there are.</summary>
        public static List<(string key, string what)> Open(Document doc, ConnectionRecord r, out int all)
        {
            var res = new List<(string, string)>(); all = 0;
            var els = r.Parts.Where(id => !r.Members.Contains(id)).Select(doc.GetElement).OfType<FamilyInstance>().ToList();
            bool Join(Element e) => Probe.IsBolt(e) || Probe.IsWeld(e) || Probe.IsRing(e);
            var joins = els.Where(Join).Select(e => (bolt: Probe.IsBolt(e), box: e.get_BoundingBox(null), pts: Probe.IsBolt(e) ? null : Points(e))).Where(j => j.box != null).ToList();
            var parts = els.Where(e => !Join(e)).Select(e => Read(e, e.get_Parameter(ShopParams.RoleGuid)?.AsString() ?? "part"))
                .Concat(r.Members.Select((id, i) => doc.GetElement(id) is Element m ? Read(m, i == 0 ? "column" : "beam") : null)).Where(p => p != null).ToList();
            for (int i = 0; i < parts.Count; i++)
                for (int j = i + 1; j < parts.Count; j++)
                {
                    var a = parts[i]; var b = parts[j]; if (r.Members.Contains(a.E.Id) && r.Members.Contains(b.E.Id) || !Near(a.Box, b.Box, Gap)) continue;
                    double area = Contact(a, b); if (area < MinArea) continue;
                    all++;
                    if (joins.Any(q => q.bolt ? Near(q.box, a.Box, 1) && Near(q.box, b.Box, 1) : Touches(q.pts, a) && Touches(q.pts, b))) continue;
                    res.Add((string.Join(" + ", new[] { a.Name, b.Name }.OrderBy(x => x, StringComparer.Ordinal)), $"{Ids.Value(a.E.Id)} and {Ids.Value(b.E.Id)}, {area:0} mm²"));
                }
            return res;
        }

        static Part Read(Element e, string name)
        {
            var box = e.get_BoundingBox(null); if (box == null) return null;
            var all = GeoUtil.Solids(e).SelectMany(s => s.Faces.Cast<Face>()).ToList();
            return new Part { E = e, Name = name, Box = box, All = all, Flat = all.OfType<PlanarFace>().ToList() };
        }

        static bool Near(BoundingBoxXYZ a, BoundingBoxXYZ b, double mm)
        {
            double g = U.Ft(mm); return a.Min.X < b.Max.X + g && b.Min.X < a.Max.X + g && a.Min.Y < b.Max.Y + g && b.Min.Y < a.Max.Y + g && a.Min.Z < b.Max.Z + g && b.Min.Z < a.Max.Z + g;
        }

        /// <summary>Area on which flat faces of a and b lie on each other, mm², from a grid of points.</summary>
        static double Contact(Part a, Part b)
        {
            double sum = 0;
            foreach (var f in a.Flat)
                foreach (var g in b.Flat)
                {
                    if (f.FaceNormal.DotProduct(g.FaceNormal) > -0.9999 || Math.Abs((g.Origin - f.Origin).DotProduct(f.FaceNormal)) > U.Ft(Gap)) continue;
                    var (small, big) = f.Area < g.Area ? (f, g) : (g, f); var uv = small.GetBoundingBox(); const int N = 24; int hit = 0;
                    double du = (uv.Max.U - uv.Min.U) / N, dv = (uv.Max.V - uv.Min.V) / N;
                    for (int i = 0; i < N; i++)
                        for (int j = 0; j < N; j++)
                        {
                            var q = new UV(uv.Min.U + (i + 0.5) * du, uv.Min.V + (j + 0.5) * dv);
                            if (small.IsInside(q) && big.Project(small.Evaluate(q)) is IntersectionResult r && r.Distance < U.Ft(Gap) + 1e-6) hit++;
                        }
                    sum += hit * du * dv * 304.8 * 304.8;
                }
            return sum;
        }

        /// <summary>Points on every edge of a weld, between its ends. A part is welded when most points of one edge lie on it: a weld that only passes the end
        /// of a plate does not count.</summary>
        static List<List<XYZ>> Points(Element weld) => GeoUtil.Solids(weld).SelectMany(s => s.Edges.Cast<Edge>()).Select(e => e.AsCurve()).Where(c => c.Length > U.Ft(15)).Select(c => new[] { 0.1, 0.3, 0.5, 0.7, 0.9 }.Select(t => c.Evaluate(t, true)).ToList()).ToList();

        static bool Touches(List<List<XYZ>> edges, Part p) => edges.Any(e => e.Count(x => p.All.Any(f => f.Project(x) is IntersectionResult r && r.Distance < U.Ft(1.5))) >= 3);
    }
}
