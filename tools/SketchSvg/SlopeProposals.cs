using System; using System.Collections.Generic; using Ook.Steel.Core.UI;
/// <summary>Side subtypes that do not take a sloped beam yet, each drawn with a rising and a falling beam (question of Pavel 2026-12-22; side view only).</summary>
static class SlopeProposals
{
    static readonly Ink3 P = Sketch.Plate;
    const double L = 60, F = 130, Yt = 74, H = 72, Pr = 9;   // column faces, beam top at the reference point, beam height, diaphragm projection
    static double M, X0;                                      // slope (up = +), x where the beam top is at Yt
    static double Y(double x, double y0 = Yt) => y0 - M * (x - X0);
    static Sketch Col(MemberKind k, bool web = false)
    {
        var s = Sketch.Plain().Mem(web ? 88 : L, 10, web ? 42 : F - L, 200, k);
        if (web) return s.MemLine(122, 10, 122, 210, k);
        bool t = k != MemberKind.ColumnI; return s.MemLine(L + 8, 10, L + 8, 210, k, t).MemLine(F - 8, 10, F - 8, 210, k, t);
    }
    static double[] Band(double x0, double x1, double y, double t) => new[] { x0, Y(x0, y), x1, Y(x1, y), x1, Y(x1, y + t), x0, Y(x0, y + t) };
    static Sketch Beam(Sketch s, double x0, double x1 = 320)
    {
        var (f, l) = Sketch.MemberColors(MemberKind.BeamI); s.MemPoly(Band(x0, x1, Yt, H), f, l);
        foreach (var d in new[] { 8, H - 8 }) s.MemLine(x0, Y(x0, Yt + d), x1, Y(x1, Yt + d), MemberKind.BeamI);
        return s;
    }
    static Sketch Stiffeners(Sketch s) => s.Rect(L + 8, Yt, F - L - 16, 8, P, true).Rect(L + 8, Yt + H - 8, F - L - 16, 8, P, true);
    static Sketch EndPl(bool full)
    {
        var s = Beam(Col(MemberKind.ColumnI, true), F + 9);
        double a = full ? Yt - 14 : Yt + 14, b = full ? Yt + H + 14 : Yt + H - 14;
        s.Rect(F, a, 9, b - a, P, true); foreach (var y in new[] { Yt + 25, Yt + 47 }) s.BoltH(F + 9, 122, y, 4); return s;
    }
    /// <summary>Bolt square to the beam axis through (x, y); v0, v1: head and nut side, across the beam.</summary>
    static Sketch BoltN(Sketch s, double x, double y, double v0, double v1)
    {
        double n = Math.Sqrt(1 + M * M);
        double[] Q(double u, double a, double b) => new[] { x + (-u + a * M) / n, y + (a + u * M) / n, x + (u + a * M) / n, y + (a - u * M) / n, x + (u + b * M) / n, y + (b - u * M) / n, x + (-u + b * M) / n, y + (b + u * M) / n };
        return s.Poly(Q(1, v0 - 4, v1 + 7), Sketch.Bolt, 1, 1).Poly(Q(6, v0 - 4, v0), Sketch.Bolt, 1, 1).Poly(Q(6, v1, v1 + 4), Sketch.Bolt, 1, 1);
    }
    static Sketch Seat()
    {
        var s = Beam(Col(MemberKind.ColumnI), F + 8); double y = Yt + H;
        s.Poly(Band(F, F + 78, y, 9), P).Poly(new[] { F, Y(F, y + 9), F + 70, Y(F + 70, y + 9), F, y + 60 }, P).Weld(F, y, 5, -5);
        return BoltN(s, F + 48, Y(F + 48, y), -8, 9);
    }
    static Sketch Welded()
    {
        // erection plate: top and bottom edges along the beam, far edge and bolt line square to it, near edge on the column
        var s = Stiffeners(Beam(Col(MemberKind.ColumnI), F)); double x0 = F + 2.5, n = Math.Sqrt(1 + M * M), xm = F + 43, ym = Y(xm, Yt + H / 2), a = 20;
        double[] At(double u, double v) => new[] { xm + (u + v * M) / n, ym + (v - u * M) / n };
        var tr = At(0, -a); var br = At(0, a); var b1 = At(-15, -10); var b2 = At(-15, 10);
        s.Solid(F, Yt + 8, 2.5, H - 16, Sketch.Ink).Poly(new[] { x0, tr[1] + M * (tr[0] - x0), tr[0], tr[1], br[0], br[1], x0, br[1] + M * (br[0] - x0) }, P);
        s.Dot(b1[0], b1[1], 4, Sketch.Bolt).Dot(b2[0], b2[1], 4, Sketch.Bolt);
        return s.Weld(F, Yt, 7, -7).Weld(F, Yt + H, 7, 7);
    }
    /// <summary>Stub of plates welded in the shop; on a tube its flanges are butted to the edge of the through diaphragms, its web goes to the tube wall.</summary>
    static Sketch Stub(MemberKind k)
    {
        var s = Col(k); bool tube = k != MemberKind.ColumnI; const double t = 8;
        if (tube) X0 = F + Pr;
        double n = Math.Sqrt(1 + M * M), h = H / n, ex = 215, ey = Y(ex);          // the splice plates stand square to the beam
        double[] At(double u, double v) => new[] { ex + (u + v * M) / n, ey + (v - u * M) / n };
        double[] Q(double u0, double u1, double v0, double v1) { var r = new List<double>(); r.AddRange(At(u0, v0)); r.AddRange(At(u1, v0)); r.AddRange(At(u1, v1)); r.AddRange(At(u0, v1)); return r.ToArray(); }
        double[] Part(double x0, double y, double v0, double v1) { var a = At(-t, v0); var b = At(-t, v1); return new[] { x0, Y(x0, y), a[0], a[1], b[0], b[1], x0, Y(x0, y + (v1 - v0) * n) }; }
        double tf = 8 / n;
        s.Poly(tube ? new[] { F, Yt + 8, X0, Yt + 8, At(-t, tf)[0], At(-t, tf)[1], At(-t, h - tf)[0], At(-t, h - tf)[1], X0, Yt + H - 8, F, Yt + H - 8 } : Part(F, Yt + 8, tf, h - tf), P);
        s.Poly(Part(X0, Yt, 0, tf), P).Poly(Part(X0, Yt + H - 8, h - tf, h), P);
        var (f, l) = Sketch.MemberColors(MemberKind.BeamI); s.MemPoly(Q(t, 95, 0, h), f, l);
        foreach (var v in new[] { tf, h - tf }) { var g = Q(t, 95, v, v); s.MemLine(g[0], g[1], g[2], g[3], MemberKind.BeamI); }
        s.Poly(Q(-t, 0, -14, h + 14), P).Poly(Q(0, t, -14, h + 14), P);
        foreach (var v in new[] { -7.0, 17, h - 17, h + 7 }) s.Poly(Q(-14, 14, v - 1.6, v + 1.6), Sketch.Bolt, 1, 1);
        if (!tube) return Stiffeners(s).Weld(F, Yt, 6, -6).Weld(F, Yt + H, 6, 6);
        s.Rect(L - Pr, Yt, F - L + 2 * Pr, 8, P, true).Rect(L - Pr, Yt + H - 8, F - L + 2 * Pr, 8, P, true);
        return s.Solid(X0 - 1.5, Yt - 2, 4, 6, Sketch.Ink).Solid(X0 - 1.5, Yt + H - 4, 4, 6, Sketch.Ink);
    }
    public static (string, string, Sketch)[] All
    {
        get
        {
            var r = new List<(string, string, Sketch)>();
            foreach (var (name, make) in new (string, Func<Sketch>)[] {
                ("П2с. Короткий фланец к стенке колонны", () => EndPl(false)), ("П7с. Фланец на всю высоту к стенке", () => EndPl(true)), ("П3. Столик с наклонной полкой", Seat),
                ("Ж3. Балка приварена к полке колонны", Welded), ("Ж6. Консоль с фланцевым стыком", () => Stub(MemberKind.ColumnI)),
                ("ЖТ3. Консоль, квадратная труба", () => Stub(MemberKind.ColumnSquareTube)), ("ЖК3. Консоль, круглая труба", () => Stub(MemberKind.ColumnRoundTube)) })
                foreach (var (m, d) in new[] { (0.21, "вверх"), (-0.21, "вниз") }) { M = m; X0 = F; r.Add(("s", name + ": " + d, make())); }   // 12 degrees
            return r.ToArray();
        }
    }
}
