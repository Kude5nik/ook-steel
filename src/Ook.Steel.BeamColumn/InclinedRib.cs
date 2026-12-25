using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>One slope runs through the column (Pavel 2026-12-24): the column stiffeners of R1 and D1 lie in the planes of the beam flanges, one for both beams,
    /// as the cap plate at the column top does. A level stiffener per beam would stand at another height on every flange.</summary>
    static class InclinedRib
    {
        /// <summary>A beam at the other flange goes on with the same slope.</summary>
        public static bool Suits(Document doc, BeamColumnCtx c)
        {
            if (!c.ToFlange || c.Col == null || c.SlopeDeg < 0.5) return false;
            double Rise(BeamColumnCtx b) => (-b.O).DotProduct(b.Up);
            return Between.AcrossFlange(doc, c).Any(b => Rise(b) * Rise(c) < 0 && Math.Abs(b.SlopeDeg - c.SlopeDeg) < 1);
        }

        /// <summary>Middle plane of a beam flange, extended into the column.</summary>
        static CapSide Mid(CapCtx t, bool top) => t.Plane(t.C, top ? t.C.yTop - t.C.tfTop / 2 : t.C.yBot + t.C.tfBot / 2);

        /// <summary>Height of a flange middle on the column axis; the same zero for all beams of a column.</summary>
        public static double Height(BeamColumnCtx c, bool top) { var t = CapCtx.Of(c); return Mid(t, top).Z0 + Between.Z(c, t.Cx); }

        public static ColumnPlate Plate(BeamColumnCtx c, bool top, double tst, double leg)
        {
            var t = CapCtx.Of(c); var s = Mid(t, top);
            return new ColumnPlate { Z = s.Z0 + Between.Z(c, t.Cx), T = tst / s.K, Leg = leg, Along = s.Ah, M = s.M, Level = top ? 1 : -1 };
        }

        public static void Build(Document doc, BeamColumnCtx c, bool top, double tst, bool welds, int kf, bool site, ConnectionRecord rec, List<string> notes, ParamSet plan = null)
        {
            var t = CapCtx.Of(c); var s = Mid(t, top); var col = c.Col; double slope = BuiltUp.ColTaper(c), less = BuiltUp.ColTipLess(c), m = Math.Abs(s.M);
            double half = t.CD / 2 - t.Tf + less, lean = s.Vb.DotProduct(s.Ah), len = Math.Ceiling(2 * half / s.K + tst * m + 2);   // the ends are cut plumb, along the column flanges
            foreach (int side in new[] { 1, -1 })
            {
                if (RibPlan.Shift(plan, top ? 1 : -1, side) == null) continue;
                var Wd = col.W * side; double web = U.Mm(side > 0 ? col.Web2 : -col.Web1), w = U.Mm(side > 0 ? col.WMax : -col.WMin) - web;
                var o = s.B0 - s.A * U.Ft(len / 2) - s.Vb * U.Ft(tst / 2); o += Wd * (U.Ft(web) - (o - col.Origin).DotProduct(Wd));
                var f = new LocalFrame { O = o, U = s.A, V = Wd, N = s.Vb };
                if (Neighbours.UseShared(doc, c.Column.Id, f.P(len / 2, w / 2, tst / 2), f.U, f.V, f.N, len, w, tst, welds ? kf : 0)) continue;
                FamilyInstance st;
                try { st = Place.Plate(doc, null, f, len, w, tst, f.P(len / 2, w / 2, 0)).As(PartRole.Rib); }
                catch (Exception ex) { Log.Write("Inclined stiffener: " + ex); notes.Add("stiffener: " + ex.Message); continue; }
                rec.Parts.Add(st.Id); doc.Regenerate();
                // corners at the web: the plate is longer than the clear depth, the cut starts where its shorter face meets the column flange
                double cut = RibCorner.Leg(c.ColR, w), skew = tst * Math.Abs(lean) / s.K, r = cut + skew;   // r: cut on the longer face
                RibCorner.Cut(doc, st, f.P(0, 0, tst / 2), f.P(len, 0, tst / 2), f.U, len / 2 - half / s.K + skew / 2 + cut + less);
                foreach (int e in new[] { 1, -1 })
                    if (!Place.CutByPlane(doc, st, s.B0 + s.Ah * U.Ft(e * half) + Wd * U.Ft(web + w / 2), s.Ah * e, c.Up, false)) notes.Add("column stiffener: cut its ends parallel to the column flanges by hand");
                RibCorner.ToSlope(doc, st, (FamilyInstance)c.Column, slope);
                if (!welds) continue;
                foreach (int face in new[] { 1, -1 })
                {
                    double n = face > 0 ? tst : 0; var nn = f.N * face;
                    double End(int e) => len / 2 + (e * half - (n - tst / 2) * lean) / s.K;   // where this face of the plate meets the column flange
                    double u0 = End(-1), u1 = End(1);
                    // where the plate leans over the flange, the weld moves off it by kf·tanθ
                    double a = -face * s.M < 0 ? kf * m : 0, b = -face * s.M > 0 ? kf * m : 0;
                    foreach (int e in new[] { 1, -1 })
                    {
                        XYZ On(double v) => f.P(e > 0 ? u0 + a + slope * (w - v) / s.K : u1 - b - slope * (w - v) / s.K, v, n);   // along tapered column flanges
                        var (dir, sd, run) = BuiltUp.Along(On(r), On(w), f.U * e); CapParts.Weld(doc, st, On(r), dir, nn, sd, run, kf, site, rec, notes);
                    }
                    CapParts.Weld(doc, st, f.P(u0 + r + less, 0, n), f.U, nn, Wd, u1 - u0 - 2 * (r + less), kf, site, rec, notes);
                }
            }
        }
    }
}
