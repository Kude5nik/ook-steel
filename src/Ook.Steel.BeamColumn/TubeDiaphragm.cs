using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Diaphragms of rigid joints to a square/rectangular tube column (ЖТ1–ЖТ3), shared by all of them.
    /// Positions in a horizontal plane: x along the beam out of the column face (0 = face the beam frames into, −D = back face),
    /// r across, along c.Right from the beam location line. Square horizontal beams only (the subtypes require it).
    /// External diaphragm (ЖТ1): a ring around the tube made of 4 plates (front piece = the flange plate, back piece, two side
    /// pieces), fillet welded to the tube. Through diaphragm (ЖТ2, ЖТ3): one plate through the tube (the column is cut by it),
    /// projecting a beyond every tube face; the tube is welded to it above and below. Its inner face is flush with the beam
    /// (or stub) flange inner face, the extra thickness is outward.
    /// Round tube column (ЖК1–ЖК3): x = 0 is the tangent plane at the point the beam frames into, the tube centre is at
    /// x = −R, r = RoundCentre. External diaphragm = one ring plate (front part tapering to the flange plate over the beam,
    /// back corners chamfered to an octagon), the hole for the tube cut by the column (Revit coping, else a solid cut).
    /// Through diaphragm = square front (the beam flange butts its edge), back corners chamfered to an octagon.
    /// Tube welds go all round the tube in straight segments tangent to it (BeamColumnAnalysis.TubeWeldArc).</summary>
    internal static class TubeDiaphragm
    {
        static XYZ Out(BeamColumnCtx c) => -c.O;
        /// <summary>Outer corner radius of the tube (mm).</summary>
        public static double CornerR(BeamColumnCtx c) => c.Round ? 0 : U.Mm(c.Col.CornerR);
        /// <summary>Sign of c.Right along c.ColA (positions across the beam ↔ positions on the column).</summary>
        static double S(BeamColumnCtx c) => c.Right.DotProduct(c.ColA) >= 0 ? 1 : -1;
        /// <summary>Round tube: centre across the beam (along c.Right, from the beam location line), mm. Its x is −R.</summary>
        public static double RoundCentre(BeamColumnCtx c) => -c.BeamLineOnColA * S(c);
        /// <summary>Round tube: angle round the tube (0 = tangent point, see TubeWeldArc) of the front point at r across the beam.</summary>
        public static double AngleAt(BeamColumnCtx c, double r) => Math.Asin(Math.Max(-1, Math.Min(1, (c.BeamLineOnColA + S(c) * r) / c.ColRadius)));
        /// <summary>Tube outer faces across the beam (along c.Right, from the beam location line), mm.</summary>
        public static (double lo, double hi) Across(BeamColumnCtx c)
        {
            if (c.Round) { double m = RoundCentre(c); return (m - c.ColRadius, m + c.ColRadius); }
            double rc = CornerR(c), s = S(c);
            double r1 = (c.ColAMin - rc - c.BeamLineOnColA) * s, r2 = (c.ColAMax + rc - c.BeamLineOnColA) * s;
            return (Math.Min(r1, r2), Math.Max(r1, r2));
        }
        /// <summary>Point at x (along the beam out of the face), r (across) and height y (relative to the beam location line, along c.V).</summary>
        public static XYZ At(BeamColumnCtx c, double x, double r, double y) => c.Pc + Out(c) * U.Ft(x) + c.Right * U.Ft(r) + c.V * U.Ft(y);
        /// <summary>Beam (or stub) flange across the beam: (left, right) along c.Right from the beam location line, mm.</summary>
        public static (double lo, double hi) Flange(BeamColumnCtx c) => (-U.Mm(c.Bm.Outer(-c.Right)), U.Mm(c.Bm.Outer(c.Right)));

        /// <summary>Horizontal plate between x0..x1, r0..r1; one face in the plane at height y, thickness toward n (±c.V).</summary>
        public static FamilyInstance Plate(Document doc, BeamColumnCtx c, double x0, double x1, double r0, double r1, double y, XYZ n, double t)
        {
            var f = new LocalFrame { O = At(c, x0, r0, y), U = Out(c), V = c.Right, N = n };
            return Place.Plate(doc, c.Beam, f, x1 - x0, r1 - r0, t, f.P((x1 - x0) / 2, (r1 - r0) / 2, 0));
        }

        /// <summary>Fillet welds of the tube to a horizontal plate face (plane at height y, outward normal n), along the four flat
        /// tube faces (and round the corners when 'corners'). host(wall): 0 front, 1 back, 2 low-r side, 3 high-r side; null = none.
        /// frontGaps: ranges of r left free on the front face (a stub web).</summary>
        public static void RingWelds(Document doc, BeamColumnCtx c, double y, XYZ n, Func<int, Element> host, int kf, bool corners,
            IList<(double a, double b)> frontGaps, ConnectionRecord rec, List<string> notes)
        {
            if (c.Round) { RoundWelds(doc, c, y, n, host(0), kf, frontGaps, rec); return; }
            var (lo, hi) = Across(c);
            double D = c.ColDepthN, rc = CornerR(c);
            var O = Out(c); var R = c.Right;
            void W(int wall, double x, double r, XYZ dir, XYZ side, double len)
            {
                var h = host(wall);
                if (h == null || len < 10) return;
                try { rec.Parts.Add(Place.Weld(doc, h, At(c, x, r, y), dir, n, side, len, kf, false).Id); }
                catch (Exception ex) { Log.Write("Diaphragm weld: " + ex.Message); notes.Add(ex.Message); }
            }
            // front face, split round the gaps
            double s = lo + rc;
            foreach (var (a, b) in (frontGaps ?? new List<(double, double)>()).OrderBy(g => g.a))
            {
                W(0, 0, s, R, O, Math.Min(a, hi - rc) - s);
                s = Math.Max(s, b);
            }
            W(0, 0, s, R, O, hi - rc - s);
            W(1, -D, lo + rc, R, -O, hi - lo - 2 * rc);
            W(2, -D + rc, lo, O, -R, D - 2 * rc);
            W(3, -D + rc, hi, O, R, D - 2 * rc);
            if (!corners || rc < 3 || host(1) == null) return;
            // round corners: straight segments tangent to the corner radius (the plate is continuous there)
            int ns = Math.Max(1, (int)Math.Ceiling(rc * Math.PI / 2 / 30));
            double df = Math.PI / 2 / ns, len = 2 * rc * Math.Tan(df / 2);
            foreach (var (cx, cr, ex, er) in new[] { (-rc, lo + rc, 1.0, -1.0), (-rc, hi - rc, 1.0, 1.0), (-D + rc, lo + rc, -1.0, -1.0), (-D + rc, hi - rc, -1.0, 1.0) })
                for (int i = 0; i < ns; i++)
                {
                    double fm = (i + 0.5) * df;
                    var radial = (O * (ex * Math.Cos(fm)) + R * (er * Math.Sin(fm))).Normalize();
                    var tan = n.CrossProduct(radial).Normalize();
                    double rx = cx + rc * ex * Math.Cos(fm), rr = cr + rc * er * Math.Sin(fm);
                    var start = At(c, rx, rr, y) - tan * U.Ft(len / 2);
                    try { rec.Parts.Add(Place.Weld(doc, host(1), start, tan, n, radial, len, kf, false).Id); }
                    catch (Exception e2) { Log.Write("Diaphragm corner weld: " + e2.Message); notes.Add(e2.Message); }
                }
        }

        /// <summary>Round tube: fillet weld all round the tube on a horizontal plate face (plane at height y, outward normal n),
        /// leaving out the front ranges frontGaps (across the beam, as RingWelds). Shop weld.</summary>
        public static void RoundWelds(Document doc, BeamColumnCtx c, double y, XYZ n, Element host, int kf, IList<(double a, double b)> frontGaps, ConnectionRecord rec)
        {
            if (host == null) return;
            var arcs = new List<(double f1, double f2)>();
            double f = -Math.PI;
            foreach (var (g1, g2) in (frontGaps ?? new List<(double, double)>()).Select(g => (Math.Min(AngleAt(c, g.a), AngleAt(c, g.b)), Math.Max(AngleAt(c, g.a), AngleAt(c, g.b)))).OrderBy(g => g.Item1))
            {
                if (g1 > f) arcs.Add((f, g1));
                f = Math.Max(f, g2);
            }
            arcs.Add((f, Math.PI));
            // the arcs touching ±π are one arc round the back of the tube
            if (arcs.Count > 1 && arcs[0].f1 <= -Math.PI + 1e-9 && arcs[arcs.Count - 1].f2 >= Math.PI - 1e-9)
            {
                var last = arcs[arcs.Count - 1];
                arcs[0] = (last.f1, arcs[0].f2 + 2 * Math.PI);
                arcs.RemoveAt(arcs.Count - 1);
            }
            var pt = At(c, 0, 0, y);
            foreach (var (f1, f2) in arcs)
                if (c.ColRadius * (f2 - f1) >= 10) BeamColumnAnalysis.TubeWeldArc(doc, c, host, pt, n, f1, f2, kf, false, rec);
        }

        /// <summary>Round tube: chamfers the two back corners of a plate square round the tube (back edge at xBack, sides at
        /// rLo/rHi) along lines tangent at 45° to the circle of radius rho round the tube centre (a regular octagon when the
        /// plate is square round it).</summary>
        public static void OctagonBack(Document doc, BeamColumnCtx c, FamilyInstance pl, double xBack, double rLo, double rHi, double rho, double y, XYZ n, double t, List<string> notes)
        {
            double m = RoundCentre(c), ub = xBack + c.ColRadius, k = Math.Sqrt(2) * rho;
            double up = n.DotProduct(c.V) > 0 ? 1 : -1;
            foreach (var (r, w) in new[] { (rLo, m - rLo), (rHi, rHi - m) })
            {
                double legR = w - (k + ub), legX = (w - k) - ub;
                if (legR < 3 || legX < 3) continue;
                try { Place.Chamfer(doc, pl, At(c, xBack, r, y + up * t / 2), Out(c), legX, legR); }
                catch (Exception ex) { Log.Write("Diaphragm chamfer: " + ex.Message); notes.Add("diaphragm chamfer: " + ex.Message); }
            }
        }

        /// <summary>Round tube: cuts the hole for the tube in a plate round it (external ring): the plate is coped by the column,
        /// else cut by it (solid cut). Checked by the plate volume. False (and a warning) if no hole was made.</summary>
        public static bool HoleForTube(Document doc, BeamColumnCtx c, FamilyInstance pl, double t)
        {
            double Vol() => GeoUtil.Solids(pl).Sum(so => so.Volume);
            double hole = Math.PI * U.Ft(c.ColRadius) * U.Ft(c.ColRadius) * U.Ft(t), v0 = Vol();
            bool Made(string how) { double dv = v0 - Vol(); Log.Write($"Diaphragm ring hole ({how}): volume −{U.F(dv / Math.Max(1e-12, hole) * 100)} % of the tube section"); if (dv > 1.25 * hole) Flow.Warnings.Add("The hole for the tube in the diaphragm ring is larger than the tube: check the ring in the model."); return dv > 0.5 * hole; }
            var col = c.Column as FamilyInstance;
            if (col != null)
                try
                {
                    pl.get_Parameter(BuiltInParameter.STRUCTURAL_COPING_DISTANCE)?.Set(0.0);
                    pl.AddCoping(col); doc.Regenerate();
                    if (Made("coping")) return true;
                    pl.RemoveCoping(col); doc.Regenerate();
                }
                catch (Exception ex) { Log.Write("Diaphragm ring coping: " + ex.Message); }
            try
            {
                if (SolidSolidCutUtils.CanElementCutElement(c.Column, pl, out var reason))
                {
                    SolidSolidCutUtils.AddCutBetweenSolids(doc, pl, c.Column); doc.Regenerate();
                    if (Made("solid cut")) return true;
                }
                else Log.Write("Diaphragm ring solid cut: " + reason);
            }
            catch (Exception ex) { Log.Write("Diaphragm ring solid cut: " + ex.Message); }
            Flow.Warnings.Add("The hole for the tube in the diaphragm ring was not cut (the plate overlaps the column).");
            return false;
        }

        /// <summary>Round tube, external diaphragm (ЖК1): one ring plate at height y (face plane, thickness t toward n) from the back
        /// of the ring (x = −D − hr) to the end of the flange plate (x = Lp), across lo..hi (the ring round the tube and the flange
        /// plate). Back corners chamfered to an octagon; front corners taper to the flange plate (fLo..fHi) along lines tangent to
        /// the ring (ring width ≥ hr all round). The hole for the tube is cut by the column.</summary>
        public static FamilyInstance RingRound(Document doc, BeamColumnCtx c, double y, XYZ n, double t, double hr, double Lp, double fLo, double fHi, List<string> notes)
        {
            double R = c.ColRadius, m = RoundCentre(c), rho = R + hr, xb = -2 * R - hr;
            var (lo, hi) = RingRoundWidth(c, hr, fLo, fHi);
            var pl = Plate(doc, c, xb, Lp, lo, hi, y, n, t);
            doc.Regenerate();
            OctagonBack(doc, c, pl, xb, lo, hi, rho, y, n, t, notes);
            double up = n.DotProduct(c.V) > 0 ? 1 : -1, uP = Lp + R;
            foreach (var (r, w, wP) in new[] { (lo, m - lo, m - fLo), (hi, hi - m, fHi - m) })
            {
                if (w - wP < 3 || uP * uP + wP * wP <= rho * rho + 1) continue;
                // line through the flange plate corner P = (uP, wP), tangent to the ring circle on this side: w = wP + k (u − uP)
                double k = (wP * uP - rho * Math.Sqrt(uP * uP + wP * wP - rho * rho)) / (uP * uP - rho * rho);
                if (k > -1e-6) continue;
                double legX = Math.Min((w - wP) / -k, Lp - xb - 1);
                try { Place.Chamfer(doc, pl, At(c, Lp, r, y + up * t / 2), -Out(c), legX, w - wP); }
                catch (Exception ex) { Log.Write("Diaphragm taper: " + ex.Message); notes.Add("diaphragm taper: " + ex.Message); }
            }
            HoleForTube(doc, c, pl, t);
            return pl;
        }

        /// <summary>Round tube, external ring plate across the beam: the ring (centre ± (R + hr)) and the flange plate fLo..fHi.</summary>
        public static (double lo, double hi) RingRoundWidth(BeamColumnCtx c, double hr, double fLo, double fHi)
        {
            double m = RoundCentre(c), rho = c.ColRadius + hr;
            return (Math.Min(m - rho, fLo), Math.Max(m + rho, fHi));
        }

        /// <summary>Text for the info row: number × thickness × size of the through diaphragms.</summary>
        public static string ThroughInfo(BeamColumnCtx c, double td, double pr)
        {
            var (lo, hi) = Across(c);
            return c.Round
                ? $"2 × ({U.F(td)} × {U.F(c.ColDepthN + 2 * pr)} × {U.F(hi - lo + 2 * pr)}), back corners chamfered (octagon), tube Ø{U.F(2 * c.ColRadius)}"
                : $"2 × ({U.F(td)} × {U.F(c.ColDepthN + 2 * pr)} × {U.F(hi - lo + 2 * pr)})";
        }

        /// <summary>Through diaphragm at one beam flange: inner face in the plane at height yInner, thickness td toward n (±c.V,
        /// outward from the beam), projecting pr beyond every tube face. The column is cut by it; with welds, the tube is
        /// welded to both faces all round (shop). Returns the plate (null if it could not be placed).</summary>
        public static FamilyInstance Through(Document doc, BeamColumnCtx c, double yInner, XYZ n, double td, double pr, bool welds, int kf,
            IList<(double, double)> frontGaps, ConnectionRecord rec, List<string> notes)
        {
            var (lo, hi) = Across(c);
            FamilyInstance pl;
            try { pl = Plate(doc, c, -c.ColDepthN - pr, pr, lo - pr, hi + pr, yInner, n, td); }
            catch (Exception ex) { Log.Write("Through diaphragm: " + ex); notes.Add("diaphragm: " + ex.Message); return null; }
            rec.Parts.Add(pl.Id);
            doc.Regenerate();
            if (c.Round) OctagonBack(doc, c, pl, -c.ColDepthN - pr, lo - pr, hi + pr, c.ColRadius + pr, yInner, n, td, notes);
            BeamColumnAnalysis.CutColumn(doc, c, pl, "diaphragm");
            if (welds)
            {
                double up = n.DotProduct(c.V) > 0 ? 1 : -1;
                RingWelds(doc, c, yInner + up * td, n, w => pl, kf, true, null, rec, notes);         // outer face: all round
                RingWelds(doc, c, yInner, -n, w => pl, kf, true, frontGaps, rec, notes);              // inner face (beam side)
            }
            return pl;
        }

        /// <summary>Weld of a beam or stub flange to the edge of a through diaphragm (x = pr): one weld along the flange outer
        /// face, full flange width. A full penetration butt weld in practice (modelled as a fillet weld).</summary>
        public static void FlangeToDiaphragm(Document doc, BeamColumnCtx c, Element dia, double yOuter, XYZ outward, double pr, double fLo, double fHi, int kf, bool site, ConnectionRecord rec, List<string> notes)
        {
            if (dia == null || fHi - fLo < 10) return;
            try { rec.Parts.Add(Place.Weld(doc, dia, At(c, pr, fLo, yOuter), c.Right, Out(c), outward, fHi - fLo, kf, site).Id); }
            catch (Exception ex) { Log.Write("Flange to diaphragm weld: " + ex.Message); notes.Add(ex.Message); }
        }

        // ---------- checks shared by ЖТ1–ЖТ3 ----------
        /// <summary>Through diaphragms: proportions and fit of the beam (or stub) flange. tf: flange thickness at the diaphragm.</summary>
        public static void ThroughChecks(List<Check> L, BeamColumnCtx c, double td, double pr, double tf, bool welds, double kfd)
        {
            var (lo, hi) = Across(c); var (fl, fh) = Flange(c);
            L.Add(Check.Rule(td >= tf - 1e-6, Severity.Warning, $"Diaphragm t = {U.F(td)} ≥ flange t = {U.F(tf)}"));
            L.Add(Check.Rule(fl >= lo - pr - 1e-6 && fh <= hi + pr + 1e-6, Severity.Error, $"Beam flange within the diaphragm width {U.F(hi - lo + 2 * pr)} (increase the projection a)"));
            L.Add(Check.Rule(pr >= 20 - 1e-6, Severity.Warning, $"Diaphragm projection beyond the tube a = {U.F(pr)} ≥ 20 (usual 25–30: room for the welds of the tube and of the flange)"));
            if (welds)
            {
                L.Add(Check.Rule(pr >= kfd + 5 - 1e-6, Severity.Error, $"Diaphragm projection a = {U.F(pr)} ≥ kf + 5 = {U.F(kfd + 5)} (tube-to-diaphragm weld)"));
                Detailing.FilletWeld(L, "Tube to diaphragm weld", kfd, Math.Min(td, c.ColFaceTf), WeldRun(c));
            }
            RoundWall(L, c);
            L.Add(new Check(Severity.Info, $"Through diaphragms: the tube is cut at the diaphragms and welded to them all round in the shop (t0 = {U.F(c.ColFaceTf)})"));
            L.Add(new Check(Severity.Info, "Diaphragm resistance is not calculated: check it by calculation (CIDECT Design Guide 9)"));
        }

        /// <summary>Length of the tube-to-diaphragm weld used in the weld checks: the shortest flat run (box) or the circumference (round).</summary>
        static double WeldRun(BeamColumnCtx c) => c.Round ? 2 * Math.PI * c.ColRadius : Math.Min(c.ColFaceB, c.ColDepthN) - 2 * CornerR(c);

        /// <summary>Round tube wall slenderness (EN 1993-1-8 Table 7.1, CHS chord range of validity).</summary>
        static void RoundWall(List<Check> L, BeamColumnCtx c)
        {
            if (!c.Round) return;
            double d0 = 2 * c.ColRadius, t0 = c.ColFaceTf;
            L.Add(Check.Rule(d0 <= 50 * t0 + 1e-6, Severity.Warning, $"Tube wall slenderness d0/t0 = {U.F(d0 / t0)} ≤ 50 (EN 1993-1-8 Table 7.1, range of validity)"));
        }

        /// <summary>External diaphragm (ring) of width hr around the tube.</summary>
        public static void ExternalChecks(List<Check> L, BeamColumnCtx c, double hr, double td, double tf, bool welds, double kfd)
        {
            double b0 = Math.Max(c.ColFaceB, c.ColDepthN);
            if (c.Round) L.Add(Check.Rule(hr <= 0.35 * b0 + 1e-6, Severity.Warning, $"Diaphragm ring width hr = {U.F(hr)} ≤ 0.35·d0 = {U.F(0.35 * b0)} (usual proportion)"));
            L.Add(Check.Rule(hr >= Math.Max(50, U.Ceil5(0.15 * b0)) - 1e-6, Severity.Warning, $"Diaphragm ring width hr = {U.F(hr)} ≥ max(50, 0.15·b0) = {U.F(Math.Max(50, U.Ceil5(0.15 * b0)))} (usual proportion)"));
            L.Add(Check.Rule(td >= tf - 1e-6, Severity.Warning, $"Diaphragm t = {U.F(td)} ≥ beam flange t = {U.F(tf)}"));
            if (welds)
            {
                Detailing.FilletWeld(L, "Diaphragm to tube weld", kfd, Math.Min(td, c.ColFaceTf), WeldRun(c));
                if (CornerR(c) >= 3) L.Add(new Check(Severity.Info, "Welds are modelled along the flat tube faces; at the rounded corners the gap is filled by the weld"));
            }
            RoundWall(L, c);
            L.Add(new Check(Severity.Info, c.Round
                ? "External diaphragm: one ring plate round the tube (cut from a plate, or two halves butt welded in the shop)"
                : "External diaphragm made of 4 plates (front, back, two sides), butt welded to each other in the shop"));
            L.Add(new Check(Severity.Info, "Diaphragm resistance is not calculated: check it by calculation (CIDECT Design Guide 9)"));
        }
    }
}
