using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>Finds member sets for mass placement in a box selection.</summary>
    public static class Pairs
    {
        static bool IsCat(Element e, BuiltInCategory c) => e?.Category != null && Ids.Value(e.Category.Id) == (long)c;

        /// <summary>Column + beam pairs: a beam end that lies inside a column's extent (in plan within ReachMm of its box and pointing at it,
        /// in height between its bottom and top). Each beam end goes to the nearest such column only. Order: column, beam.</summary>
        /// <summary>How far a beam end may stop short of a column and still be connected (the beam is then lengthened along
        /// its own axis; Pavel 2026-12-20). The same value for one connection and for mass placement.</summary>
        public const double ReachMm = 250;

        public static List<IList<Element>> ColumnBeam(Document doc, IList<Element> sel)
        {
            var cols = sel.Where(e => IsCat(e, BuiltInCategory.OST_StructuralColumns))
                          .Select(c => (c, bb: c.get_BoundingBox(null))).Where(x => x.bb != null).ToList();
            var res = new List<IList<Element>>();
            var seen = new HashSet<string>();
            double tol = U.Ft(ReachMm), ztol = U.Ft(5);
            // parts of connections that are framing families themselves (angles) are not beams
            var parts = new HashSet<long>(ConnectionStore.All(doc).SelectMany(r => r.Parts).Select(Ids.Value));
            foreach (var b in sel.Where(e => IsCat(e, BuiltInCategory.OST_StructuralFraming) && !parts.Contains(Ids.Value(e.Id))))
            {
                if (!(b.Location is LocationCurve lc) || !(lc.Curve is Line)) continue;
                var p0 = lc.Curve.GetEndPoint(0); var p1 = lc.Curve.GetEndPoint(1);
                foreach (var (end, other) in new[] { (p0, p1), (p1, p0) })
                {
                    Element best = null; double bestD = double.MaxValue;
                    var dir = new XYZ(end.X - other.X, end.Y - other.Y, 0);
                    dir = dir.GetLength() > 1e-9 ? dir.Normalize() : XYZ.Zero;
                    foreach (var (c, bb) in cols)
                    {
                        if (end.X < bb.Min.X - tol || end.X > bb.Max.X + tol || end.Y < bb.Min.Y - tol || end.Y > bb.Max.Y + tol) continue;
                        // an end short of the column must point at it: the beam line, run on, enters the column box in plan
                        bool inside = end.X >= bb.Min.X && end.X <= bb.Max.X && end.Y >= bb.Min.Y && end.Y <= bb.Max.Y;
                        if (!inside)
                        {
                            bool hits = false;
                            for (double t = 0; t <= tol + 1e-9 && !hits; t += U.Ft(10))
                            {
                                var q = end + dir * t;
                                hits = q.X >= bb.Min.X && q.X <= bb.Max.X && q.Y >= bb.Min.Y && q.Y <= bb.Max.Y;
                            }
                            if (!hits) continue;
                        }
                        if (end.Z < bb.Min.Z - ztol || end.Z > bb.Max.Z + ztol) continue;
                        var mid = (bb.Min + bb.Max) / 2;
                        double d = Math.Sqrt((end.X - mid.X) * (end.X - mid.X) + (end.Y - mid.Y) * (end.Y - mid.Y));
                        if (d < bestD) { bestD = d; best = c; }
                    }
                    if (best == null) continue;
                    if (seen.Add(Key(best.Id, b.Id))) res.Add(new List<Element> { best, b });
                }
            }
            return res;
        }

        public static string Key(ElementId a, ElementId b) => Ids.Value(a) + "|" + Ids.Value(b);

        /// <summary>Member sets that already carry an Ook connection (same members, any subtype).</summary>
        public static HashSet<string> Connected(Document doc)
        {
            var set = new HashSet<string>();
            foreach (var r in ConnectionStore.All(doc))
                for (int i = 1; i < r.Members.Count; i++) set.Add(Key(r.Members[0], r.Members[i])); // two-sided: both beams
            return set;
        }

        /// <summary>Short place name for reports: "Column 123456 · Beam 234567".</summary>
        public static string Where(IList<Element> m) =>
            string.Join(" · ", m.Select(e => Lang.T(IsCat(e, BuiltInCategory.OST_StructuralColumns) ? "Column" : "Beam") + " " + Ids.Value(e.Id)));
    }
}
