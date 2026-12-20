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

        /// <summary>Column + beam pairs: a beam end that lies inside a column's extent (in plan within 300 mm of its box,
        /// in height between its bottom and top). Each beam end goes to the nearest such column only. Order: column, beam.</summary>
        public static List<IList<Element>> ColumnBeam(Document doc, IList<Element> sel)
        {
            var cols = sel.Where(e => IsCat(e, BuiltInCategory.OST_StructuralColumns))
                          .Select(c => (c, bb: c.get_BoundingBox(null))).Where(x => x.bb != null).ToList();
            var res = new List<IList<Element>>();
            var seen = new HashSet<string>();
            double tol = U.Ft(300), ztol = U.Ft(5);
            foreach (var b in sel.Where(e => IsCat(e, BuiltInCategory.OST_StructuralFraming)))
            {
                if (!(b.Location is LocationCurve lc) || !(lc.Curve is Line)) continue;
                foreach (var end in new[] { lc.Curve.GetEndPoint(0), lc.Curve.GetEndPoint(1) })
                {
                    Element best = null; double bestD = double.MaxValue;
                    foreach (var (c, bb) in cols)
                    {
                        if (end.X < bb.Min.X - tol || end.X > bb.Max.X + tol || end.Y < bb.Min.Y - tol || end.Y > bb.Max.Y + tol) continue;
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
                if (r.Members.Count >= 2) set.Add(Key(r.Members[0], r.Members[1]));
            return set;
        }

        /// <summary>Short place name for reports: "Column 123456 · Beam 234567".</summary>
        public static string Where(IList<Element> m) =>
            string.Join(" · ", m.Select(e => Lang.T(IsCat(e, BuiltInCategory.OST_StructuralColumns) ? "Column" : "Beam") + " " + Ids.Value(e.Id)));
    }
}
