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
    /// (or stub) flange inner face, the extra thickness is outward.</summary>
    internal static class TubeDiaphragm
    {
        static XYZ Out(BeamColumnCtx c) => -c.O;
        /// <summary>Outer corner radius of the tube (mm).</summary>
        public static double CornerR(BeamColumnCtx c) => U.Mm(c.Col.CornerR);
        /// <summary>Tube outer faces across the beam (along c.Right, from the beam location line), mm.</summary>
        public static (double lo, double hi) Across(BeamColumnCtx c)
        {
            double rc = CornerR(c), s = c.Right.DotProduct(c.ColA) >= 0 ? 1 : -1;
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
                Detailing.FilletWeld(L, "Tube to diaphragm weld", kfd, Math.Min(td, c.ColFaceTf), Math.Min(c.ColFaceB, c.ColDepthN) - 2 * CornerR(c));
            }
            L.Add(new Check(Severity.Info, $"Through diaphragms: the tube is cut at the diaphragms and welded to them all round in the shop (t0 = {U.F(c.ColFaceTf)})"));
            L.Add(new Check(Severity.Info, "Diaphragm resistance is not calculated: check it by calculation (CIDECT Design Guide 9)"));
        }

        /// <summary>External diaphragm (ring) of width hr around the tube.</summary>
        public static void ExternalChecks(List<Check> L, BeamColumnCtx c, double hr, double td, double tf, bool welds, double kfd)
        {
            double b0 = Math.Max(c.ColFaceB, c.ColDepthN);
            L.Add(Check.Rule(hr >= Math.Max(50, U.Ceil5(0.15 * b0)) - 1e-6, Severity.Warning, $"Diaphragm ring width hr = {U.F(hr)} ≥ max(50, 0.15·b0) = {U.F(Math.Max(50, U.Ceil5(0.15 * b0)))} (usual proportion)"));
            L.Add(Check.Rule(td >= tf - 1e-6, Severity.Warning, $"Diaphragm t = {U.F(td)} ≥ beam flange t = {U.F(tf)}"));
            if (welds)
            {
                Detailing.FilletWeld(L, "Diaphragm to tube weld", kfd, Math.Min(td, c.ColFaceTf), Math.Min(c.ColFaceB, c.ColDepthN) - 2 * CornerR(c));
                if (CornerR(c) >= 3) L.Add(new Check(Severity.Info, "Welds are modelled along the flat tube faces; at the rounded corners the gap is filled by the weld"));
            }
            L.Add(new Check(Severity.Info, "External diaphragm made of 4 plates (front, back, two sides), butt welded to each other in the shop"));
            L.Add(new Check(Severity.Info, "Diaphragm resistance is not calculated: check it by calculation (CIDECT Design Guide 9)"));
        }
    }
}
