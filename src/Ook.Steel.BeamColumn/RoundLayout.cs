using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Round tube with beams on several sides at any angle in plan (C1m–C3m): the shared diaphragm plate of a level is a polygon round the
    /// tube (Pavel 2026-12-25: before it was a square with four cut corners, with beams at unequal angles sharp corners stayed between them). Every
    /// beam butts an edge of its own, square to it at R + a (a = projection pr, or ring width hr); between two beams the edges touch the circle
    /// R + a, as an octagon does, or join the ends of the two beam edges when the beams stand close. At C1m a beam edge is exactly as wide as the
    /// arm there and its neighbours go on with the sides of the arm. The distance grows (5 mm steps) until every beam has room for its edge.
    /// Built as a rectangle turned to one of the beams (Ref) with up to four corner cuts of the plate family; the other cuts are made by plane.
    /// Coordinates: u along Ref.N (out of the tube toward the Ref beam), w along Ref.Right, both from the tube centre, mm.</summary>
    public class RoundLayout
    {
        public int Ref;                 // beam whose frame the rectangle follows
        public double H;                // distance of the beam edges from the tube centre
        public double[] D;              // the same per beam (R + projection)
        RoundPolygon _p;
        /// <summary>Cuts that the plate family cannot make: they need the cutter family.</summary>
        public int PlaneCuts => _p?.Planes.Count ?? 0;
        public string Error;
        const double SideTolDeg = 1; internal const double Margin = 5;
        const double Rad = Math.PI / 180;

        /// <summary>Unit direction (u, w) of a vector in the frame of cR.</summary>
        static (double u, double w) Dir(BeamColumnCtx cR, XYZ v) { var h = v - cR.Up * v.DotProduct(cR.Up); return (h.DotProduct(cR.N), h.DotProduct(cR.Right)); }

        /// <summary>True if a square plate turned to some beam would give every beam a side or corner of its own (checked when the members are picked):
        /// beams closer together are refused.</summary>
        public static bool SlotsExist(List<BeamColumnCtx> C)
        {
            bool Fits(BeamColumnCtx cR)
            {
                var slots = C.Select(c =>
                {
                    var (du, dw) = Dir(cR, c.N); double f = Math.Atan2(dw, du) / Rad, q = Math.Round(f / 90) * 90;
                    return Math.Abs(f - q) <= SideTolDeg ? (((int)Math.Round(q / 90) % 4 + 4) % 4) : 4 + Array.IndexOf(RoundPolygon.Corners, (du > 0 ? 1 : -1, dw > 0 ? 1 : -1));
                }).ToList();
                return slots.Distinct().Count() == slots.Count;
            }
            return C.Any(Fits);
        }

        /// <summary>Plans the plate. a: projection beyond the tube (pr) or ring width (hr). range(j, D): what must butt the edge of beam j when its edge is
        /// D from the centre, across the beam (along its Right) from the centre line parallel to it. exact (C1m): the edge is just as wide.</summary>
        public static RoundLayout Plan(List<BeamColumnCtx> C, double R, double a, Func<int, double, (double lo, double hi)> range, bool exact = false)
        {
            // angles in the frame of the first beam
            var deg = C.Select(c => { var (u, w) = Dir(C[0], c.N); double f = Math.Atan2(w, u) / Rad; return f < -1e-6 ? f + 360 : f; }).ToArray();
            // Right of a beam runs toward growing angles?
            var turn = C.Select((c, j) => { var (u, w) = Dir(C[0], c.Right); return -Math.Sin(deg[j] * Rad) * u + Math.Cos(deg[j] * Rad) * w > 0; }).ToArray();
            for (double D0 = R + a; D0 <= R + a + 400 + 1e-6; D0 += 5)
            {
                var beams = C.Select((c, j) => { var (lo, hi) = range(j, D0); double m = exact ? 0 : Margin; return (deg[j], before: Math.Max(0, (turn[j] ? -lo : hi) + m), after: Math.Max(0, (turn[j] ? hi : -lo) + m)); }).ToList();
                var edges = RoundPolygon.Of(beams, D0, exact); if (edges == null) continue;
                RoundLayout best = null;
                for (int k = 0; k < C.Count; k++)
                {
                    var lay = new RoundLayout { Ref = k, H = D0, D = C.Select(_ => D0).ToArray() };
                    // the frame of beam k: its Right may run the other way round than that of the first beam
                    var own = edges.Select(e => (turn[k] == turn[0] ? e.deg - deg[k] : deg[k] - e.deg, e.h)).ToList(); if (turn[k] != turn[0]) own.Reverse();
                    lay._p = new RoundPolygon(own);
                    if (best == null || lay.PlaneCuts < best.PlaneCuts || lay.PlaneCuts == best.PlaneCuts && lay._p.Area < best._p.Area - 1) best = lay;
                }
                return best;
            }
            return new RoundLayout { Error = "Beams too close to each other in plan: no straight diaphragm edge for each beam", D = new double[C.Count] };
        }

        /// <summary>Builds the plate of the plan at height y (in the frame of the Ref beam, thickness t toward n). hole: cut the hole
        /// for the tube (external ring), else the column is cut by the plate (through diaphragm); cap: neither, the column ends under it.</summary>
        public FamilyInstance Build(Document doc, BeamColumnCtx cR, double y, XYZ n, double t, bool hole, List<string> notes, bool cap = false)
        {
            double R = cR.ColRadius, m = TubeDiaphragm.RoundCentre(cR);
            var pl = TubeDiaphragm.Plate(doc, cR, -R + _p.U0, -R + _p.U1, m + _p.W0, m + _p.W1, y, n, t, true);
            doc.Regenerate();
            double up = n.DotProduct(cR.V) > 0 ? 1 : -1; XYZ At(double u, double w) => TubeDiaphragm.At(cR, -R + u, m + w, y + up * t / 2);
            for (int ci = 0; ci < 4; ci++)
            {
                if (_p.Legs[ci] == null) continue;
                var (su, sw) = RoundPolygon.Corners[ci]; var (legW, legU) = _p.Legs[ci].Value;
                try { Place.Chamfer(doc, pl, At(su > 0 ? _p.U1 : _p.U0, sw > 0 ? _p.W1 : _p.W0), cR.Right, legW, legU); }
                catch (Exception ex) { Log.Write("Diaphragm chamfer: " + ex.Message); notes.Add("diaphragm chamfer: " + ex.Message); }
            }
            foreach (var (deg, h) in _p.Planes)
            {
                var o = At(0, 0); double c = Math.Cos(deg * Rad), s = Math.Sin(deg * Rad); var p = At(h * c, h * s); var off = (p - o).Normalize();
                if (!Place.CutByPlane(doc, pl, p, off, cR.Up.CrossProduct(off).Normalize(), false)) notes.Add("diaphragm chamfer: Revit did not cut the plate");
            }
            if (hole || cap) TubeDiaphragm.HoleOrCap(doc, cR, pl, t, cap);
            else TubeDiaphragm.CutOrHole(doc, cR, pl, t);
            return pl;
        }
    }
}
