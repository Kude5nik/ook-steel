using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>A plane that carries a cap plate, with the beam on it. Positions: s = horizontal distance from the column axis, out along the
    /// beam; r = across, from the column centre along CapCtx.R; u = along the plate from the column axis.</summary>
    public class CapSide
    {
        public BeamColumnCtx C;          // null for a horizontal cap without a beam on it
        public XYZ A, Ah, Vb, R;         // out along the beam, the same made square to the column axis, up from the plate, across
        public double M, K = 1;          // rise per unit of s, cosine of the slope
        public XYZ B0;                   // plane of the beam underside (T6: of the plate top) on the column axis
        public double Z0;                // its height, mm along the column axis from the axis point
        public double EndS;              // beam end: distance from the column axis (negative: past the axis); NaN: the beam goes on past the column
        public double EndA;              // beam end measured along A from B0
        public double WebR, FlLo, FlHi;  // beam web centre and flange edges across
        public XYZ P(double u, double r, double n) => B0 + A * U.Ft(u) + R * U.Ft(r) + Vb * U.Ft(n);
        /// <summary>u of the vertical line at s where it meets the plane t below the beam underside.</summary>
        public double Us(double s, double t) => s / K - t * M;
        public double SlopeDeg => Math.Atan(M) * 180 / Math.PI;
        public bool Flat => Math.Abs(M) < 1e-4;
    }

    /// <summary>Column seen from its top: axes, section, and the beams that lie on it.</summary>
    public class CapCtx
    {
        public BeamColumnCtx C;                    // first beam (bolt sizes, column data)
        public XYZ Up, X, R, Cx;                   // column axis; along the beams; across; a point on the axis through the column centre
        public double WebT;                        // thickness of one web (a column of two channels has two side by side)
        public double CD, CW, Tf, Tw, Rr, CornerR; // column depth along X, width across, flange / wall and web thickness, root radius, tube corner radius
        public double Top;                         // present column top, mm from Cx along Up
        public readonly List<CapSide> S = new List<CapSide>();
        public Element Beam2;
        public bool Tube => C.Box || C.Round;
        /// <summary>Two beams that lie in one line over the column.</summary>
        public bool Straight => S.Count == 2 && Math.Abs(S[0].M + S[1].M) < 1e-3 && Math.Abs(S[0].Z0 - S[1].Z0) < 0.5;
        /// <summary>The same with a slope: their ends, and the end plates between them, stand square to the beams.</summary>
        public bool InLine => Straight && !S[0].Flat;
        /// <summary>Beams in one sloped line, seen along that line: the joint between them is that of two level beams.</summary>
        public CapCtx AlongLine()
        {
            if (!InLine) return this;
            var a = S[0]; var t = new CapCtx { C = C, Up = a.Vb, X = a.A, R = R, Cx = a.B0, WebT = WebT, CD = CD, CW = CW, Tf = Tf, Tw = Tw, Rr = Rr, CornerR = CornerR, Top = Top, Beam2 = Beam2 };
            foreach (var s in S) t.S.Add(new CapSide { C = s.C, A = s.A, Ah = s.A, Vb = a.Vb, R = s.R, B0 = a.B0, EndS = s.EndA, EndA = s.EndA, WebR = s.WebR, FlLo = s.FlLo, FlHi = s.FlHi });
            return t;
        }
        /// <summary>The beam runs across the web of an I column (Pavel 2026-12-24): CD is then the flange width, CW the depth, and the web stands across under the beam axis.</summary>
        public bool Cross => C.Over && !Tube && !C.ToFlange;

        /// <summary>Column axes for a cap plate. x: direction of the plate length (an I-column is always read along its web).</summary>
        public static CapCtx Of(BeamColumnCtx c)
        {
            var t = new CapCtx { C = c, Up = c.Up };
            if (c.Round) { t.X = c.N; t.Cx = c.ColAxisPt; t.CD = t.CW = 2 * c.ColRadius; t.Tf = t.Tw = t.WebT = c.ColFaceTf; }
            else
            {
                var s = c.Col;
                t.X = c.Box || c.ToFlange || c.Over ? c.N : s.D;
                bool d = GeoUtil.Parallel(t.X, s.D, 0.99);
                t.CD = U.Mm(d ? s.H : s.B); t.CW = U.Mm(d ? s.B : s.H);
                t.Cx = s.Origin + s.D * ((s.DMin + s.DMax) / 2) + s.W * (c.Box ? (s.WMin + s.WMax) / 2 : s.WebCenter);
                t.Tf = U.Mm(!c.Box ? Math.Max(s.TfMax, s.TfMin) : d ? s.WallD : s.WallW); t.Tw = U.Mm(!c.Box ? s.Tw : d ? s.WallW : s.WallD);
                t.WebT = c.Box ? t.Tw : U.Mm(s.WebOne);
                t.Rr = U.Mm(s.R); t.CornerR = U.Mm(s.CornerR);
            }
            t.R = t.Up.CrossProduct(t.X).Normalize();
            t.Cx += t.Up * (c.ColAxisPt - t.Cx).DotProduct(t.Up);
            t.Top = ColumnTop.Height(c, t.Up, t.Cx);
            return t;
        }

        /// <summary>A plane square to the column axis at height z.</summary>
        public CapSide Level(double z) => new CapSide { A = X, Ah = X, Vb = Up, R = R, B0 = Cx + Up * U.Ft(z), Z0 = z, EndS = double.NaN };

        /// <summary>The plane of a beam flange (y = its height on the beam line, square to the beam) on the column axis.</summary>
        public CapSide Plane(BeamColumnCtx c, double y)
        {
            var A = -c.O; double k = A.DotProduct(c.Oh * -1), m = A.DotProduct(Up) / k;
            var ah = X.DotProduct(-c.Oh) > 0 ? X : -X;
            var s = new CapSide { C = c, A = A, Ah = ah, Vb = c.V, R = R, M = m, K = k };
            double sEnd = U.Mm((c.EndPt - Cx).DotProduct(ah));
            var pax = c.EndPt - A * U.Ft(sEnd / k);                     // beam line over the column axis
            s.Z0 = U.Mm((pax - Cx).DotProduct(Up)) + y / k;
            s.B0 = Cx + Up * U.Ft(s.Z0);
            s.EndS = c.End < 0 ? double.NaN : sEnd; s.EndA = U.Mm((c.EndPt - s.B0).DotProduct(A));
            double r0 = U.Mm((pax - Cx).DotProduct(R));
            s.WebR = r0 + U.Mm(c.Bm.WebCenter) * Math.Sign(c.Bm.W.DotProduct(R));
            s.FlLo = r0 - U.Mm(c.Bm.Outer(-R)); s.FlHi = r0 + U.Mm(c.Bm.Outer(R));
            return s;
        }
    }

    /// <summary>Parts shared by every joint with a cap plate (T1–T6 and "Cap plate on the column top" of the side joints).</summary>
    internal static class CapParts
    {
        public static double Thick(double min) => BeamColumnAnalysis.Thicknesses.Where(t => t >= min - 1e-9).DefaultIfEmpty(BeamColumnAnalysis.Thicknesses.Last()).First();
        public static List<string> ThicknessOptions => BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();

        /// <summary>Beam over the column top: which end lies there (End = −1: the beam goes on past the column on both sides).</summary>
        public static BeamColumnCtx ReadOver(Document doc, Element col, Element beam, bool channel = false, bool cross = false)
        {
            var c = BeamColumnAnalysis.ReadMembers(col, beam, channel, out var line); c.Over = true;
            var e0 = line.GetEndPoint(0); var e1 = line.GetEndPoint(1);
            var dir = (e1 - e0).Normalize();
            var h = dir - c.Up * dir.DotProduct(c.Up);
            if (h.GetLength() < 0.7) throw new FixableException("Beam slope is more than 45°.", "slope", 45);
            h = h.Normalize();
            double s0 = U.Mm((e0 - c.ColAxisPt).DotProduct(h)), s1 = U.Mm((e1 - c.ColAxisPt).DotProduct(h));
            c.End = Math.Abs(s0) <= Math.Abs(s1) ? 0 : 1;
            c.EndPt = c.End == 0 ? e0 : e1;
            c.O = c.End == 0 ? -dir : dir;
            BeamColumnAnalysis.ReadFace(c, c.EndPt);
            BeamColumnAnalysis.ReadBeam(doc, c);
            if (!c.ToFlange && !cross) throw new OokException("The beam lies across the column web: this cap plate joint needs the beam in the plane of the column web (T1, T2 and T3 also take it across).");
            if (c.SkewDeg > 0.5) throw new FixableException($"Beam at {U.F(c.SkewDeg)}° in plan: only beams square to the column face.", "skew", 0.5);
            var t = CapCtx.Of(c);
            var s = t.Plane(c, c.yBot);
            double half = t.CD / 2, top = s.Z0 + c.hb / s.K + half * Math.Abs(s.M);
            if (s.EndS < -(half + 150)) c.End = -1;
            else if (s.EndS > half + Pairs.ReachMm)
            {
                Log.Write($"Beam {Ids.Value(beam.Id)}: ends at {U.F(s0)} and {U.F(s1)} mm from the axis of column {Ids.Value(col.Id)}, along the face {U.F(s.EndS)}");
                throw new OokException("The beam does not reach the column.");
            }
            if (Math.Abs(s.WebR) > t.CW / 4) throw new OokException($"The beam web is {U.F(Math.Abs(s.WebR))} mm off the column axis.");
            if (t.Top > top + 100) throw new OokException("The column runs on above the beam: a cap plate needs the column to end under the beam.");
            if (t.Top + ColumnTop.CutBack(c) < s.Z0 - Pairs.ReachMm - 60) throw new FixableException($"The column ends {U.F(s.Z0 - t.Top)} mm below the beam: more than {U.F(Pairs.ReachMm)} mm, lengthen it first.");
            return c;
        }

        /// <summary>The other beam that ends on the column from the opposite side, or null.</summary>
        public static Element Opposite(Document doc, CapCtx t, bool channel = false, bool cross = false)
        {
            var bb = t.C.Column.get_BoundingBox(null); if (bb == null) return null;
            var pad = new XYZ(1, 1, 1) * U.Ft(Pairs.ReachMm + 50) + XYZ.BasisZ * U.Ft(500);
            var parts = Pairs.Parts(doc); var s1 = t.S[0];
            foreach (var b in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType()
                .WherePasses(new BoundingBoxIntersectsFilter(new Outline(bb.Min - pad, bb.Max + pad))))
            {
                if (b.Id == t.C.Beam.Id || b.Id == t.C.Column.Id || !Pairs.IsBeam(b) || parts.Contains(Ids.Value(b.Id))) continue;
                try
                {
                    var c = ReadOver(doc, t.C.Column, b, channel, cross);
                    if (c.End < 0 || c.Oh.DotProduct(t.C.Oh) > -0.99) continue;
                    var s = t.Plane(c, c.yBot);
                    if (Math.Abs(s.WebR - s1.WebR) < 50 && Math.Abs(s.Z0 - s1.Z0) < 300) return b;
                }
                catch (OokException) { }
            }
            return null;
        }

        // ---------------- checks ----------------
        /// <summary>Slope of a beam on a cap plate (Pavel 2026-12-22: up to 30° normal, above it only warned).</summary>
        public static void Slope(List<Check> L, double deg)
        {
            deg = Math.Abs(deg);
            if (deg > 15 + 1e-6) L.Add(new Check(Severity.Warning, $"Beam slope {U.F(deg)}° > 15°: the beam tends to slide on the plate, the bolts work in shear: check them by calculation or add a stop"));
            if (deg > 30 + 1e-6) L.Add(new Check(Severity.Warning, $"Beam slope {U.F(deg)}° > 30°: fillet welds need 60…120° between the faces (EN 1993-1-8 4.3.2.1): bevel the edges and use butt welds"));
        }

        /// <summary>Change of the column length (mm, + longer): at most Pairs.ReachMm longer.</summary>
        public static void ColumnLength(List<Check> L, BeamColumnCtx c, double change)
        {
            if (ColumnTop.OwnPlate(c)) L.Add(new Check(Severity.Warning, "The column family has a head plate of its own: switch it off in the column properties, or two plates lie on each other"));
            double longer = Math.Max(0, change - (c.Over && change > 0 ? ColumnTop.CutBack(c) : 0)); // what Revit has cut off does not count
            L.Add(Check.Rule(longer <= Pairs.ReachMm + 1e-6, Severity.Error, $"Column lengthened by {U.F(longer)} ≤ {U.F(Pairs.ReachMm)}"));
            if (Math.Abs(change) > 1) L.Add(new Check(Severity.Info, change > 0 ? $"The column is lengthened along its axis by {U.F(change)} mm" : $"The column is shortened by {U.F(-change)} mm"));
        }

        public static void ColumnWeld(List<Check> L, CapCtx t, double kf, double tc) =>
            Detailing.FilletWeld(L, "Column to cap plate weld", kf, tc, Math.Min(t.Tf, t.WebT), t.C.Round ? Math.PI * t.CD : t.C.Box ? Math.Min(t.CD, t.CW) - 2 * t.CornerR : (t.CW - t.Tw) / 2 - Math.Max(t.Rr, kf));

        // ---------------- parts ----------------
        /// <summary>Plate tc thick with its top in the plane of the side, u0..u1 along, r0..r1 across.</summary>
        public static FamilyInstance Cap(Document doc, CapSide s, double u0, double u1, double r0, double r1, double tc, ConnectionRecord rec, double nTop = 0)
        {
            var f = new LocalFrame { O = s.P(u0, r0, nTop), U = s.A, V = s.R, N = -s.Vb };
            var pl = Place.Plate(doc, null, f, u1 - u0, r1 - r0, tc, f.P((u1 - u0) / 2, (r1 - r0) / 2, 0)).As(PartRole.Cap);
            rec.Parts.Add(pl.Id);
            doc.Regenerate();
            return pl;
        }

        public static void Weld(Document doc, Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double len, int leg, bool site, ConnectionRecord rec, List<string> notes)
        {
            if (len < 10) return;
            try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, len, leg, site).Id); }
            catch (Exception ex) { Log.Write("Cap weld: " + ex.Message); notes.Add(ex.Message); }
        }

        /// <summary>Fillet welds of the column to the underside of a cap plate (t below the plane of the side), for the part of the column
        /// between s = lo and hi. outer: weld the outer face at +CD/2 (false: the plate ends flush there). gusset: half width of a gap at
        /// r = gr in the outer welds (a gusset stands there); rib: half width of a gap at s = 0 in the web weld (cap ribs).
        /// inside: the plate ends flush with the column all round, only the welds between the flanges.
        /// On a slope the walls lean toward the plate on one side: the weld there starts leg·tan further out.</summary>
        public static void ColumnWelds(Document doc, CapCtx t, CapSide s, double tc, Element cap, double lo, double hi, int kf, bool site, ConnectionRecord rec, List<string> notes,
            bool outer = true, double gr = 0, double gusset = 0, double rib = 0, bool inside = false)
        {
            var n = -s.Vb; double lean = kf * Math.Abs(s.M), hd = t.CD / 2, hw = t.CW / 2;
            XYZ Q(double x, double r) => s.P(s.Us(x, tc), r, -tc);
            // weld across the beam on the face at x, triangle toward sg (±A), between r1 and r2
            void Across(double x, int sg, double r1, double r2, bool gap)
            {
                var o = s.A * sg * U.Ft(sg * s.M < 0 ? lean : 0);
                if (gap && gusset > 0) { Weld(doc, cap, Q(x, r1) + o, s.R, n, s.A * sg, gr - gusset - r1, kf, site, rec, notes); Weld(doc, cap, Q(x, gr + gusset) + o, s.R, n, s.A * sg, r2 - gr - gusset, kf, site, rec, notes); }
                else Weld(doc, cap, Q(x, r1) + o, s.R, n, s.A * sg, r2 - r1, kf, site, rec, notes);
            }
            void Along(double r, int sg, double x1, double x2)
            {
                x1 = Math.Max(x1, lo); x2 = Math.Min(x2, hi);
                if (x2 > x1) Weld(doc, cap, Q(x1, r), s.A, n, s.R * sg, (x2 - x1) / s.K, kf, site, rec, notes);
            }
            if (t.C.Round)
            {
                double R = t.CD / 2, g = gusset > 0 ? Math.Asin(Math.Min(0.9, (gusset + Math.Abs(gr)) / R)) : 0;
                if (s.Flat && lo <= -hd + 1 && hi >= hd - 1)
                {
                    if (g == 0) BeamColumnAnalysis.TubeWeldArc(doc, t.C, cap, Q(0, 0), n, -Math.PI, Math.PI, kf, site, rec);
                    else { BeamColumnAnalysis.TubeWeldArc(doc, t.C, cap, Q(0, 0), n, g, Math.PI - g, kf, site, rec); BeamColumnAnalysis.TubeWeldArc(doc, t.C, cap, Q(0, 0), n, g - Math.PI, -g, kf, site, rec); }
                    return;
                }
                // sloped: the tube is cut to an ellipse, straight segments tangent to it
                int ns = 4 * Math.Max(3, (int)Math.Ceiling(2 * Math.PI * R / 30 / 4)); double df = 2 * Math.PI / ns, rv = R / Math.Cos(df / 2);
                for (int i = 0; i < ns; i++)
                {
                    double f1 = i * df, f2 = f1 + df, fm = f1 + df / 2, xm = R * Math.Cos(fm);
                    if (xm < lo || xm > hi || (g > 0 && Math.Abs(R * Math.Sin(fm) - gr) < gusset + R * df / 2)) continue;
                    var a = Q(rv * Math.Cos(f1), rv * Math.Sin(f1)); var b = Q(rv * Math.Cos(f2), rv * Math.Sin(f2));
                    var d = (b - a).Normalize(); var side = n.CrossProduct(d).Normalize();
                    if (side.DotProduct(s.Ah * Math.Cos(fm) + s.R * Math.Sin(fm)) < 0) side = -side;
                    double off = side.DotProduct(s.A) * s.M < 0 ? kf * Math.Abs(s.M * side.DotProduct(s.A)) : 0;
                    Weld(doc, cap, a + side * U.Ft(off + 0.05), d, n, side, U.Mm((b - a).GetLength()), kf, site, rec, notes);
                }
                return;
            }
            // tapered column flanges: thinner at the tips, the welds inside them run along the slope
            double taper = BuiltUp.ColTaper(t.C), root = BuiltUp.ColRootMore(t.C), midW = taper > 0 ? t.C.Col.Pair.Mid : 0;
            double Tf(double fromWeb) => t.Tf - taper * (Math.Abs(fromWeb) - midW);
            void Inside(XYZ a, XYZ b, XYZ side, XYZ o)
            {
                var (dir, sd, len) = BuiltUp.Along(a, b, side); Weld(doc, cap, a + o, dir, n, sd, len, kf, site, rec, notes);
            }
            if (t.Cross)
            {
                // flanges parallel to the beam, the web across it under the beam axis
                double rt = Math.Max(t.Rr, kf + 1), inner = hw - t.Tf;
                foreach (int e in new[] { -1, 1 })
                {
                    if (!inside) Along(e * hw, e, -hd, hd);
                    foreach (var (a, b) in new[] { (-hd, -t.Tw / 2 - rt), (t.Tw / 2 + rt, hd) })
                    {
                        double x1 = Math.Max(a, lo), x2 = Math.Min(b, hi); if (x2 <= x1) continue;
                        if (taper == 0) Along(e * inner, -e, a, b); else Inside(Q(x1, e * (hw - Tf(x1))), Q(x2, e * (hw - Tf(x2))), s.R * -e, XYZ.Zero);
                    }
                    if (e * t.Tw / 2 >= lo - 1 && e * t.Tw / 2 <= hi + 1) Across(e * t.Tw / 2, e, -inner + rt + root, inner - rt - root, false);
                }
                return;
            }
            double c = t.C.Box ? t.CornerR : 0;
            foreach (int e in new[] { -1, 1 })
            {
                if (e * hd < lo - 1 || e * hd > hi + 1) continue;
                if (!inside && (outer || e < 0)) Across(e * hd, e, -hw + c, hw - c, true);
                if (t.C.Box) continue;
                double q = t.Tw / 2 + Math.Max(t.Rr, kf + 1);
                if (taper == 0) { Across(e * (hd - t.Tf), -e, -hw, -q, false); Across(e * (hd - t.Tf), -e, q, hw, false); continue; }
                foreach (int d in new[] { -1, 1 }) Inside(Q(e * (hd - Tf(q)), d * q), Q(e * (hd - Tf(hw)), d * hw), s.A * -e, s.A * U.Ft(-e * s.M < 0 ? -e * lean : 0));
            }
            foreach (int e in new[] { -1, 1 })
            {
                if (t.C.Box) { Along(e * hw, e, -hd + c, hd - c); continue; }
                double x = hd - t.Tf - root - Math.Max(t.Rr, kf + 1) - lean;
                if (rib > 0) { Along(e * t.Tw / 2, e, -x, -rib); Along(e * t.Tw / 2, e, rib, x); }
                else Along(e * t.Tw / 2, e, -x, x);
            }
        }

        /// <summary>Stiffeners on both sides of the beam web, full height between the flanges, centred at u, square to the beam.</summary>
        public static void WebStiffeners(Document doc, CapSide s, double u, double ts, bool welds, int kf, bool site, ConnectionRecord rec, List<string> notes)
        {
            var c = s.C; // a channel has them on its open side only; tapered flanges get thinner toward the tips, the plate is made for the tips and coped to the member
            double tb = c.tfBot, tt = c.tfTop, root = c.Channel ? c.RootR : c.r, taper = c.Channel ? c.Taper : c.FlTaper;
            if (taper > 0) { double tip = c.Channel ? c.FromBack(U.Mm(c.Bm.B)) : BeamColumnAnalysis.WebCenterRight(c) + U.Mm(c.Bm.B) / 2; tb = c.TfAt(false, tip); tt = c.TfAt(true, tip); }
            double hw = c.hb - tt - tb;
            foreach (int sg in new[] { -1, 1 })
            {
                double face = s.WebR + sg * c.tw / 2, w = StiffenerWidth(s, sg); if (w < 20) continue;
                double cut = RibCorner.Leg(root, w), q = Math.Max(cut, kf + 1);
                var f = new LocalFrame { O = s.P(u - ts / 2, face, tb), U = s.R * sg, V = s.Vb, N = s.A };
                FamilyInstance st;
                try { st = Place.Plate(doc, null, f, w, hw, ts, f.P(w / 2, hw / 2, 0)).As(PartRole.Rib); }
                catch (Exception ex) { Log.Write("Beam stiffener: " + ex); notes.Add("stiffener: " + ex.Message); continue; }
                rec.Parts.Add(st.Id);
                RibCorner.Cut(doc, st, f.P(0, 0, ts / 2), f.P(0, hw, ts / 2), f.V, cut + taper * (w + 2)); RibCorner.ToSlope(doc, st, (FamilyInstance)c.Beam, taper);
                if (!welds) continue;
                double rise = taper * (w - q),   // the inner faces of the flanges rise toward the web
                    at = rise + taper * Math.Max(0, (sg > 0 ? s.FlHi - s.WebR : s.WebR - s.FlLo) - c.tw / 2 - w);   // the plate stops short of the flange tips
                XYZ along(int up) => (f.U * (w - q) - f.V * (up * rise)).Normalize(); XYZ off(int up) => (f.V * (up * (w - q)) + f.U * rise).Normalize();
                foreach (var (z, n) in new[] { (0.0, -s.A), (ts, s.A) })
                {
                    Weld(doc, st, f.P(0, q + taper * w, z), f.V, n, f.U, hw - 2 * (q + taper * w), kf, site, rec, notes);
                    Weld(doc, st, f.P(q, at, z), along(1), n, off(1), w - q, kf, site, rec, notes);
                    Weld(doc, st, f.P(q, hw - at, z), along(-1), n, off(-1), w - q, kf, site, rec, notes);
                }
            }
        }
        public static double StiffenerWidth(CapSide s, int sg) => Math.Floor((sg > 0 ? s.FlHi - s.WebR : s.WebR - s.FlLo) - s.C.tw / 2 - 2);

        /// <summary>Triangular gusset A-B-C in the plane r = const, t thick, centred: A corner, B along the plate, C down the column.</summary>
        public static FamilyInstance Triangle(Document doc, XYZ A, XYZ B, XYZ C, XYZ across, double t, Element host)
        {
            var ub = (B - A).Normalize(); var vd = ((C - A) - ub * (C - A).DotProduct(ub)).Normalize();
            double lb = U.Mm((B - A).GetLength()), uc = U.Mm((C - A).DotProduct(ub)), vc = U.Mm((C - A).DotProduct(vd)), umin = Math.Min(0, uc), lr = lb - umin;
            var f = new LocalFrame { O = A + ub * U.Ft(umin) - across * U.Ft(t / 2), U = ub, V = vd, N = across };
            var pl = Place.Plate(doc, host, f, lr, vc, t, f.P(lr / 2, vc / 2, 0)).As(PartRole.Rib);
            Place.Chamfer(doc, pl, f.P(lr, vc, t / 2), ub, lb - uc, vc);
            if (uc < -0.5) Place.Chamfer(doc, pl, f.P(0, 0, t / 2), ub, -uc, vc);
            else if (uc > 0.5) Place.Chamfer(doc, pl, f.P(0, vc, t / 2), ub, uc, vc);
            return pl;
        }

        /// <summary>Column top to the undersides of the plates, tc below the planes of the sides.</summary>
        public static (double lo, double hi) Undersides(CapCtx t, IList<CapSide> sides, double tc)
        {
            var z = new List<double>();
            foreach (var s in sides)
                foreach (double x in sides.Count > 1 ? new[] { 0, t.CD / 2 } : new[] { -t.CD / 2, t.CD / 2 }) z.Add(s.Z0 + s.M * x - tc / s.K);
            return (z.Min(), z.Max());
        }
        public static void FitColumn(Document doc, CapCtx t, IList<CapSide> sides, double tc, ConnectionRecord rec)
        {
            var (lo, hi) = Undersides(t, sides, tc);
            // two planes: over a ridge both run right across the column, in a valley each stops at the axis
            bool half = sides.Count > 1 && sides[0].M + sides[1].M > 0;
            double off = U.Mm((t.Cx - t.C.ColAxisPt).DotProduct(t.Up));
            ColumnTop.Fit(doc, t.C, lo + off, hi + off, sides.Select(s => (s.P(s.Us(0, tc), 0, -tc), s.Vb, s.A, half)).ToList(), rec);
        }
        /// <summary>Is a plate cut or a void needed for the slope (family loaded before the transaction)?</summary>
        public static void Prepare(Document doc, ParamSet p) { FamilyService.PrepareStandard(doc, p.B("welds")); if (p.B("sloped")) CutterFamily.Ensure(doc); }
    }
}
