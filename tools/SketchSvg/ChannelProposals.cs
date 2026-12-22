using Ook.Steel.Core.UI;
// Proposed pictures of pinned subtypes for a channel beam (for approval; not in the plugin yet).
// Left: side view from the flat back of the channel (flanges behind the web = dashed). Right: section of the beam, looking at the column.
static class ChannelProposals
{
    enum Col { Flange, Web, Tube }
    const double Top = 60, Bot = 160;                        // beam top / bottom
    const double Back = 263, Tw = 5, Tip = 301, Mid = 273;   // section: web back face, web thickness, flange tips, column axis
    static Ink3 P => Sketch.Plate; static Ink3 I => Sketch.Ink; static Ink3 B => Sketch.Bolt;
    static double Face(Col c) => c == Col.Web ? 46 : 80;     // side view: column face the connection sits on

    static Sketch Base(Col c, double beamStart)
    {
        var k = c == Col.Tube ? MemberKind.ColumnSquareTube : MemberKind.ColumnI; var b = MemberKind.BeamChannel;
        var s = Sketch.Plain().Mem(8, -5, 72, 230, k);
        if (c == Col.Flange) s.MemLine(16, -5, 16, 225, k).MemLine(72, -5, 72, 225, k);
        if (c == Col.Web) s.MemLine(42, -5, 42, 225, k, true).MemLine(46, -5, 46, 225, k, true);
        if (c == Col.Tube) s.MemLine(14, -5, 14, 225, k, true).MemLine(74, -5, 74, 225, k, true);
        s.Mem(beamStart, Top, 205 - beamStart, Bot - Top, b).MemLine(beamStart, Top + 6, 205, Top + 6, b, true).MemLine(beamStart, Bot - 6, 205, Bot - 6, b, true);
        s.Mem(224, -5, 98, 230, k);
        if (c == Col.Web) s.Mem(224, -5, 7, 230, k).Mem(315, -5, 7, 230, k);
        return s;
    }
    // Channel section with tapered flanges (UPN). Drawn over plates that lie behind it (end plates).
    static Sketch Section(Sketch s)
    {
        var (f, l) = Sketch.MemberColors(MemberKind.BeamChannel);
        double r = Back + Tw;
        var pts = new double[] { Back, Top, Tip, Top, Tip, Top + 4.5, r + 3, Top + 7.5, r, Top + 11, r, Bot - 11, r + 3, Bot - 7.5, Tip, Bot - 4.5, Tip, Bot, Back, Bot };
        s.Poly(pts, f, 1, 0);
        for (int i = 0; i < pts.Length; i += 2) { int j = (i + 2) % pts.Length; s.Line(pts[i], pts[i + 1], pts[j], pts[j + 1], l, 1.5); }
        return s;
    }
    static Sketch Fin(Col c)
    {
        double f = Face(c), x0 = c == Col.Web ? 92 : f + 9, w = x0 + 36 - f, bx = x0 + 19;
        var s = Base(c, x0).Rect(f, 73, w, 74, P, true).Solid(f, 73, 4, 74, I);
        foreach (var y in new[] { 87.0, 110, 133 }) s.Dot(bx, y, 4.5, B);
        Section(s).Rect(Back - 5, 73, 5, 74, P, true);
        foreach (var y in new[] { 87.0, 110, 133 }) s.BoltH(Back + Tw, Back - 5, y, 3.5);
        return s;
    }
    static Sketch End(Col c, bool full)
    {
        double f = Face(c), y0 = full ? Top : 73, h = full ? Bot - Top : 74, tf = c == Col.Web ? 4 : 8;
        var rows = full ? new[] { 82.0, 110, 138 } : new[] { 87.0, 110, 133 };
        var s = Base(c, f + 7).Solid(f, y0, 7, h, P).Solid(f + 7, full ? Top + 7 : y0, 3, full ? h - 14 : h, I);
        foreach (var y in rows) s.BoltH(f + 7, f - tf, y, 3.5);
        s.Rect(Mid - 39, y0, 78, h, P, true);
        Section(s).Solid(Back - 2.5, full ? Top : y0, 2.5, h, I).Solid(Back + Tw, full ? Top + 11 : y0, 2.5, full ? h - 22 : h, I);
        if (full) s.Poly(new double[] { Back + Tw + 3, Top + 7.5, Tip, Top + 4.5, Tip, Top + 7, Back + Tw + 3, Top + 10 }, I, 1, 0)
                   .Poly(new double[] { Back + Tw + 3, Bot - 7.5, Tip, Bot - 4.5, Tip, Bot - 7, Back + Tw + 3, Bot - 10 }, I, 1, 0);
        foreach (var y in rows) foreach (var x in new[] { Mid - 24, Mid + 24 }) s.Dot(x, y, 4.5, B);
        return s;
    }
    static Sketch Seat(Col c)
    {
        double f = Face(c), wx = Back + 20;
        var s = Base(c, f + 7)
            .Rect(f, Bot, 74, 9, P, true).Rect(f, Bot + 9, 60, 42, P, true).Rect(f, Top - 7, 44, 7, P, true)
            .BoltV(f + 26, Bot + 9, Bot - 6, 3.5).BoltV(f + 54, Bot + 9, Bot - 6, 3.5).BoltV(f + 26, Top - 7, Top + 6, 3.5)
            .Solid(f, Bot + 9, 3, 42, I).Weld(f, Top - 7, 5, -5);
        s.Rect(Back - 4, Bot, 46, 9, P, true).Rect(Back - 0.5, Bot + 9, 6, 42, P, true).Rect(Back - 4, Top - 7, 46, 7, P, true);
        return Section(s).BoltV(wx, Bot + 9, Bot - 6, 3.5).BoltV(wx, Top - 7, Top + 6, 3.5)
            .Weld(Back - 0.5, Bot + 9, -5, 5).Weld(Back + 5.5, Bot + 9, 5, 5);
    }
    public static (string, string, Sketch)[] All => new (string, string, Sketch)[]
    {
        ("P1", "П1. Пластина на спинке стенки, к полке колонны", Fin(Col.Flange)), ("P1s", "П1с. То же, к стенке колонны", Fin(Col.Web)), ("PT1", "ПТ1. То же, к трубе", Fin(Col.Tube)),
        ("P2", "П2. Короткий торцевой лист, к полке колонны", End(Col.Flange, false)), ("P2s", "П2с. То же, к стенке колонны", End(Col.Web, false)),
        ("P7", "П7. Торцевой лист на всю высоту, к полке колонны", End(Col.Flange, true)), ("P7s", "П7с. То же, к стенке колонны (новый)", End(Col.Web, true)),
        ("P3", "П3. Опорный столик, к полке колонны", Seat(Col.Flange)), ("P3s", "П3с. То же, к стенке колонны", Seat(Col.Web)), ("PT3", "ПТ3. То же, к трубе", Seat(Col.Tube)),
    };
}
