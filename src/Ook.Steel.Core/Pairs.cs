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

        /// <summary>Largest slope of a structural framing member from the vertical at which it still counts as a column.</summary>
        public const double VerticalDeg = 0.5;

        /// <summary>A structural column, or a structural framing member standing vertically (Pavel 2026-12-22: columns drawn with the beam
        /// tool). Sloped framing stays a beam. Parts of connections (vertical angle cleats) are told apart by the callers, see Parts.</summary>
        public static bool IsColumn(Element e) => IsCat(e, BuiltInCategory.OST_StructuralColumns) || IsVerticalFraming(e);
        public static bool IsBeam(Element e) => IsCat(e, BuiltInCategory.OST_StructuralFraming) && !IsVerticalFraming(e);
        public static bool IsVerticalFraming(Element e) => IsCat(e, BuiltInCategory.OST_StructuralFraming) && e.Location is LocationCurve lc && lc.Curve is Line l
            && Math.Abs((l.GetEndPoint(1) - l.GetEndPoint(0)).Normalize().Z) >= Math.Cos(VerticalDeg * Math.PI / 180) - 1e-12;
        /// <summary>Any column or beam, supported or not (architectural columns too).</summary>
        public static bool IsMember(Element e) => IsCat(e, BuiltInCategory.OST_StructuralColumns) || IsCat(e, BuiltInCategory.OST_StructuralFraming) || IsCat(e, BuiltInCategory.OST_Columns);
        /// <summary>A selection without any column and beam that meet: do two of its members come close to each other all the same (beam to beam, a beam
        /// beside a column, a curved beam)? Then a connection was meant that is not made yet.</summary>
        internal static bool Close(Document doc, IList<Element> sel)
        {
            var parts = Parts(doc); double tol = U.Ft(ReachMm);
            var m = sel.Where(e => IsMember(e) && !parts.Contains(Ids.Value(e.Id))).Take(60).Select(e => e.get_BoundingBox(null)).Where(b => b != null).ToList();
            bool Near(double a0, double a1, double b0, double b1) => a0 <= b1 + tol && b0 <= a1 + tol;
            for (int i = 0; i < m.Count; i++)
                for (int j = i + 1; j < m.Count; j++)
                    if (Near(m[i].Min.X, m[i].Max.X, m[j].Min.X, m[j].Max.X) && Near(m[i].Min.Y, m[i].Max.Y, m[j].Min.Y, m[j].Max.Y) && Near(m[i].Min.Z, m[i].Max.Z, m[j].Min.Z, m[j].Max.Z)) return true;
            return false;
        }
        /// <summary>Does the element fit a member prompt? The category of the prompt stands for the role: column or beam.</summary>
        public static bool Fits(Element e, BuiltInCategory role) =>
            role == BuiltInCategory.OST_StructuralColumns ? IsColumn(e) : role == BuiltInCategory.OST_StructuralFraming ? IsBeam(e) : IsCat(e, role);
        /// <summary>Parts of all connections. Some are framing families themselves (plates, angles): they are neither beams nor columns.</summary>
        public static HashSet<long> Parts(Document doc) => new HashSet<long>(ConnectionStore.All(doc).SelectMany(r => r.Parts.Concat(r.Copies)).Select(Ids.Value));

        /// <summary>Column + beam pairs: a beam end that lies inside a column's extent (in plan within ReachMm of its box and pointing at it,
        /// in height between its bottom and top). Each beam end goes to the nearest such column only. Order: column, beam.</summary>
        /// <summary>How far a beam end may stop short of a column and still be connected (the beam is then lengthened along
        /// its own axis; Pavel 2026-12-20). The same value for one connection and for mass placement.</summary>
        public const double ReachMm = 250;

        /// <summary>How far (feet) a member is lengthened past an end of its location line by the Start / End Extension; 0 when shortened.</summary>
        public static double Extension(Element e, int end) =>
            Math.Max(0, (e as FamilyInstance)?.get_Parameter(end == 0 ? BuiltInParameter.START_EXTENSION : BuiltInParameter.END_EXTENSION)?.AsDouble() ?? 0);

        public static List<IList<Element>> ColumnBeam(Document doc, IList<Element> sel)
        {
            var parts = Parts(doc);
            var cols = sel.Where(e => IsColumn(e) && !parts.Contains(Ids.Value(e.Id)))
                          .Select(c => (c, bb: ColumnBox(c))).Where(x => x.bb != null).ToList();
            var res = new List<IList<Element>>();
            var seen = new HashSet<string>();
            double tol = U.Ft(ReachMm), ztol = U.Ft(5);
            foreach (var b in sel.Where(e => IsBeam(e) && !parts.Contains(Ids.Value(e.Id))))
            {
                if (!(b.Location is LocationCurve lc) || !(lc.Curve is Line)) continue;
                var p0 = lc.Curve.GetEndPoint(0); var p1 = lc.Curve.GetEndPoint(1); var along = (p1 - p0).Normalize();
                p0 -= along * Extension(b, 0); p1 += along * Extension(b, 1);
                foreach (var (end, other) in new[] { (p0, p1), (p1, p0) })
                {
                    var near = new List<(Element c, BoundingBoxXYZ bb, double d)>();
                    // a beam lying on a column top (caps): its underside within ReachMm above the column (or the column end inside the beam)
                    bool OnTop(XYZ q) => cols.Any(x => InPlan(x.bb, q, tol) && Above(b, q, x.bb));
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
                        // the location line may run above or below the beam itself (z justification, z offset)
                        if ((end.Z < bb.Min.Z - ztol || end.Z > bb.Max.Z + ztol) && !OnTop(end) && !Beside(b, end, bb)) continue;
                        var mid = (bb.Min + bb.Max) / 2;
                        double d = Math.Sqrt((end.X - mid.X) * (end.X - mid.X) + (end.Y - mid.Y) * (end.Y - mid.Y));
                        near.Add((c, bb, d));
                    }
                    if (near.Count == 0) continue;
                    var best = Storey(b, end, near);
                    if (seen.Add(Key(best.Id, b.Id))) res.Add(new List<Element> { best, b });
                }
            }
            // beams that run on over a column top
            foreach (var b in sel.Where(e => IsBeam(e) && !parts.Contains(Ids.Value(e.Id))))
            {
                if (!(b.Location is LocationCurve lc) || !(lc.Curve is Line l)) continue;
                XYZ p0 = l.GetEndPoint(0), p1 = l.GetEndPoint(1), d = new XYZ(p1.X - p0.X, p1.Y - p0.Y, 0); double len = d.GetLength();
                if (len < U.Ft(100)) continue;
                foreach (var (c, bb) in cols)
                {
                    var mid = (bb.Min + bb.Max) / 2; double t = ((mid.X - p0.X) * d.X + (mid.Y - p0.Y) * d.Y) / len / len;
                    if (t <= 0 || t >= 1) continue;
                    var q = p0 + (p1 - p0) * t;
                    if (InPlan(bb, q, 0) && Above(b, q, bb) && seen.Add(Key(c.Id, b.Id))) res.Add(new List<Element> { c, b });
                }
            }
            return res;
        }

        /// <summary>The nearest column in plan. Columns drawn storey by storey stand on each other and are equally near: the beam goes to the one that
        /// holds more of its depth, at a tie to the lower one (Pavel 2026-12-24).</summary>
        static Element Storey(Element beam, XYZ end, List<(Element c, BoundingBoxXYZ bb, double d)> near)
        {
            var first = near.OrderBy(x => x.d).First(); double slack = U.Ft(100);
            bool Stacked(BoundingBoxXYZ a, BoundingBoxXYZ b) => a.Min.X < b.Max.X && b.Min.X < a.Max.X && a.Min.Y < b.Max.Y && b.Min.Y < a.Max.Y && (a.Max.Z <= b.Min.Z + slack || b.Max.Z <= a.Min.Z + slack);
            var pile = near.Where(x => x.c == first.c || Stacked(x.bb, first.bb)).ToList();
            if (pile.Count == 1 || !Depth(beam, out double lo, out double hi, out double k)) return first.c;
            double z0 = end.Z + lo / k, z1 = end.Z + hi / k;
            double Holds(BoundingBoxXYZ bb) => Math.Round(U.Mm(Math.Max(0, Math.Min(z1, bb.Max.Z) - Math.Max(z0, bb.Min.Z))));
            return pile.OrderByDescending(x => Holds(x.bb)).ThenBy(x => x.bb.Min.Z).First().c;
        }

        static bool InPlan(BoundingBoxXYZ bb, XYZ q, double tol) => q.X >= bb.Min.X - tol && q.X <= bb.Max.X + tol && q.Y >= bb.Min.Y - tol && q.Y <= bb.Max.Y + tol;
        /// <summary>Is the column top (box bb) just under or inside the beam at point q of its line? The subtype checks it exactly.</summary>
        static bool Above(Element beam, XYZ q, BoundingBoxXYZ bb)
        {
            if (!Depth(beam, out double lo, out double hi, out double k)) return false;
            double slack = U.Ft(100) + (bb.Max.X - bb.Min.X + bb.Max.Y - bb.Min.Y) / 2 * Math.Sqrt(Math.Max(0, 1 - k * k)) / k;
            return bb.Max.Z >= q.Z + lo / k - U.Ft(ReachMm) - slack && bb.Max.Z <= q.Z + hi / k + slack;
        }
        /// <summary>Does the beam itself, at point q of its line, lie within the height of the column?</summary>
        static bool Beside(Element beam, XYZ q, BoundingBoxXYZ bb) =>
            Depth(beam, out double lo, out double hi, out double k) && q.Z + hi / k <= bb.Max.Z + U.Ft(ReachMm) && q.Z + lo / k >= bb.Min.Z - U.Ft(5);

        /// <summary>The beam below and above its location line, square to it (feet); k: cosine of its slope.</summary>
        static bool Depth(Element beam, out double lo, out double hi, out double k)
        {
            lo = double.MaxValue; hi = double.MinValue; k = 1;
            if (!(beam.Location is LocationCurve lc) || !(lc.Curve is Line l) || !(beam is FamilyInstance fi)) return false;
            var up = XYZ.BasisZ; var dir = l.Direction; var n = (up - dir * dir.DotProduct(up));
            if (n.GetLength() < 0.5) return false;
            n = n.Normalize();
            foreach (var so in Geometry.GeoUtil.Solids(fi)) foreach (Edge e in so.Edges) foreach (var v in e.Tessellate()) { double y = (v - l.GetEndPoint(0)).DotProduct(n); lo = Math.Min(lo, y); hi = Math.Max(hi, y); }
            if (lo > hi) return false;
            k = n.Z; return true;
        }

        /// <summary>Extents of a column. A vertical framing member may be cut back by a join at its end: its location line counts too.</summary>
        static BoundingBoxXYZ ColumnBox(Element c)
        {
            var bb = c.get_BoundingBox(null);
            if (bb == null || !IsVerticalFraming(c)) return bb;
            var l = ((LocationCurve)c.Location).Curve; double z0 = l.GetEndPoint(0).Z, z1 = l.GetEndPoint(1).Z;
            return new BoundingBoxXYZ { Min = new XYZ(bb.Min.X, bb.Min.Y, Math.Min(bb.Min.Z, Math.Min(z0, z1))), Max = new XYZ(bb.Max.X, bb.Max.Y, Math.Max(bb.Max.Z, Math.Max(z0, z1))) };
        }

        public static string Key(ElementId a, ElementId b) => Ids.Value(a) + "|" + Ids.Value(b);

        /// <summary>Member sets that already carry an Ook connection (same members, any subtype).</summary>
        public static HashSet<string> Connected(Document doc) => Geometry.Measure.Of(doc, "connected", () => ConnectedNow(doc));
        static HashSet<string> ConnectedNow(Document doc)
        {
            var set = new HashSet<string>();
            foreach (var r in ConnectionStore.All(doc))
                for (int i = 1; i < r.Members.Count; i++) set.Add(Key(r.Members[0], r.Members[i])); // two-sided: both beams
            return set;
        }

        /// <summary>Short place name for reports: "Column 123456 · Beam 234567".</summary>
        public static string Where(IList<Element> m) =>
            string.Join(" · ", m.Select(e => Lang.T(IsColumn(e) ? "Column" : "Beam") + " " + Ids.Value(e.Id)));
    }
}
