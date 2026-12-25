using System; using System.Collections.Generic; using System.Linq; using Ook.Steel.BeamColumn;
/// <summary>Outline of the diaphragm round a tube: random beams. Every beam has its edge, nothing comes nearer to the tube than the edges, and the
/// rectangle with its corner and plane cuts gives the same outline.</summary>
static class PolyTest
{
    public static int Run(System.Text.StringBuilder sb)
    {
        var rnd = new Random(1); int bad = 0, done = 0, none = 0, planes = 0;
        void One(string name, double[] deg, double D, Func<double> half, bool exact, bool draw)
        {
            var beams = deg.Select(a => (a, half(), half())).ToList(); var e = RoundPolygon.Of(beams, D, exact); if (e == null) { none++; if (draw) Console.WriteLine(name + ": no room"); return; }
            done++; var P = RoundPolygon.Points(e); string say = null; double Rad = Math.PI / 180;
            for (int i = 0; i < e.Count; i++)
            {
                double g = e[(i + 1) % e.Count].deg - e[i].deg; if (i == e.Count - 1) g += 360; if (g <= 0 || g >= 180) say = $"edges out of order {g:0.0}";
                if (e[i].h < D - 0.01) say = "an edge nearer than D";
            }
            foreach (var (a, before, after) in beams)
                foreach (var (s, w) in new[] { (-1, before), (1, after) })
                {
                    double x = D * Math.Cos(a * Rad) - s * w * Math.Sin(a * Rad), y = D * Math.Sin(a * Rad) + s * w * Math.Cos(a * Rad);
                    double most = e.Max(q => x * Math.Cos(q.deg * Rad) + y * Math.Sin(q.deg * Rad) - q.h); if (most > 0.01) say = $"beam edge outside by {most:0.0}";
                    if (exact && P.Min(p => Math.Sqrt((p.u - x) * (p.u - x) + (p.w - y) * (p.w - y))) > 0.6 && w > 1) say = "the edge is not as wide as the arm";
                }
            foreach (var turn in deg)
            {
                var r = new RoundPolygon(e.Select(q => (q.deg - turn, q.h)).ToList()); if (turn == deg[0]) planes += r.Planes.Count;
                var cuts = r.Planes.ToList();
                for (int c = 0; c < 4; c++)
                    if (r.Legs[c] is (double lw, double lu))
                    {
                        var (su, sw) = RoundPolygon.Corners[c]; double u = su > 0 ? r.U1 : r.U0, w = sw > 0 ? r.W1 : r.W0, nu = su * lw, nw = sw * lu, l = Math.Sqrt(nu * nu + nw * nw);   // through (u, w ∓ legW) and (u ∓ legU, w)
                        cuts.Add((Math.Atan2(nw, nu) / Rad, (u * nu + (w - sw * lw) * nw) / l));
                    }
                var poly = new List<(double u, double w)> { (r.U0, r.W0), (r.U1, r.W0), (r.U1, r.W1), (r.U0, r.W1) };
                foreach (var (a, h) in cuts)
                {
                    var q = new List<(double, double)>(); double F((double u, double w) p) => p.u * Math.Cos(a * Rad) + p.w * Math.Sin(a * Rad) - h;
                    for (int i = 0; i < poly.Count; i++) { var p = poly[i]; var n = poly[(i + 1) % poly.Count]; double fp = F(p), fn = F(n); if (fp <= 0) q.Add(p); if (fp <= 0 != fn <= 0) { double k = fp / (fp - fn); q.Add((p.u + (n.u - p.u) * k, p.w + (n.w - p.w) * k)); } }
                    poly = q;
                }
                double Area(List<(double u, double w)> p) => Math.Abs(Enumerable.Range(0, p.Count).Sum(i => p[i].u * p[(i + 1) % p.Count].w - p[(i + 1) % p.Count].u * p[i].w)) / 2;
                double a0 = Area(P), a1 = Area(poly); if (Math.Abs(a0 - a1) > 1e-4 * a0 + 5) say = $"rectangle with cuts: area {a1:0} instead of {a0:0}";
            }
            if (say != null) { bad++; if (bad < 15) Console.WriteLine($"{name} [{string.Join(" ", deg.Select(x => x.ToString("0")))}] D={D:0} exact={exact}: {say}"); }
            if (!draw) return;
            Console.WriteLine($"{name}: {e.Count} edges, {string.Join(" ", deg.Select(t => new RoundPolygon(e.Select(q => (q.deg - t, q.h)).ToList()).Planes.Count))} plane cuts");
            sb.Append($"<figure><svg viewBox='-420 -420 840 840' width='300'><polygon fill='#bbb' stroke='#000' stroke-width='2' points='{string.Join(" ", P.Select(p => FormattableString.Invariant($"{p.u:0.0},{-p.w:0.0}")))}'/><circle r='177' fill='#fff' stroke='#a33' stroke-width='6'/>");
            foreach (var (a, b, c) in beams) sb.Append(FormattableString.Invariant($"<g transform='rotate({-a})'><rect x='{D}' y='{-b}' width='150' height='{b + c}' fill='#8a8' opacity='.7'/></g>"));
            sb.Append($"</svg><figcaption>{name}</figcaption></figure>");
        }
        One("C2m 0 75 170 260", new[] { 0.0, 75, 170, 260 }, 230, () => 80, false, true); One("C1m 0 75 170 260", new[] { 0.0, 75, 170, 260 }, 320, () => 150, true, true);
        One("C2m 90", new[] { 0.0, 90, 180, 270 }, 230, () => 80, false, true); One("C1m 90", new[] { 0.0, 90, 180, 270 }, 320, () => 173.1, true, true);
        One("C2m 2", new[] { 0.0, 90 }, 230, () => 80, false, true); One("C1m 2", new[] { 0.0, 180 }, 320, () => 150, true, true); One("C2m 6", new[] { 0.0, 60, 120, 180, 240, 300 }, 320, () => 80, false, true); One("C1m 3", new[] { 10.0, 130, 235 }, 270, () => 120, true, true);
        for (int i = 0; i < 20000; i++) { int n = rnd.Next(2, 7); One("random", Enumerable.Range(0, n).Select(_ => 360 * rnd.NextDouble()).OrderBy(x => x).ToArray(), 150 + 300 * rnd.NextDouble(), () => 40 + 150 * rnd.NextDouble(), i % 2 == 0, false); }
        Console.WriteLine($"outlines: {done}, beams too close: {none}, plane cuts {planes / (double)done:0.0} each, wrong: {bad}"); return bad == 0 ? 0 : 1;
    }
}
