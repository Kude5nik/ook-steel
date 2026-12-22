using Ook.Steel.Core.UI;
/// <summary>Side subtypes that do not take a sloped beam yet, drawn with one (question of Pavel 2026-12-22; side view only).</summary>
static class SlopeProposals
{
    static readonly Ink3 P = Sketch.Plate;
    const double L = 60, F = 130, Yt = 80, H = 72; const double M = 0.21; // 12 degrees
    static double Y(double x, double y0, double x0 = F, double m = M) => y0 - m * (x - x0);
    static Sketch Col(MemberKind k, bool web = false)
    {
        var s = Sketch.Plain().Mem(web ? 88 : L, 10, web ? 42 : F - L, 200, k);
        if (web) return s.MemLine(122, 10, 122, 210, k);
        bool t = k != MemberKind.ColumnI; return s.MemLine(L + 8, 10, L + 8, 210, k, t).MemLine(F - 8, 10, F - 8, 210, k, t);
    }
    static Sketch Beam(Sketch s, double x0, double x1 = 320, bool square = false, double m = M)
    {
        var (f, l) = Sketch.MemberColors(MemberKind.BeamI); double off = square ? H * m : 0;
        s.MemPoly(new[] { x0, Y(x0, Yt, F, m), x1, Y(x1, Yt, F, m), x1, Y(x1, Yt + H, F, m), x0 + off, Y(x0 + off, Yt + H, F, m) }, f, l);
        return s.MemLine(x0, Y(x0, Yt + 8, F, m), x1, Y(x1, Yt + 8, F, m), MemberKind.BeamI).MemLine(x0 + off, Y(x0 + off, Yt + H - 8, F, m), x1, Y(x1, Yt + H - 8, F, m), MemberKind.BeamI);
    }
    static Sketch Strip(Sketch s, double x0, double x1, double y, double t) => s.Poly(new[] { x0, Y(x0, y), x1, Y(x1, y), x1, Y(x1, y + t), x0, Y(x0, y + t) }, P);
    static Sketch EndPl(bool full)
    {
        var s = Beam(Col(MemberKind.ColumnI, true), F + 9);
        double a = full ? Yt - 14 : Yt + 12, b = full ? Yt + H + 10 : Yt + H - 14;
        s.Rect(F, a, 9, b - a, P, true); foreach (var y in new[] { Yt + 22, Yt + 46.0 }) s.BoltH(F + 9, 122, y, 4); return s;
    }
    static Sketch Seat()
    {
        var s = Beam(Col(MemberKind.ColumnI), F + 8); double y = Yt + H;
        Strip(s, F, F + 78, y, 9); s.Poly(new[] { F, y + 9, F + 70, Y(F + 70, y + 9), F, y + 58 }, P).Weld(F, y + 9, 6, 6);
        s.BoltV(F + 48, Y(F + 48, y - 8), Y(F + 48, y + 9), 4); return s;
    }
    static Sketch Welded()
    {
        var s = Beam(Col(MemberKind.ColumnI), F); s.Rect(L + 8, Yt, F - L - 16, 8, P, true).Rect(L + 8, Yt + H - 8, F - L - 16, 8, P, true);
        return s.Weld(F, Yt, 7, -7).Weld(F, Yt + H, 7, 7).Rect(F, Yt + 18, 44, H - 38, P, true).Dot(F + 30, Yt + 27, 4, Sketch.Bolt).Dot(F + 30, Yt + 43, 4, Sketch.Bolt);
    }
    static Sketch Stub(MemberKind k)
    {
        var s = Col(k); double e = 215, t = 8;
        // the splice plates stand square to the beam
        var (f, l) = Sketch.MemberColors(MemberKind.BeamI);
        double n = System.Math.Sqrt(1 + M * M), ux = 1 / n, uy = -M / n, vx = M / n, vy = 1 / n; // along, down across
        double[] Q(double u0, double u1, double v0, double v1) { double ox = e, oy = Y(e, Yt); double X(double u, double v) => ox + ux * u + vx * v; double Z(double u, double v) => oy + uy * u + vy * v; return new[] { X(u0, v0), Z(u0, v0), X(u1, v0), Z(u1, v0), X(u1, v1), Z(u1, v1), X(u0, v1), Z(u0, v1) }; }
        double h = H / n;
        var a = Q(-t, 90, 0, h); var b = Q(-t, 90, 8, h - 8); var c = Q(t, 90, 0, h);
        s.MemPoly(new[] { F, Yt, a[0], a[1], a[6], a[7], F, Yt + H }, f, l).MemPoly(c, f, l);
        s.MemLine(F, Yt + 8, b[0], b[1], MemberKind.BeamI).MemLine(F, Yt + H - 8, b[6], b[7], MemberKind.BeamI);
        var g = Q(t, 90, 8, h - 8); s.MemLine(g[0], g[1], g[2], g[3], MemberKind.BeamI).MemLine(g[6], g[7], g[4], g[5], MemberKind.BeamI); s.Poly(Q(-8, 0, -12, h + 12), P).Poly(Q(0, 8, -12, h + 12), P);
        foreach (var v in new[] { -6.0, 16, h - 16, h + 6 }) { var q = Q(-14, 14, v - 1.6, v + 1.6); s.Poly(q, Sketch.Bolt, 1, 1); }
        if (k == MemberKind.ColumnI) s.Rect(L + 8, Yt, F - L - 16, 8, P, true).Rect(L + 8, Yt + H - 8, F - L - 16, 8, P, true);
        else { s.Rect(L - 14, Yt, F - L + 28, 8, P, true).Rect(L - 14, Yt + H - 8, F - L + 28, 8, P, true); }
        return s.Weld(F, Yt, 6, -6).Weld(F, Yt + H, 6, 6);
    }
    public static (string, string, Sketch)[] All => new[] {
        ("s", "П2с. Короткий фланец к стенке колонны", EndPl(false)), ("s", "П7с. Фланец на всю высоту к стенке колонны", EndPl(true)),
        ("s", "П3. Столик с наклонной полкой", Seat()), ("s", "Ж3. Балка приварена к полке колонны", Welded()),
        ("s", "Ж6. Консоль с фланцевым стыком", Stub(MemberKind.ColumnI)), ("s", "ЖТ3. То же, квадратная труба", Stub(MemberKind.ColumnSquareTube)), ("s", "ЖК3. То же, круглая труба", Stub(MemberKind.ColumnRoundTube)) };
}
