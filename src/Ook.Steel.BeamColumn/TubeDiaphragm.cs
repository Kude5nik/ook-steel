using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Diaphragms of rigid joints to a square/rectangular tube column (S1–S3), shared by all of them.
    /// Positions in a horizontal plane: x along the beam out of the column face (0 = face the beam frames into, −D = back face),
    /// r across, along c.Right from the beam location line. Square horizontal beams only (the subtypes require it).
    /// External diaphragm (S1): a ring around the tube made of 4 plates (front piece = the flange plate, back piece, two side
    /// pieces), fillet welded to the tube. Through diaphragm (S2, S3): one plate through the tube (the column is cut by it),
    /// projecting a beyond every tube face; the tube is welded to it above and below. It is 6 mm thicker than the flange and
    /// centred on it (fit-up tolerance both ways, Pavel 2026-12-22); the flange is butt welded to its edge (flat seam in the root gap).
    /// Round tube column (C1–C3): x = 0 is the tangent plane at the point the beam frames into, the tube centre is at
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
        /// <summary>Angle in (−π, π].</summary>
        public static double Wrap(double a) { while (a > Math.PI) a -= 2 * Math.PI; while (a <= -Math.PI) a += 2 * Math.PI; return a; }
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

        /// <summary>Horizontal plate between x0..x1, r0..r1; one face in the plane at height y, thickness toward n (±c.V).
        /// free: on its own work plane, not on a face of the beam (plates made before the beams are trimmed: a plate on a beam
        /// face would move with the face when the beam end moves).</summary>
        public static FamilyInstance Plate(Document doc, BeamColumnCtx c, double x0, double x1, double r0, double r1, double y, XYZ n, double t, bool free = false)
        {
            var f = new LocalFrame { O = At(c, x0, r0, y), U = Out(c), V = c.Right, N = n };
            return Place.Plate(doc, free ? null : c.Beam, f, x1 - x0, r1 - r0, t, f.P((x1 - x0) / 2, (r1 - r0) / 2, 0)).As(PartRole.Rib);
        }

        /// <summary>Fillet welds of the tube to a horizontal plate face (plane at height y, outward normal n), along the four flat
        /// tube faces (and round the corners when 'corners'). host(wall): 0 front, 1 back, 2 low-r side, 3 high-r side; null = none.
        /// frontGaps: ranges of r left free on the front face (a stub web).</summary>
        public static void RingWelds(Document doc, BeamColumnCtx c, double y, XYZ n, Func<int, Element> host, int kf, bool corners,
            IList<(double a, double b)> frontGaps, ConnectionRecord rec, List<string> notes)
        {
            if (c.Round) { RoundWelds(doc, c, y, n, host(0), kf, frontGaps, rec); return; }
            RingWeldsWalls(doc, c, y, n, host, kf, corners, w => w == 0 ? frontGaps : null, rec, notes);
        }

        /// <summary>Square tube: as RingWelds, with ranges left free on every wall: walls 0/1 in r, walls 2/3 in x (TubeMulti:
        /// the stub webs of beams on several sides).</summary>
        public static void RingWeldsWalls(Document doc, BeamColumnCtx c, double y, XYZ n, Func<int, Element> host, int kf, bool corners,
            Func<int, IList<(double a, double b)>> wallGaps, ConnectionRecord rec, List<string> notes)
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
            // every face split round its gaps: walls 0/1 run along r, walls 2/3 along x
            void Run(int wall, double from, double to)
            {
                double s = from;
                foreach (var (a, b) in (wallGaps?.Invoke(wall) ?? new List<(double, double)>()).Select(g => (Math.Min(g.a, g.b), Math.Max(g.a, g.b))).OrderBy(g => g.Item1))
                {
                    Seg(wall, s, Math.Min(a, to));
                    s = Math.Max(s, b);
                }
                Seg(wall, s, to);
            }
            void Seg(int wall, double s0, double s1)
            {
                if (wall == 0) W(0, 0, s0, R, O, s1 - s0);
                else if (wall == 1) W(1, -D, s0, R, -O, s1 - s0);
                else if (wall == 2) W(2, s0, lo, O, -R, s1 - s0);
                else W(3, s0, hi, O, R, s1 - s0);
            }
            Run(0, lo + rc, hi - rc);
            Run(1, lo + rc, hi - rc);
            Run(2, -D + rc, -rc);
            Run(3, -D + rc, -rc);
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
            RoundWeldsAngles(doc, c, y, n, host, kf, (frontGaps ?? new List<(double, double)>()).Select(g => (Math.Min(AngleAt(c, g.a), AngleAt(c, g.b)), Math.Max(AngleAt(c, g.a), AngleAt(c, g.b)))).ToList(), rec);
        }

        /// <summary>Round tube: fillet weld all round the tube on a horizontal plate face, leaving out the angle ranges gaps
        /// (radians round the tube in the frame of c, see TubeWeldArc; any range, wrapped round ±π).</summary>
        public static void RoundWeldsAngles(Document doc, BeamColumnCtx c, double y, XYZ n, Element host, int kf, IList<(double a, double b)> gaps, ConnectionRecord rec)
        {
            if (host == null) return;
            var g = new List<(double, double)>();
            foreach (var (a0, b0) in gaps)
            {
                double a = Wrap(Math.Min(a0, b0)), b = a + Math.Abs(b0 - a0);
                if (b > Math.PI) { g.Add((a, Math.PI)); g.Add((-Math.PI, b - 2 * Math.PI)); }
                else g.Add((a, b));
            }
            var arcs = new List<(double f1, double f2)>();
            double f = -Math.PI;
            foreach (var (g1, g2) in g.OrderBy(x => x.Item1))
            {
                if (g1 > f) arcs.Add((f, g1));
                f = Math.Max(f, g2);
            }
            if (f < Math.PI) arcs.Add((f, Math.PI));
            if (arcs.Count == 0) return;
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
            double rc = CornerR(c), area = c.Round ? Math.PI * c.ColRadius * c.ColRadius : c.ColDepthN * c.ColFaceB - (4 - Math.PI) * rc * rc;
            double hole = area * U.Ft(1) * U.Ft(1) * U.Ft(t), v0 = Vol();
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

        /// <summary>Round tube, external diaphragm (C1): one ring plate at height y (face plane, thickness t toward n) from the back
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

        /// <summary>Extra thickness of a through diaphragm over the flange welded to it: room for fit-up errors, so the butt weld
        /// always lands inside the diaphragm thickness (usual practice: flange + 6 mm, or two plate sizes thicker).</summary>
        public const double ExtraT = 6;
        /// <summary>Default root gap of the flange butt weld, and its value in connections stored before it was a parameter.</summary>
        public const double Root = 6;
        /// <summary>Inner face of a through diaphragm from the outer face of the flange it is centred on (mm).</summary>
        public static double InnerDepth(double td, double tf) => (td + tf) / 2;

        /// <summary>Through diaphragm at one beam flange: inner face in the plane at height yInner, thickness td toward n (±c.V,
        /// outward from the beam), projecting pr beyond every tube face. The column is cut by it; with welds, the tube is
        /// welded to both faces all round (shop). Returns the plate (null if it could not be placed).</summary>
        public static FamilyInstance Through(Document doc, BeamColumnCtx c, double yInner, XYZ n, double td, double pr, bool welds, int kf,
            IList<(double, double)> frontGaps, ConnectionRecord rec, List<string> notes, bool cap = false)
        {
            var (lo, hi) = Across(c);
            FamilyInstance pl;
            try { pl = Plate(doc, c, -c.ColDepthN - pr, pr, lo - pr, hi + pr, yInner, n, td, c.PlumbCut); }
            catch (Exception ex) { Log.Write("Through diaphragm: " + ex); notes.Add("diaphragm: " + ex.Message); return null; }
            rec.Parts.Add(pl.Id);
            doc.Regenerate();
            if (c.Round) OctagonBack(doc, c, pl, -c.ColDepthN - pr, lo - pr, hi + pr, c.ColRadius + pr, yInner, n, td, notes);
            if (!cap) CutOrHole(doc, c, pl, td);   // cap: the column ends under this plate (T6)
            if (welds)
            {
                double up = n.DotProduct(c.V) > 0 ? 1 : -1;
                if (!cap) RingWelds(doc, c, yInner + up * td, n, w => pl, kf, true, null, rec, notes);         // outer face: all round
                RingWelds(doc, c, yInner, -n, w => pl, kf, true, frontGaps, rec, notes);              // inner face (beam side)
            }
            return pl;
        }

        /// <summary>Through diaphragm: the column is cut by it; if Revit cannot cut this column family, the diaphragm gets the
        /// hole of the tube instead (the tube then looks continuous through it; the plate is the same in the schedules less the hole).</summary>
        public static void CutOrHole(Document doc, BeamColumnCtx c, FamilyInstance pl, double td)
        {
            if (BeamColumnAnalysis.CutColumn(doc, c, pl, "diaphragm", false)) return;
            if (HoleForTube(doc, c, pl, td))
                Flow.Warnings.Add("Revit could not cut this column by the through diaphragm: the diaphragm is modelled with the hole of the tube (the tube looks continuous).");
        }

        /// <summary>Butt weld of a beam, stub or haunch flange (thickness tf) to the edge of a through diaphragm (x = pr): fills the root
        /// gap over the full flange width and thickness.</summary>
        public static void FlangeToDiaphragm(Document doc, BeamColumnCtx c, Element dia, double yOuter, XYZ outward, double pr, double fLo, double fHi, double root, double tf, bool site, ConnectionRecord rec, List<string> notes)
        {
            if (dia == null || fHi - fLo < 10) return;
            try
            {
                var w = Place.WeldButt(doc, dia, At(c, pr, fLo, yOuter), c.Right, Out(c), -outward, fHi - fLo, root, tf, site);
                if (w == null) notes.Add("butt weld: the weld family " + Ook.Steel.Core.Families.WeldButtFamily.Name(Ook.Steel.Core.Families.WeldButtFamily.Size(root, tf)) + " is not loaded");
                else rec.Parts.Add(w.Id);
            }
            catch (Exception ex) { Log.Write("Flange to diaphragm weld: " + ex.Message); notes.Add(ex.Message); }
        }

        // ---------- several beams at one level (TubeMulti: S1m–S3m, C1m–C3m) ----------
        // Positions in the frame of the first beam c (x, r, y as above). The other beams frame into the walls
        // 0 front (the face of c), 1 back, 2 low-r side, 3 high-r side, always at 90° to each other.

        /// <summary>Wall of the tube (in the frame of c) that the beam of cj frames into: 0 front, 1 back, 2 low r, 3 high r.</summary>
        public static int WallOf(BeamColumnCtx c, BeamColumnCtx cj)
        {
            double fx = cj.N.DotProduct(Out(c)), fr = cj.N.DotProduct(c.Right);
            return Math.Abs(fx) >= Math.Abs(fr) ? (fx > 0 ? 0 : 1) : (fr < 0 ? 2 : 3);
        }
        /// <summary>Round tube: angle (radians) of the point the beam of cj frames into, in the angle frame of c (TubeWeldArc).</summary>
        public static double AngleOf(BeamColumnCtx c, BeamColumnCtx cj) => Math.Atan2(cj.N.DotProduct(c.ColA), cj.N.DotProduct(c.N));
        /// <summary>A world point in the frame of c: (x, r) in mm.</summary>
        public static (double x, double r) InFrame(BeamColumnCtx c, XYZ p) => (U.Mm((p - c.Pc).DotProduct(Out(c))), U.Mm((p - c.Pc).DotProduct(c.Right)));
        /// <summary>Tube centre in the frame of c (x, r).</summary>
        public static (double x, double r) Centre(BeamColumnCtx c)
        {
            if (c.Round) return (-c.ColRadius, RoundCentre(c));
            var (lo, hi) = Across(c);
            return (-c.ColDepthN / 2, (lo + hi) / 2);
        }

        /// <summary>Round tube, C1m: half widths of the flange plate arm at the ring edge (x = hr), from the tube centre across
        /// the beam (lo side, hi side): the lines tangent to the ring circle R + hr through the far corners of the flange
        /// plate fLo..fHi at x = Lp (as RingRound), at most R + hr.</summary>
        public static (double lo, double hi) RoundArmHalf(BeamColumnCtx c, double hr, double Lp, double fLo, double fHi)
        {
            double R = c.ColRadius, m = RoundCentre(c), rho = R + hr, uP = Lp + R;
            double H(double wP)
            {
                if (wP <= 0 || uP <= rho + 1 || uP * uP + wP * wP <= rho * rho + 1) return wP;
                double k = (wP * uP - rho * Math.Sqrt(uP * uP + wP * wP - rho * rho)) / (uP * uP - rho * rho);
                if (k > -1e-6) return wP;
                return Math.Min(rho, wP + k * (rho - uP));
            }
            return (H(m - fLo), H(fHi - m));
        }

        /// <summary>Round tube, C1m: the flange plate arm of one beam, from the edge of the central ring (x = hr) to x = Lp,
        /// tapering from RoundArmHalf at the ring to the flange plate fLo..fHi at its end. Butt welded to the ring in the shop.</summary>
        public static FamilyInstance RoundArm(Document doc, BeamColumnCtx c, double y, XYZ n, double t, double hr, double Lp, double fLo, double fHi, List<string> notes)
        {
            double m = RoundCentre(c);
            var (hl, hh) = RoundArmHalf(c, hr, Lp, fLo, fHi);
            double rLo = Math.Min(m - hl, fLo), rHi = Math.Max(m + hh, fHi);
            var pl = Plate(doc, c, hr, Lp, rLo, rHi, y, n, t);
            doc.Regenerate();
            double up = n.DotProduct(c.V) > 0 ? 1 : -1;
            foreach (var (r, leg) in new[] { (rLo, fLo - rLo), (rHi, rHi - fHi) })
            {
                if (leg < 3 || Lp - hr < 10) continue;
                try { Place.Chamfer(doc, pl, At(c, Lp, r, y + up * t / 2), -Out(c), Lp - hr, leg); }
                catch (Exception ex) { Log.Write("Diaphragm arm taper: " + ex.Message); notes.Add("diaphragm arm taper: " + ex.Message); }
            }
            return pl;
        }

        /// <summary>Square tube, S1m: the pieces of the external diaphragm on the walls without a beam (in the plane at height y,
        /// thickness toward n). The walls of one axis carry the corner squares: front/back (wideFrontBack) or the sides.
        /// arm[wall]: the flange plate piece a beam made on that wall (null = none). Returns the piece on every wall.</summary>
        public static Element[] SquareRingPieces(Document doc, BeamColumnCtx c, double y, XYZ n, double t, double hr, bool wideFrontBack, Element[] arm,
            ConnectionRecord rec, List<string> notes)
        {
            var (lo, hi) = Across(c);
            double D = c.ColDepthN;
            var box = wideFrontBack
                ? new[] { (0.0, hr, lo - hr, hi + hr), (-D - hr, -D, lo - hr, hi + hr), (-D, 0.0, lo - hr, lo), (-D, 0.0, hi, hi + hr) }
                : new[] { (0.0, hr, lo, hi), (-D - hr, -D, lo, hi), (-D - hr, hr, lo - hr, lo), (-D - hr, hr, hi, hi + hr) };
            var res = new Element[4];
            for (int w = 0; w < 4; w++)
            {
                if (arm[w] != null) { res[w] = arm[w]; continue; }
                var (x0, x1, r0, r1) = box[w];
                try { var e = Plate(doc, c, x0, x1, r0, r1, y, n, t, true); rec.Parts.Add(e.Id); res[w] = e; }
                catch (Exception ex) { Log.Write("Diaphragm piece: " + ex); notes.Add("diaphragm piece: " + ex.Message); }
            }
            doc.Regenerate();
            return res;
        }

        // ---------- checks shared by S1–S3 ----------
        /// <summary>One-sided rigid tube subtypes: other beams at this level of the tube (their diaphragms would clash).</summary>
        static void OtherBeams(List<Check> L, BeamColumnCtx c)
        {
            if (c.Node != null || c.SameLevel.Count == 0) return;
            L.Add(new Check(Severity.Warning, $"Other beams frame into the tube at this level ({string.Join(", ", c.SameLevel.Select(Ids.Value))}): use the subtype for beams on 2–4 sides (one connection for all beams), otherwise the diaphragms clash"));
        }

        /// <summary>Through diaphragms: proportions and fit of the beam (or stub) flange. tf: flange thickness at the diaphragm.</summary>
        public static void ThroughChecks(List<Check> L, BeamColumnCtx c, double td, double pr, double tf, bool welds, double kfd)
        {
            var (lo, hi) = Across(c); var (fl, fh) = Flange(c);
            OtherBeams(L, c);
            L.Add(Check.Rule(td >= tf - 1e-6, Severity.Warning, $"Diaphragm t = {U.F(td)} ≥ flange t = {U.F(tf)}"));
            if (td >= tf - 1e-6) L.Add(Check.Rule(td >= tf + ExtraT - 1e-6 || td >= BeamColumnAnalysis.Thicknesses.Max(), Severity.Info, $"Diaphragm t = {U.F(td)} ≥ flange t + 6 = {U.F(tf + ExtraT)} (usual, room for fit-up errors)"));
            L.Add(Check.Rule(fl >= lo - pr - 1e-6 && fh <= hi + pr + 1e-6, Severity.Error, $"Beam flange within the diaphragm width {U.F(hi - lo + 2 * pr)} (increase the projection a)"));
            L.Add(Check.Rule(pr >= 20 - 1e-6, Severity.Warning, $"Diaphragm projection beyond the tube a = {U.F(pr)} ≥ 20 (usual 25–30: room for the welds of the tube and of the flange)"));
            if (welds)
            {
                L.Add(Check.Rule(pr >= kfd + 5 - 1e-6, Severity.Error, $"Diaphragm projection a = {U.F(pr)} ≥ kf + 5 = {U.F(kfd + 5)} (tube-to-diaphragm weld)"));
                Detailing.FilletWeld(L, "Tube to diaphragm weld", kfd, td, c.ColFaceTf, WeldRun(c));
            }
            RoundWall(L, c);
            L.Add(new Check(Severity.Info, $"Through diaphragms: the tube is cut at the diaphragms and welded to them all round in the shop (t0 = {U.F(c.ColFaceTf)})"));
            L.Add(new Check(Severity.Info, "Diaphragm resistance is not calculated: check it by calculation (CIDECT Design Guide 9)"));
        }

        /// <summary>Length of the tube-to-diaphragm weld used in the weld checks: the shortest flat run (box) or the circumference (round).</summary>
        static double WeldRun(BeamColumnCtx c) => c.Round ? 2 * Math.PI * c.ColRadius : Math.Min(c.ColFaceB, c.ColDepthN) - 2 * CornerR(c);

        /// <summary>Checks of the root gap between a flange and the diaphragm edge.</summary>
        public static void RootChecks(List<Check> L, double root, bool welds)
        {
            L.Add(Check.Rule(root <= 10 + 1e-6, Severity.Warning, $"Weld root gap {U.F(root)} ≤ 10"));
            L.Add(Check.Rule(root >= 2 - 1e-6, welds ? Severity.Error : Severity.Warning, $"Weld root gap {U.F(root)} ≥ 2"));
            if (welds) L.Add(new Check(Severity.Info, "Flanges to the diaphragm edges: full penetration butt welds, modelled as a flat seam in the root gap (backing bar and web access holes on the drawing)"));
        }

        /// <summary>Default fin plate between lo and hi (mm from the beam line, free zone): fewer rows, then smaller edge distances and pitch
        /// (down to the EN 1993-1-8 minimum) until it fits, then centred. Leaves the values alone when the plate already fits.
        /// False: no two bolts fit.</summary>
        public static bool FitFin(ParamSet p, double yTop, double lo, double hi, bool centre = false)
        {
            double d0 = Detailing.D0(BeamColumnAnalysis.BoltD(p));
            double H() => Math.Ceiling(2 * p.D("e1") + (p.I("rows") - 1) * p.D("p1") - 0.01);
            double Top() => yTop - p.D("top");
            if (!centre && Top() <= hi + 1e-6 && Top() - H() >= lo - 1e-6) return true;
            double room = hi - lo - 0.5;   // "top" is rounded to 0.5 mm
            while (H() > room && p.I("rows") > 2) p.Set("rows", p.I("rows") - 1);
            double eMin = Math.Ceiling(1.2 * d0), eDbn = Math.Ceiling(Detailing.Cut * d0), pMin = 2.2 * d0;   // the pitch stays a multiple of 5 mm (Pavel 2026-12-23)
            double Less(double v) => Math.Ceiling(v / 5 - 1e-6) * 5 - 5;
            while (H() > room && p.D("e1") - 1 >= eDbn) p.Set("e1", p.D("e1") - 1);
            while (H() > room && Less(p.D("p1")) >= pMin - 1e-6) p.Set("p1", Less(p.D("p1")));
            while (H() > room && p.D("e1") - 1 >= eMin) p.Set("e1", p.D("e1") - 1);
            p.Set("top", Math.Round((yTop - (lo + hi) / 2 - H() / 2) * 2) / 2);
            return H() <= room;
        }

        /// <summary>Round tube wall slenderness (EN 1993-1-8 Table 7.1, CHS chord range of validity).</summary>
        static void RoundWall(List<Check> L, BeamColumnCtx c)
        {
            if (!c.Round) return;
            double d0 = 2 * c.ColRadius, t0 = c.ColFaceTf;
            L.Add(Check.Rule(d0 <= 50 * t0 + 1e-6, Severity.Warning, $"Tube wall slenderness d0/t0 = {U.F(d0 / t0)} ≤ 50 (EN 1993-1-8 Table 7.1, range of validity)"));
        }

        /// <summary>Default ring width of an external diaphragm (Pavel 2026-12-21: larger plates): max(75, 0.3·b0),
        /// on a round tube not over 0.35·d0 (and not under 50).</summary>
        public static double DefaultRing(BeamColumnCtx c)
        {
            double b0 = Math.Max(c.ColFaceB, c.ColDepthN), hr = U.Ceil5(Math.Max(75, 0.3 * b0));
            if (c.Round) hr = Math.Max(50, Math.Min(hr, Math.Floor(0.35 * b0 / 5) * 5));
            return hr;
        }

        /// <summary>External diaphragm (ring) of width hr around the tube.</summary>
        public static void ExternalChecks(List<Check> L, BeamColumnCtx c, double hr, double td, double tf, bool welds, double kfd)
        {
            double b0 = Math.Max(c.ColFaceB, c.ColDepthN);
            OtherBeams(L, c);
            if (c.Round) L.Add(Check.Rule(hr <= 0.35 * b0 + 1e-6, Severity.Warning, $"Diaphragm ring width hr = {U.F(hr)} ≤ 0.35·d0 = {U.F(0.35 * b0)} (usual proportion)"));
            L.Add(Check.Rule(hr >= Math.Max(50, U.Ceil5(0.2 * b0)) - 1e-6, Severity.Warning, $"Diaphragm ring width hr = {U.F(hr)} ≥ max(50, 0.2·b0) = {U.F(Math.Max(50, U.Ceil5(0.2 * b0)))} (usual proportion)"));
            L.Add(Check.Rule(td >= tf - 1e-6, Severity.Warning, $"Diaphragm t = {U.F(td)} ≥ beam flange t = {U.F(tf)}"));
            if (welds)
            {
                Detailing.FilletWeld(L, "Diaphragm to tube weld", kfd, td, c.ColFaceTf, WeldRun(c));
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
