using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Round tube with beams on several sides at any angle in plan (C1m–C3m): the shared diaphragm plate of a level is
    /// a square round the tube (Plate.rfa: rectangle + 4 corner chamfers), turned to one of the beams (Ref). A beam in line with
    /// a side of the square butts that side (edge H from the tube centre); a beam between two sides butts a corner chamfer
    /// cut square to it at R + a (a = projection pr, or ring width hr). Corners without a beam are chamfered toward an octagon,
    /// short of the beams on the sides. H grows (5 mm steps) until every corner chamfer is long enough for its beam.
    /// Coordinates: u along Ref.N (out of the tube toward the Ref beam), w along Ref.Right, both from the tube centre, mm.</summary>
    public class RoundLayout
    {
        public int Ref;                 // beam whose frame the plate follows
        public double H;                // half size of the square
        public double[] D;              // per beam: distance of its edge from the tube centre (R + projection)
        public (double legW, double legU)?[] Legs = new (double, double)?[4]; // corners (su, sw) = (+,−), (+,+), (−,−), (−,+)
        public string Error;
        public static readonly (int su, int sw)[] Corners = { (1, -1), (1, 1), (-1, -1), (-1, 1) };

        const double SideTolDeg = 1; internal const double Margin = 5;

        /// <summary>Unit direction (u, w) of a vector in the frame of cR.</summary>
        static (double u, double w) Dir(BeamColumnCtx cR, XYZ v) { var h = v - cR.Up * v.DotProduct(cR.Up); return (h.DotProduct(cR.N), h.DotProduct(cR.Right)); }

        /// <summary>Slot of each beam (0 front +u, 1 back −u, 2 −w, 3 +w; 4–7 the corners in the order of Corners) for the plate
        /// turned to beam k; null when two beams share a slot.</summary>
        static int[] Slots(List<BeamColumnCtx> C, int k)
        {
            var cR = C[k]; var res = new int[C.Count];
            for (int j = 0; j < C.Count; j++)
            {
                var (du, dw) = Dir(cR, C[j].N);
                double f = Math.Atan2(dw, du) * 180 / Math.PI, q = Math.Round(f / 90) * 90;
                if (Math.Abs(f - q) <= SideTolDeg)
                {
                    int s = ((int)Math.Round(q / 90) % 4 + 4) % 4;      // 0 → 0°, 1 → 90°, 2 → 180°, 3 → 270°
                    res[j] = s == 0 ? 0 : s == 1 ? 3 : s == 2 ? 1 : 2;
                }
                else res[j] = 4 + Array.IndexOf(Corners, (du > 0 ? 1 : -1, dw > 0 ? 1 : -1));
            }
            return res.Distinct().Count() == res.Length ? res : null;
        }

        /// <summary>True if some turn of the plate gives every beam its own side or corner (checked when the members are picked).</summary>
        public static bool SlotsExist(List<BeamColumnCtx> C) => Enumerable.Range(0, C.Count).Any(k => Slots(C, k) != null);

        /// <summary>Plans the plate. a: projection beyond the tube (pr) or ring width (hr). range(j, D): what must butt the edge
        /// of beam j when its edge is D from the centre, across the beam (along its Right) from the centre line parallel to it.</summary>
        public static RoundLayout Plan(List<BeamColumnCtx> C, double R, double a, Func<int, double, (double lo, double hi)> range)
        {
            string why = "Beams too close to each other in plan: no straight diaphragm edge for each beam";
            for (int k = 0; k < C.Count; k++)
            {
                var slots = Slots(C, k);
                if (slots == null) continue;
                var cR = C[k]; double D0 = R + a;
                for (double H = D0; H <= D0 + 400 + 1e-6; H += 5)
                {
                    var lay = new RoundLayout { Ref = k, H = H, D = new double[C.Count] };
                    var sideExt = new (double lo, double hi)?[4];
                    bool ok = true;
                    // beams on the sides: their range along the side, from the centre
                    for (int j = 0; j < C.Count && ok; j++)
                    {
                        if (slots[j] >= 4) continue;
                        lay.D[j] = H;
                        var (lo, hi) = range(j, H);
                        var (ru, rw) = Dir(cR, C[j].Right);
                        double e1 = (slots[j] <= 1 ? rw : ru) * lo, e2 = (slots[j] <= 1 ? rw : ru) * hi;
                        sideExt[slots[j]] = (Math.Min(e1, e2), Math.Max(e1, e2));
                        if (Math.Max(Math.Abs(e1), Math.Abs(e2)) > H - Margin + 1e-6) { ok = false; why = $"Beam flange or plate wider than the diaphragm side 2·{U.F(H)}"; }
                    }
                    if (!ok) continue;
                    // corners
                    double o = H * (2 - Math.Sqrt(2));
                    for (int ci = 0; ci < 4 && ok; ci++)
                    {
                        var (su, sw) = Corners[ci];
                        int front = su > 0 ? 0 : 1, side = sw > 0 ? 3 : 2;
                        double limW = sideExt[front] == null ? double.MaxValue : H - Math.Max(sw * sideExt[front].Value.lo, sw * sideExt[front].Value.hi) - Margin;
                        double limU = sideExt[side] == null ? double.MaxValue : H - Math.Max(su * sideExt[side].Value.lo, su * sideExt[side].Value.hi) - Margin;
                        int j = Array.IndexOf(slots, 4 + ci);
                        if (j < 0)
                        {
                            double lw = Math.Min(o, limW), lu = Math.Min(o, limU);
                            lw = lu = Math.Min(lw, lu);   // at 45°, as the other corners
                            if (lw >= 3) lay.Legs[ci] = (lw, lu);
                            continue;
                        }
                        // chamfer square to beam j at D0: the line p·d = D0, d = beam direction
                        lay.D[j] = D0;
                        var (du, dw) = Dir(cR, C[j].N); var (ru2, rw2) = Dir(cR, C[j].Right);
                        double s1 = Math.Abs(ru2) < 1e-9 ? double.NaN : (su * H - D0 * du) / ru2;   // meets the side u = su·H
                        double s2 = Math.Abs(rw2) < 1e-9 ? double.NaN : (sw * H - D0 * dw) / rw2;   // meets the side w = sw·H
                        if (double.IsNaN(s1) || double.IsNaN(s2)) { ok = false; break; }
                        var (lo, hi) = range(j, D0);
                        if (Math.Min(s1, s2) > lo - Margin || Math.Max(s1, s2) < hi + Margin) { ok = false; break; }
                        double legW = H - sw * (D0 * dw + rw2 * s1), legU = H - su * (D0 * du + ru2 * s2);
                        if (legW < 0.5 || legU < 0.5 || legW > 2 * H - 1 || legU > 2 * H - 1 || legW > limW + 1e-6 || legU > limU + 1e-6) { ok = false; break; }
                        lay.Legs[ci] = (legW, legU);
                    }
                    if (!ok) continue;
                    // chamfers of two corners on one side must not meet
                    double Lw(int ci) => lay.Legs[ci]?.legW ?? 0; double Lu(int ci) => lay.Legs[ci]?.legU ?? 0;
                    if (Lw(0) + Lw(1) > 2 * H - 1 || Lw(2) + Lw(3) > 2 * H - 1 || Lu(0) + Lu(2) > 2 * H - 1 || Lu(1) + Lu(3) > 2 * H - 1) continue;
                    return lay;
                }
            }
            return new RoundLayout { Error = why, D = new double[C.Count] };
        }

        /// <summary>Builds the plate of the plan at height y (in the frame of the Ref beam, thickness t toward n). hole: cut the hole
        /// for the tube (external ring), else the column is cut by the plate (through diaphragm); cap: neither, the column ends under it.</summary>
        public FamilyInstance Build(Document doc, BeamColumnCtx cR, double y, XYZ n, double t, bool hole, List<string> notes, bool cap = false)
        {
            double R = cR.ColRadius, m = TubeDiaphragm.RoundCentre(cR);
            var pl = TubeDiaphragm.Plate(doc, cR, -R - H, -R + H, m - H, m + H, y, n, t, true);
            doc.Regenerate();
            double up = n.DotProduct(cR.V) > 0 ? 1 : -1;
            for (int ci = 0; ci < 4; ci++)
            {
                if (Legs[ci] == null) continue;
                var (su, sw) = Corners[ci]; var (legW, legU) = Legs[ci].Value;
                try { Place.Chamfer(doc, pl, TubeDiaphragm.At(cR, -R + su * H, m + sw * H, y + up * t / 2), cR.Right, legW, legU); }
                catch (Exception ex) { Log.Write("Diaphragm chamfer: " + ex.Message); notes.Add("diaphragm chamfer: " + ex.Message); }
            }
            if (hole || cap) TubeDiaphragm.HoleOrCap(doc, cR, pl, t, cap);
            else TubeDiaphragm.CutOrHole(doc, cR, pl, t);
            return pl;
        }
    }
}
