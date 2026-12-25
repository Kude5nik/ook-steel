using System;
using System.Collections.Generic;
using System.Linq;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Outline of the shared diaphragm round a tube (C1m–C3m), without Revit: used for the plate and for its picture on the cards.</summary>
    public class RoundPolygon
    {
        /// <summary>Edges in order: direction of the outward normal (degrees from u toward w) and distance from the centre.</summary>
        public readonly List<(double deg, double h)> Edges;
        /// <summary>The rectangle round the polygon.</summary>
        public readonly double U0, U1, W0, W1;
        /// <summary>Corner cuts of the plate family, in the order of Corners: legs along w and along u.</summary>
        public readonly (double legW, double legU)?[] Legs = new (double, double)?[4];
        /// <summary>The other cuts, made by plane.</summary>
        public readonly List<(double deg, double h)> Planes = new List<(double, double)>();
        public static readonly (int su, int sw)[] Corners = { (1, -1), (1, 1), (-1, -1), (-1, 1) };
        public double Area => (U1 - U0) * (W1 - W0);
        const double Rad = Math.PI / 180, Step = 50;

        /// <summary>Edges of the polygon round the circle D0, in order. beams: direction, half widths of its edge toward smaller and greater angles.
        /// Null: two beam edges cross.</summary>
        public static List<(double deg, double h)> Of(IEnumerable<(double deg, double before, double after)> beams, double D0, bool exact)
        {
            var b = beams.OrderBy(x => x.deg).ToList(); var res = new List<(double, double)>();
            for (int i = 0; i < b.Count; i++)
            {
                var p = b[i]; var q = b[(i + 1) % b.Count]; double gap = q.deg - p.deg; if (gap <= 1e-6) gap += 360;
                res.Add((p.deg, D0));
                if (gap < 179.9 && Math.Max(p.after, q.before) > D0 * Math.Tan(gap / 2 * Rad) + 1e-6) return null;
                // equal steps, all edges at the distance D0: the beam edges come out longer than needed
                int n = (int)Math.Ceiling(gap / Step - 1e-6) - 1; double step = gap / (n + 1);
                if (!exact && D0 * Math.Tan(step / 2 * Rad) >= Math.Max(p.after, q.before) - 1e-6) { for (int k = 1; k <= n; k++) res.Add((p.deg + k * step, D0)); continue; }
                // from the ends of the beam edges: along the tangents to the circle, or straight from end to end
                double f0 = p.deg + 2 * Math.Atan(p.after / D0) / Rad, f1 = p.deg + gap - 2 * Math.Atan(q.before / D0) / Rad;
                if (f1 - f0 < 1e-3)
                {
                    double pr = p.deg * Rad, qr = (p.deg + gap) * Rad;
                    double ax = D0 * Math.Cos(pr) - p.after * Math.Sin(pr), ay = D0 * Math.Sin(pr) + p.after * Math.Cos(pr), bx = D0 * Math.Cos(qr) + q.before * Math.Sin(qr), by = D0 * Math.Sin(qr) - q.before * Math.Cos(qr);
                    double l = Math.Sqrt((bx - ax) * (bx - ax) + (by - ay) * (by - ay)); if (l < 1) continue;   // the two edges meet
                    double g = Math.Atan2(-(bx - ax), by - ay) / Rad; while (g < p.deg) g += 360;
                    res.Add((g, ax * Math.Cos(g * Rad) + ay * Math.Sin(g * Rad))); continue;
                }
                int m = (int)Math.Ceiling((f1 - f0) / Step - 1e-6);
                for (int k = 0; k <= m; k++) { double f = f0 + (f1 - f0) * k / m; if (f - p.deg > 0.5 && p.deg + gap - f > 0.5) res.Add((f, D0)); }
            }
            return res;
        }

        /// <summary>Corners of the polygon between edge i and the next one.</summary>
        public static List<(double u, double w)> Points(IList<(double deg, double h)> e) => Enumerable.Range(0, e.Count).Select(i =>
        {
            var (a, ha) = e[i]; var (b, hb) = e[(i + 1) % e.Count]; double det = Math.Sin((b - a) * Rad);
            return ((ha * Math.Sin(b * Rad) - hb * Math.Sin(a * Rad)) / det, (hb * Math.Cos(a * Rad) - ha * Math.Cos(b * Rad)) / det);
        }).ToList();

        /// <summary>The rectangle round the polygon and what is cut off it: the longest edge in each corner by the plate family, the others by plane.</summary>
        public RoundPolygon(List<(double deg, double h)> edges)
        {
            Edges = edges; var P = Points(Edges); int n = P.Count;
            U0 = P.Min(p => p.u); U1 = P.Max(p => p.u); W0 = P.Min(p => p.w); W1 = P.Max(p => p.w);
            var at = new List<(double len, int ci, int i)>();
            for (int i = 0; i < n; i++)
            {
                double c = Math.Cos(Edges[i].deg * Rad), s = Math.Sin(Edges[i].deg * Rad); if (Math.Abs(c) < 2e-4 || Math.Abs(s) < 2e-4) continue;   // a side of the rectangle
                var a = P[(i + n - 1) % n]; var b = P[i];
                at.Add((Math.Sqrt((a.u - b.u) * (a.u - b.u) + (a.w - b.w) * (a.w - b.w)), Array.IndexOf(Corners, (c > 0 ? 1 : -1, s > 0 ? 1 : -1)), i));
            }
            foreach (var g in at.GroupBy(x => x.ci))
                foreach (var x in g.OrderByDescending(x => x.len))
                {
                    var (deg, h) = Edges[x.i]; double c = Math.Cos(deg * Rad), s = Math.Sin(deg * Rad), u = c > 0 ? U1 : U0, w = s > 0 ? W1 : W0;
                    double over = u * c + w * s - h, legW = over / Math.Abs(s), legU = over / Math.Abs(c); if (Math.Min(legW, legU) < 0.5) continue;
                    if (Legs[g.Key] == null && legW < W1 - W0 - 1 && legU < U1 - U0 - 1) Legs[g.Key] = (legW, legU); else Planes.Add((deg, h));
                }
        }
    }
}
