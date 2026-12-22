using Ook.Steel.Core.UI;
// Proposed column cap subtypes О1–О5 (for approval; pictures move into the plugin classes once approved).
// Left: side view along the beam; right: section of the beam, looking along it at the column.
static class CapProposals
{
    static Ink3 P => Sketch.Plate; static Ink3 I => Sketch.Ink; static Ink3 B => Sketch.Bolt;
    const double Top = 34, Bot = 114, Cx = 104, Sx = 273;   // beam top / bottom, column axis in the side view and in the section
    const double L = 68, R = 140;                           // column faces in the side view

    // Column below the cap (yTop = underside of the cap) in both views.
    static Sketch Column(double yTop, bool tube)
    {
        var k = tube ? MemberKind.ColumnSquareTube : MemberKind.ColumnI;
        double t = tube ? 6 : 8;
        var s = Sketch.Plain().Mem(L, yTop, R - L, 230 - yTop, k).MemLine(L + t, yTop, L + t, 230, k, tube).MemLine(R - t, yTop, R - t, 230, k, tube);
        s.Mem(Sx - 36, yTop, 72, 230 - yTop, k);
        return tube ? s.MemLine(Sx - 30, yTop, Sx - 30, 230, k, true).MemLine(Sx + 30, yTop, Sx + 30, 230, k, true)
                    : s.MemLine(Sx - 2, yTop, Sx - 2, 230, k, true).MemLine(Sx + 2, yTop, Sx + 2, 230, k, true);
    }
    static Sketch Beam(Sketch s, double x0, double x1) =>
        s.Mem(x0, Top, x1 - x0, Bot - Top, MemberKind.BeamI).MemLine(x0, Top + 7, x1, Top + 7, MemberKind.BeamI).MemLine(x0, Bot - 7, x1, Bot - 7, MemberKind.BeamI);
    static Sketch Section(Sketch s)
    {
        var (f, l) = Sketch.MemberColors(MemberKind.BeamI);
        double a = Sx - 27, b = Sx + 27, w0 = Sx - 2.5, w1 = Sx + 2.5;
        return s.MemPoly(new double[] { a, Top, b, Top, b, Top + 7, w1, Top + 7, w1, Bot - 7, b, Bot - 7, b, Bot, a, Bot, a, Bot - 7, w0, Bot - 7, w0, Top + 7, a, Top + 7 }, f, l);
    }
    // Cap plate in both views with the welds to the column.
    static Sketch Cap(Sketch s, double x0, double x1, double y, double t)
    {
        double u = y + t;
        s.Rect(x0, y, x1 - x0, t, P, true).Rect(Sx - 42, y, 84, t, P, true);
        return s.Weld(L, u, -5, 5).Weld(R, u, 5, 5).Weld(Sx - 36, u, -5, 5).Weld(Sx + 36, u, 5, 5);
    }
    // Web stiffeners of the beam over the column walls.
    static Sketch Stiff(Sketch s, bool tube)
    {
        double t = tube ? 6 : 8;
        foreach (var x in new[] { L, R - t }) s.Rect(x, Top + 7, t, Bot - Top - 14, P, true);
        return s.Rect(Sx - 25, Top + 7, 22.5, Bot - Top - 14, P, true).Rect(Sx + 2.5, Top + 7, 22.5, Bot - Top - 14, P, true)
                .Solid(Sx - 5.5, Top + 12, 3, Bot - Top - 24, I).Solid(Sx + 2.5, Top + 12, 3, Bot - Top - 24, I);
    }
    static Sketch Bolts(Sketch s, double under, params double[] xs)
    {
        foreach (var x in xs) s.BoltV(x, Bot - 7, under, 3);
        return s.BoltV(Sx - 15, Bot - 7, under, 3).BoltV(Sx + 15, Bot - 7, under, 3);
    }

    public static Sketch Through(bool tube)
    {
        var s = Section(Beam(Column(Bot + 7, tube), -5, 212));
        Cap(s, tube ? 42 : L - 6, tube ? 166 : R + 6, Bot, 7);
        Stiff(s, tube);
        return tube ? Bolts(s, Bot + 7, 54, 154) : Bolts(s, Bot + 7, 88, 120);
    }
    public static Sketch EndOne(bool tube)
    {
        var s = Section(Beam(Column(Bot + 7, tube), tube ? 42 : L, 212));
        Cap(s, tube ? 42 : L - 6, tube ? 166 : R + 6, Bot, 7);
        Stiff(s, tube);
        return tube ? Bolts(s, Bot + 7, 54, 154) : Bolts(s, Bot + 7, 88, 120);
    }
    public static Sketch EndTwo(bool tube)
    {
        var s = Section(Beam(Beam(Column(Bot + 7, tube), -5, Cx - 4), Cx + 4, 212));
        Cap(s, tube ? 42 : L - 6, tube ? 166 : R + 6, Bot, 7);
        Stiff(s, tube);
        return tube ? Bolts(s, Bot + 7, 54, 154) : Bolts(s, Bot + 7, 88, 120);
    }
    // Bearing end plates (rib milled at the bottom) on the column axis; cap ribs on the column web below them.
    public static Sketch BearingRibs()
    {
        const double g = 6, t = 9; double y = Bot + g, u = y + t;
        var s = Beam(Beam(Column(u, false), -5, Cx - 8), Cx + 8, 212);
        Cap(s, L - 6, R + 6, y, t);
        s.Rect(Cx - 8, Top, 6.5, y - Top, P, true).Rect(Cx + 1.5, Top, 6.5, y - Top, P, true).Solid(Cx - 1.5, 76, 3, 34, P);
        s.BoltH(Cx - 8, Cx + 8, 85, 3).BoltH(Cx - 8, Cx + 8, 100, 3);
        s.Rect(78, Bot, 13, g, P, true).Rect(117, Bot, 13, g, P, true).BoltV(84.5, Bot - 7, u, 3).BoltV(123.5, Bot - 7, u, 3);
        s.Rect(Cx - 3.5, u, 7, 52, P, true).Weld(Cx - 3.5, u, -5, 5).Weld(Cx + 3.5, u, 5, 5);
        s.Rect(Sx - 27, Top, 54, y - Top, P, true); Section(s);
        s.Solid(Sx - 5.5, Top + 9, 3, Bot - Top - 18, I).Solid(Sx + 2.5, Top + 9, 3, Bot - Top - 18, I);
        s.Dot(Sx - 15, 85, 4, B).Dot(Sx + 15, 85, 4, B).Dot(Sx - 15, 100, 4, B).Dot(Sx + 15, 100, 4, B);
        return s.Rect(Sx - 32, u, 30, 52, P, true).Rect(Sx + 2, u, 30, 52, P, true).Solid(Sx - 5, u + 4, 3, 48, I).Solid(Sx + 2, u + 4, 3, 48, I);
    }
    // Rigid: thick extended cap, bolts on both sides of the column flanges (tube: outside only, ribs under the cap).
    public static Sketch Rigid(bool tube)
    {
        const double t = 11; double u = Bot + t;
        var s = Section(Beam(Column(u, tube), -5, 212));
        Cap(s, tube ? 28 : 40, tube ? 180 : 168, Bot, t);
        Stiff(s, tube);
        if (!tube) return Bolts(s, u, 51, 88, 120, 157);
        s.Tri(L, u, 34, u, L, u + 44, P).Tri(R, u, 174, u, R, u + 44, P).Rect(Sx - 3, u, 6, 44, P, true).Weld(Sx - 3, u, -5, 5).Weld(Sx + 3, u, 5, 5);
        return Bolts(s, u, 40, 57, 151, 168);
    }
    public static (string, string, Sketch)[] All => new (string, string, Sketch)[]
    {
        ("O1", "О1. Неразрезная балка на оголовке", Through(false)), ("O1t", "О1 на трубе", Through(true)),
        ("O2", "О2. Конец одной балки на оголовке", EndOne(false)), ("O2t", "О2 на трубе", EndOne(true)),
        ("O3", "О3. Концы двух балок на оголовке", EndTwo(false)), ("O3t", "О3 на трубе", EndTwo(true)),
        ("O4", "О4. Две балки с опорными рёбрами", BearingRibs()),
        ("O5", "О5. Жёсткий узел, широкая плита", Rigid(false)), ("O5t", "О5 на трубе", Rigid(true)),
    };
}
