using System;
using System.Collections.Generic;
using System.Linq;
using Ook.Steel.Core.UI;

namespace Ook.Steel.BeamColumn
{
/// <summary>Pictures of the column cap subtypes T1–T6 (approved by Pavel 2026-12-22) and their dimension sketches. Left: side view along the
/// beam; right: section of the beam, looking along it at the column. No Revit types here (tools/SketchSvg renders them).</summary>
public static class CapSketches
{
    static Ink3 P => Sketch.Plate; static Ink3 I => Sketch.Ink; static Ink3 B => Sketch.Bolt;
    const double Top = 34, Bot = 114, Cx = 104, Sx = 273;   // beam top / bottom, column axis in the side view and in the section
    const double L = 68, R = 140;                           // column faces in the side view

    // Column below the cap (yTop = underside of the cap) in both views.
    static Sketch Column(double yTop, MemberKind k)
    {
        bool tube = k != MemberKind.ColumnI;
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

    public static Sketch Through(MemberKind k)
    {
        bool tube = k != MemberKind.ColumnI;
        var s = Section(Beam(Column(Bot + 7, k), -5, 212));
        Cap(s, tube ? 42 : L - 6, tube ? 166 : R + 6, Bot, 7);
        Stiff(s, tube);
        return tube ? Bolts(s, Bot + 7, 54, 154) : Bolts(s, Bot + 7, 88, 120);
    }
    public static Sketch EndOne(MemberKind k)
    {
        bool tube = k != MemberKind.ColumnI;
        var s = Section(Beam(Column(Bot + 7, k), tube ? 42 : L, 212));
        Cap(s, tube ? 42 : L - 6, tube ? 166 : R + 6, Bot, 7);
        Stiff(s, tube);
        return tube ? Bolts(s, Bot + 7, 54, 154) : Bolts(s, Bot + 7, 88, 120);
    }
    public static Sketch EndTwo(MemberKind k)
    {
        bool tube = k != MemberKind.ColumnI;
        var s = Section(Beam(Beam(Column(Bot + 7, k), -5, Cx - 4), Cx + 4, 212));
        Cap(s, tube ? 42 : L - 6, tube ? 166 : R + 6, Bot, 7);
        Stiff(s, tube);
        return tube ? Bolts(s, Bot + 7, 54, 154) : Bolts(s, Bot + 7, 88, 120);
    }
    // T7: two beams joined by end plates over the column axis.
    public static Sketch Joined(MemberKind k)
    {
        bool tube = k != MemberKind.ColumnI;
        var s = Beam(Beam(Column(Bot + 7, k), -5, Cx - 6), Cx + 6, 212);
        Cap(s, tube ? 42 : L - 6, tube ? 166 : R + 6, Bot, 7);
        Stiff(s, tube).Rect(Cx - 6, Top + 1, 6, Bot - Top - 1, P, true).Rect(Cx, Top + 1, 6, Bot - Top - 1, P, true);
        foreach (var y in new[] { Top + 18, Top + 34, Bot - 22 }) s.BoltH(Cx - 6, Cx + 6, y, 3);
        s.Rect(Sx - 29, Top + 1, 58, Bot - Top - 1, P, true); Section(s);
        foreach (var y in new[] { Top + 18, Top + 34, Bot - 22 }) s.Dot(Sx - 15, y, 4, B).Dot(Sx + 15, y, 4, B);
        return tube ? Bolts(s, Bot + 7, 54, 154) : Bolts(s, Bot + 7, 86, 122);
    }
    // Bearing end plates (rib milled at the bottom) on the column axis; cap ribs on the column web below them.
    public static Sketch BearingRibs()
    {
        const double g = 6, t = 9; double y = Bot + g, u = y + t;
        var s = Beam(Beam(Column(u, MemberKind.ColumnI), -5, Cx - 8), Cx + 8, 212);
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
    public static Sketch Rigid(MemberKind k)
    {
        bool tube = k != MemberKind.ColumnI; const double t = 11; double u = Bot + t;
        var s = Section(Beam(Column(u, k), -5, 212));
        Cap(s, tube ? 28 : 40, tube ? 180 : 168, Bot, t);
        Stiff(s, tube);
        if (!tube) return Bolts(s, u, 51, 88, 120, 157);
        s.Tri(L, u, 34, u, L, u + 44, P).Tri(R, u, 174, u, R, u + 44, P).Rect(Sx - 3, u, 6, 44, P, true).Weld(Sx - 3, u, -5, 5).Weld(Sx + 3, u, 5, 5);
        return Bolts(s, u, 40, 57, 151, 168);
    }
    // ---- sloped beams on the cap: everything above the column is turned by the slope about (px, Bot) ----
    static double _a, _px;
    static (double x, double y) Tr(double x, double y)
    {
        double c = Math.Cos(_a), n = Math.Sin(_a), dx = x - _px, dy = y - Bot;
        return (_px + dx * c - dy * n, Bot + dx * n + dy * c);
    }
    static double[] Q(double x, double y, double w, double h)
    {
        var (a, b) = Tr(x, y); var (c, d) = Tr(x + w, y); var (e, f) = Tr(x + w, y + h); var (g, k) = Tr(x, y + h);
        return new[] { a, b, c, d, e, f, g, k };
    }
    static void TP(Sketch s, double x, double y, double w, double h) => s.Poly(Q(x, y, w, h), P);
    static void TBolt(Sketch s, double x, double y0, double y1)
    {
        s.Poly(Q(x - 0.9, y0, 1.8, y1 - y0 + 6), B, 1, 0).Poly(Q(x - 4.8, y0 - 3.2, 9.6, 3.2), B, 1, 0).Poly(Q(x - 4.8, y1, 9.6, 3.7), B, 1, 0);
    }
    static void TBeam(Sketch s, double x0, double x1)
    {
        var (f, l) = Sketch.MemberColors(MemberKind.BeamI);
        s.MemPoly(Q(x0, Top, x1 - x0, Bot - Top), f, l);
        foreach (var y in new[] { Top + 7, Bot - 7 }) { var (a, b) = Tr(x0, y); var (c, d) = Tr(x1, y); s.MemLine(a, b, c, d, MemberKind.BeamI); }
    }
    // Column cut to the underside of the cap; yl(x) = height of the cut at x.
    static Sketch CutColumn(Func<double, double> yl, bool ridge)
    {
        var (f, l) = Sketch.MemberColors(MemberKind.ColumnI); var k = MemberKind.ColumnI;
        var s = Sketch.Plain();
        s.MemPoly(ridge ? new[] { L, yl(L), Cx, yl(Cx), R, yl(R), R, 230, L, 230 } : new[] { L, yl(L), R, yl(R), R, 230, L, 230 }, f, l);
        return s.MemLine(L + 8, yl(L + 8), L + 8, 230, k).MemLine(R - 8, yl(R - 8), R - 8, 230, k);
    }
    static Sketch SectionView(Sketch s)
    {
        const double u = Bot + 7;
        var k = MemberKind.ColumnI;
        s.Mem(Sx - 36, u, 72, 230 - u, k).MemLine(Sx - 2, u, Sx - 2, 230, k, true).MemLine(Sx + 2, u, Sx + 2, 230, k, true);
        Section(s).Rect(Sx - 42, Bot, 84, 7, P, true).Weld(Sx - 36, u, -5, 5).Weld(Sx + 36, u, 5, 5);
        s.Rect(Sx - 25, Top + 7, 22.5, Bot - Top - 14, P, true).Rect(Sx + 2.5, Top + 7, 22.5, Bot - Top - 14, P, true)
         .Solid(Sx - 5.5, Top + 12, 3, Bot - Top - 24, I).Solid(Sx + 2.5, Top + 12, 3, Bot - Top - 24, I);
        return s.BoltV(Sx - 15, Bot - 7, u, 3).BoltV(Sx + 15, Bot - 7, u, 3);
    }
    // Cap plate and column cut follow the beam slope. up = the beam rises to the right; end = the beam ends on the column.
    public static Sketch Sloped(bool up, bool end)
    {
        _a = (up ? -9 : 9) * Math.PI / 180; _px = Cx;
        double t = Math.Tan(_a), c = Math.Cos(_a);
        var s = CutColumn(x => Bot + 7 / c + (x - Cx) * t, false);
        TBeam(s, end ? L - 2 : -5, 212);
        TP(s, L - 8, Bot, R - L + 16, 7);
        TP(s, L, Top + 7, 8, Bot - Top - 14); TP(s, R - 8, Top + 7, 8, Bot - Top - 14);
        TBolt(s, 88, Bot - 7, Bot + 7); TBolt(s, 120, Bot - 7, Bot + 7);
        s.Weld(L, Bot + 7 / c + (L - Cx) * t, -5, 6).Weld(R, Bot + 7 / c + (R - Cx) * t, 5, 6);
        return SectionView(s);
    }
    // Two beams on two cap plates that meet on the column axis: ridge (both fall away) or valley (both rise).
    public static Sketch Ridge(bool ridge, bool joined = false)
    {
        double g = (ridge ? 9 : -9) * Math.PI / 180, t = Math.Tan(g), c = Math.Cos(g);
        var s = CutColumn(x => Bot + 7 / c + Math.Abs(x - Cx) * t, true);
        _px = Cx;
        foreach (int d in new[] { -1, 1 })
        {
            _a = d * g;
            double gap = joined ? 0 : ridge ? 5 : 17;   // valley: the tops of the beams lean toward each other
            double x0 = d > 0 ? Cx + gap : -5, x1 = d > 0 ? 212 : Cx - gap;
            if (joined)
            {
                // plumb cut at the end plate
                double Y(double x, double y0) => Tr(Cx, y0).y + (x - Tr(Cx, y0).x) * d * t; double xe = Cx + d * 6, xo = d > 0 ? 212 : -5; var (f, l) = Sketch.MemberColors(MemberKind.BeamI);
                s.MemPoly(new[] { xe, Y(xe, Top), xo, Y(xo, Top), xo, Y(xo, Bot), xe, Y(xe, Bot) }, f, l).MemLine(xe, Y(xe, Top + 7), xo, Y(xo, Top + 7), MemberKind.BeamI).MemLine(xe, Y(xe, Bot - 7), xo, Y(xo, Bot - 7), MemberKind.BeamI);
                s.Rect(d > 0 ? Cx : Cx - 6, Y(xe, Top) + 1, 6, Bot - Y(xe, Top) - 1, P, true);
            }
            else TBeam(s, x0, x1);
            TP(s, d > 0 ? Cx : L - 8, Bot, R - Cx + 8, 7);
            TP(s, d > 0 ? R - 8 : L, Top + 7, 8, Bot - Top - 14);
            double bx = Cx + d * (ridge && !joined ? 17 : 23.5);
            TBolt(s, bx, Bot - 7, Bot + 7);
        }
        if (joined) foreach (var y in new[] { Top + 20, Top + 36, Bot - 24 }) s.BoltH(Cx - 6, Cx + 6, y, 3);
        s.Weld(L, Bot + 7 / c + (Cx - L) * t, -5, 6).Weld(R, Bot + 7 / c + (R - Cx) * t, 5, 6);
        return SectionView(s);
    }

    // ---- beam from the side at the column top (eaves): column on the left, cap plate = top stiffener in line with the beam top flange ----
    const double A = 26, F = 86;   // column faces in the side view
    const double T2 = 46, B2 = 126;   // beam top / bottom at the end plate
    static Sketch SideColumn(double topL, double topR, MemberKind k)
    {
        bool tube = k != MemberKind.ColumnI; var (f, l) = Sketch.MemberColors(k); double t = tube ? 6 : 8;
        double y(double x) => topL + (topR - topL) * (x - A) / (F - A);
        return Sketch.Plain().MemPoly(new[] { A, topL, F, topR, F, 230, A, 230 }, f, l).MemLine(A + t, y(A + t), A + t, 230, k, tube).MemLine(F - t, y(F - t), F - t, 230, k, tube);
    }
    static Sketch Shear(Sketch s, double x0, double x1, double y0, double y1, double m, bool plate)
    {
        var p = new[] { x0, y0 - m * (x0 - F), x1, y0 - m * (x1 - F), x1, y1 - m * (x1 - F), x0, y1 - m * (x0 - F) };
        var (f, l) = Sketch.MemberColors(MemberKind.BeamI);
        return plate ? s.Poly(p, P) : s.MemPoly(p, f, l);
    }
    static Sketch BeamSectionAt(Sketch s, double y0, double y1)
    {
        var (f, l) = Sketch.MemberColors(MemberKind.BeamI); double a = Sx - 24, b = Sx + 24, w0 = Sx - 2.5, w1 = Sx + 2.5;
        return s.MemPoly(new double[] { a, y0, b, y0, b, y0 + 7, w1, y0 + 7, w1, y1 - 7, b, y1 - 7, b, y1, a, y1, a, y1 - 7, w0, y1 - 7, w0, y0 + 7, a, y0 + 7 }, f, l);
    }
    // T6: rigid eaves knee, end plate with a haunch below, cap plate on the column (m = beam slope, rise away from the column).
    public static Sketch Eaves(double m)
    {
        double yb = 172, dy = m * (F - A);
        var s = SideColumn(T2 + 7 + dy, T2 + 7, MemberKind.ColumnI);
        var (_, bl) = Sketch.MemberColors(MemberKind.BeamI);
        Shear(s, F + 8, 212, T2, B2, m, false);
        s.MemLine(F + 8, T2 + 7 - m * 8, 212, T2 + 7 - m * (212 - F), MemberKind.BeamI).MemLine(F + 8, B2 - 7 - m * 8, 212, B2 - 7 - m * (212 - F), MemberKind.BeamI);
        s.Poly(new[] { A - 4, T2 + m * (F - A + 4), F, T2, F, T2 + 7, A - 4, T2 + 7 + m * (F - A + 4) }, P);      // cap plate
        double hx = 172, hy = B2 - m * (hx - F);
        s.Poly(new[] { F + 8, B2 - m * 8, hx, hy, F + 8, yb }, P).Line(F + 8, yb, hx, hy, P, 5);                   // haunch web + flange
        s.Solid(F, T2 - 10, 8, yb + 12 - T2 + 10, P);
        s.Rect(A + 8, yb - 6, F - A - 16, 7, P, true);                                                              // column stiffener
        foreach (var y in new[] { T2 + 21, T2 + 37, 144, 158 }) s.BoltH(F + 8, F - 8, y, 3);
        var k = MemberKind.ColumnI;
        s.Mem(Sx - 36, T2 + 7, 72, 230 - T2 - 7, k).Rect(Sx - 40, T2, 80, 7, P, true).Rect(Sx - 31, T2 - 10, 62, yb + 12 - T2 + 10, P, true);
        BeamSectionAt(s, T2, B2);
        s.Rect(Sx - 2.5, B2, 5, yb - B2 - 5, P, true).Rect(Sx - 24, yb - 5, 48, 6, P, true);
        s.Solid(Sx - 24, T2 + 7, 21, 3, I).Solid(Sx + 3, T2 + 7, 21, 3, I);
        foreach (var y in new[] { T2 + 21, T2 + 37, 144, 158 }) s.Dot(Sx - 14, y, 4, B).Dot(Sx + 14, y, 4, B);
        return s;
    }
    // T6 on a tube: the cap plate is the top diaphragm, a through diaphragm at the bottom flange, beam flanges welded to them.
    public static Sketch EavesTube(MemberKind k)
    {
        var s = SideColumn(T2 + 9, T2 + 9, k);   // diaphragms centred on the flanges
        s.Mem(F + 14, T2, 212 - F - 14, B2 - T2, MemberKind.BeamI).MemLine(F + 14, T2 + 7, 212, T2 + 7, MemberKind.BeamI).MemLine(F + 14, B2 - 7, 212, B2 - 7, MemberKind.BeamI);
        s.Rect(A - 10, T2 - 2, F - A + 21, 11, P, true).Rect(A - 10, B2 - 9, F - A + 21, 11, P, true);
        s.Rect(F, 62, 48, 48, P, true).Solid(F, 62, 3, 48, I).Dot(F + 36, 72, 4, B).Dot(F + 36, 86, 4, B).Dot(F + 36, 100, 4, B);
        s.Weld(A, T2 + 9, -5, 5).Weld(F, T2 + 9, 5, 5).Weld(A, B2 + 2, -5, 5).Weld(F, B2 + 2, 5, 5).Weld(A, B2 - 9, -5, -5);
        s.Solid(F + 11, T2, 3.5, 7, I).Solid(F + 11, B2 - 7, 3.5, 7, I);
        s.Mem(Sx - 36, T2 + 9, 72, 230 - T2 - 9, k).MemLine(Sx - 30, T2 + 9, Sx - 30, 230, k, true).MemLine(Sx + 30, T2 + 9, Sx + 30, 230, k, true);
        s.Rect(Sx - 44, T2 - 2, 88, 11, P, true).Rect(Sx - 44, B2 - 9, 88, 11, P, true);
        BeamSectionAt(s, T2, B2).Rect(Sx + 2.5, 62, 5, 48, P, true);
        foreach (var y in new[] { 72, 86, 100 }) s.BoltH(Sx + 7.5, Sx - 2.5, y, 3);
        return s;
    }
    // ---------------- dimension sketches ----------------
    /// <summary>T1–T5 (n = 1…5): side view, section across the beam; T1–T3 also the sloped case.</summary>
    public static IList<(string, Sketch)> Dims(int n, MemberKind k)
    {
        if (n == 4) return DimsBearing();
        bool tube = k != MemberKind.ColumnI, rigid = n == 5, joined = n == 7, two = n == 3 || joined; var b = MemberKind.BeamI;
        const double l = 110, r = 220, top = 40, bot = 120; double tf = tube ? 7 : 10, u = bot + 12, c = rigid && tube ? 78 : rigid || tube ? 50 : 16, m = 165;
        var s = Sketch.Plain().Mem(l, u, r - l, 220 - u, k).MemLine(l + tf, u, l + tf, 220, k, tube).MemLine(r - tf, u, r - tf, 220, k, tube);
        double end = tube || rigid ? c : 8;
        void Bm(double x0, double x1) => s.Mem(x0, top, x1 - x0, bot - top, b).MemLine(x0, top + 8, x1, top + 8, b).MemLine(x0, bot - 8, x1, bot - 8, b);
        double e0 = joined ? 11 : 6; if (two) { Bm(0, m - e0); Bm(m + e0, 330); } else Bm(n == 2 ? l - end : 0, 330);
        s.Rect(l - c, bot, r - l + 2 * c, 12, P, true).Weld(l, u, -6, 6).Weld(r, u, 6, 6);
        s.When("stiff", true, z => { foreach (var x in new[] { l, r - tf }) z.Rect(x, top + 8, tf, bot - top - 16, P, true); z.Tag(l + tf / 2, 80, 70, 70, "ts", "ts"); });
        double a1 = r - tf - 27, a2 = r + 27, a3 = a2 + 28;
        if (!tube) foreach (var x in new[] { a1, 2 * m - a1 }) s.BoltV(x, bot - 8, u, 3.5);
        if (tube || rigid) foreach (var x in new[] { a2, 2 * m - a2 }) s.BoltV(x, bot - 8, u, 3.5);
        if (tube && rigid)
        {
            foreach (var x in new[] { a3, 2 * m - a3 }) s.BoltV(x, bot - 8, u, 3.5);
            s.When("gus", true, z => z.Tri(l, u, l - c + 5, u, l, u + 60, P).Tri(r, u, r + c - 5, u, r, u + 60, P).PlateNo("gus", l - 16, u + 16).DimV(20, u, u + 60, "hg", "hg", l)).DimH(a2, a3, 24, "p1", "p1", bot - 12);
        }
        if (!tube) s.DimH(a1, r - tf, 24, "ai", "a1", bot - 12);
        if (tube || rigid) s.DimH(r, a2, tube && rigid ? 24 : 24, "ao", "a2", bot - 12);
        s.DimH(r, r + c, 212, "ox", "c1", u).DimV(300, bot, u, "tc", "tc", r + c);
        if (joined)
        {
            const double t = 11; s.Rect(m - t, top, t, bot - top, P, true).Rect(m, top, t, bot - top, P, true);
            s.Repeat("nt", top + 18, top + 34, 2, true, (z, v) => z.BoltH(m - t, m + t, v, 3.5), (z, v, w) => z.DimV(300, v, w, "bp", "p1", m + 20)).BoltH(m - t, m + t, bot - 22, 3.5);
            s.DimV(270, top, top + 18, "bt", "e1", m + 14).DimV(270, bot - 22, bot, "bb", "c", m + 14).DimH(m, m + t, 24, "tj", "tp", top).Tag(m + t + 3, 74, 262, 74, "kj", "kf");
        }
        else if (two) s.DimH(m - 6, m + 6, 24, "gap", "g", top);
        if (n == 2 || rigid) s.DimH(l - end, l, 24, "be", "u", n == 2 ? top : bot);
        s.Tag(r + 3, u + 4, 262, 160, "kf", "kf1");

        var q = Sketch.Plain().Mem(l, u, r - l, 220 - u, k);
        if (tube) q.MemLine(l + 7, u, l + 7, 220, k, true).MemLine(r - 7, u, r - 7, 220, k, true); else q.MemLine(m - 3, u, m - 3, 220, k, true).MemLine(m + 3, u, m + 3, 220, k, true);
        Across(q, m, top, bot, 90, 8);
        q.Rect(l - 16, bot, r - l + 32, 12, P, true).Weld(l, u, -6, 6).Weld(r, u, 6, 6);
        q.When("stiff", true, z => z.Poly(new[] { m - 43, top + 8, m - 12, top + 8, m - 4, top + 16, m - 4, bot - 16, m - 12, bot - 8, m - 43, bot - 8 }, P).Poly(new[] { m + 43, top + 8, m + 12, top + 8, m + 4, top + 16, m + 4, bot - 16, m + 12, bot - 8, m + 43, bot - 8 }, P).PlateNo("bstiff", m - 25, 80).Solid(m - 7, top + 17, 3, bot - top - 34, I).Solid(m + 4, top + 17, 3, bot - top - 34, I)
            .Tag(m + 6, 70, 250, 60, "kfs", "kf2"));
        foreach (var x in new[] { m - 27, m + 27 }) q.BoltV(x, bot - 8, u, 3.5);
        if (rigid && tube) q.When("gus", true, z => z.Rect(m - 4, u, 8, 60, P, true).Tag(m, u + 45, 250, 190, "tg", "tg"));
        q.DimH(m - 27, m + 27, 24, "g", "p2", bot - 12).DimH(r, r + 16, 212, "oy", "c2", u);
        var list = new List<(string, Sketch)> { ("Side", s), ("Across the beam", q) };
        if (joined)
        {
            var z = Sketch.Plain().Rect(m - 52, top, 104, bot - top, P, true); Across(z, m, top, bot, 90, 8).PlateNo("joint", m - 42, 84);
            z.Repeat("nt", top + 18, top + 34, 2, true, (w, v) => w.Dot(m - 27, v, 4.5, B).Dot(m + 27, v, 4.5, B)).Dot(m - 27, bot - 22, 4.5, B).Dot(m + 27, bot - 22, 4.5, B);
            z.Rect(l - 16, bot, r - l + 32, 12, P, true).Mem(l, u, r - l, 220 - u, k).DimH(m - 27, m + 27, 16, "gj", "p3", top + 18).DimH(m - 52, m + 52, 200, "bj", "bp", bot);
            list.Insert(1, ("End plates", z)); if (!tube) list.Add(("Ridge", Ridge(true, true))); return list;
        }
        if (tube) return list;   // the sloped pictures show an I-column
        if (n == 1) list.Add(("Sloped beam", Sloped(true, false)));
        if (n == 2) list.Add(("Sloped beam", Sloped(true, true)));
        if (n == 3) { list.Add(("Ridge", Ridge(true))); list.Add(("Valley", Ridge(false))); }
        return list;
    }
    static Sketch Across(Sketch s, double x, double y0, double y1, double bf, double tf)
    {
        var (f, l) = Sketch.MemberColors(MemberKind.BeamI); double a = x - bf / 2, b = x + bf / 2, w0 = x - 4, w1 = x + 4;
        return s.MemPoly(new[] { a, y0, b, y0, b, y0 + tf, w1, y0 + tf, w1, y1 - tf, b, y1 - tf, b, y1, a, y1, a, y1 - tf, w0, y1 - tf, w0, y0 + tf, a, y0 + tf }, f, l);
    }
    static IList<(string, Sketch)> DimsBearing()
    {
        const double l = 95, r = 235, m = 165, top = 30, bot = 110, g = 10, y = bot + g, u = y + 12; var k = MemberKind.ColumnI; var b = MemberKind.BeamI;
        var s = Sketch.Plain().Mem(l, u, r - l, 220 - u, k).MemLine(l + 10, u, l + 10, 220, k).MemLine(r - 10, u, r - 10, 220, k);
        foreach (var (x0, x1) in new[] { (0.0, m - 14), (m + 14, 330.0) }) s.Mem(x0, top, x1 - x0, bot - top, b).MemLine(x0, top + 8, x1, top + 8, b).MemLine(x0, bot - 8, x1, bot - 8, b);
        s.Rect(l - 15, y, r - l + 30, 12, P, true).Weld(l, u, -6, 6).Weld(r, u, 6, 6);
        s.Rect(m - 14, top, 11, y - top, P, true).Rect(m + 3, top, 11, y - top, P, true).Solid(m - 3, 62, 6, 46, P);
        s.Repeat("rows", 75, 94, 2, true, (q, v) => q.BoltH(m - 14, m + 14, v, 3.5), (q, v, w) => q.DimV(300, v, w, "bp", "p1", m + 20));
        foreach (var x in new[] { m - 38, m + 38 }) s.Rect(x - 12, bot, 24, g, P, true).BoltV(x, bot - 8, u, 3.5);
        s.Rect(m - 6, u, 12, 62, P, true).Weld(m - 6, u, -5, 5).Weld(m + 6, u, 5, 5);
        s.DimV(300, 94, bot, "bb", "c", m + 20).DimV(300, bot, y, "ar", "ar", m + 50).DimH(m + 14, m + 38, 16, "a", "a1", bot - 12).DimH(m + 3, m + 14, 16, "tr", "tr", top)
         .DimH(m - 3, m + 3, 16, "gs", "g", top).DimH(r, r + 15, 212, "ox", "c1", u).DimV(20, y, u, "tc", "tc", l - 15).DimV(55, u, u + 62, "hrc", "hr", m - 6).Tag(m, u + 40, 200, 200, "trc", "ts").Tag(l - 3, u + 4, 70, 205, "kf", "kf1");
        var q2 = Sketch.Plain().Mem(110, u, 110, 220 - u, k).MemLine(m - 3, u, m - 3, 220, k, true).MemLine(m + 3, u, m + 3, 220, k, true).Rect(m - 47, top, 94, y - top, P, true).PlateNo("bear", m - 27, 55);
        Across(q2, m, top, bot, 90, 8).Rect(94, y, 142, 12, P, true).Weld(110, u, -6, 6).Weld(220, u, 6, 6).Solid(m - 7, top + 12, 3, bot - top - 24, I).Solid(m + 4, top + 12, 3, bot - top - 24, I);
        q2.Repeat("rows", 75, 94, 2, true, (q, v) => q.Dot(m - 27, v, 4.5, B).Dot(m + 27, v, 4.5, B));
        q2.Poly(new[] { m - 3, u, m - 48, u, m - 48, u + 21, m - 18, u + 62, m - 3, u + 62 }, P).Poly(new[] { m + 3, u, m + 48, u, m + 48, u + 21, m + 18, u + 62, m + 3, u + 62 }, P).PlateNo("ribs", m - 24, u + 30).Solid(m - 6, u + 5, 3, 57, I).Solid(m + 3, u + 5, 3, 57, I);
        q2.DimH(m - 27, m + 27, 16, "g", "p2", 75).DimH(220, 236, 212, "oy", "c2", u).Tag(m + 6, 50, 250, 45, "kr", "kf").Tag(m + 5, u + 45, 262, 190, "krc", "kf2");
        return new List<(string, Sketch)> { ("Side", s), ("Across the beam", q2) };
    }
    /// <summary>T6 on an I-column: as R5, the end plate is flush at the top and the cap plate takes the place of the top stiffener.</summary>
    public static IList<(string, Sketch)> DimsEaves(IList<(string, Sketch)> endPlate)
    {
        const double l = 60, f = 130, top = 50, bot = 120, pb = 205; var k = MemberKind.ColumnI; var b = MemberKind.BeamI;
        var s = Sketch.Plain().Mem(l, top + 10, f - l, 210 - top, k).MemLine(l + 10, top + 10, l + 10, 220, k).MemLine(f - 10, top + 10, f - 10, 220, k)
            .Mem(f + 10, top, 200 - 10, bot - top, b).MemLine(f + 10, top + 8, 330, top + 8, b).MemLine(f + 10, bot - 8, 330, bot - 8, b)
            .Rect(l - 14, top, f - l + 14, 10, P, true).Weld(l, top + 10, -5, 5).Rect(f, top - 8, 10, pb - top + 8, P, true)
            .Tri(f + 10, bot, f + 10, pb - 14, 290, bot, P).PlateNo("hweb", 185, bot + 20).Rect(l + 10, pb - 14, f - l - 20, 8, P, true);
        foreach (var y in new[] { 78.0, 96, 138, 170 }) s.BoltH(f + 10, f - 10, y, 3.5);
        s.DimV(30, top, top + 10, "tc", "tc", l - 14).DimH(l - 14, l, 30, "ox", "c1", top).DimH(f, f + 10, 16, "tp", "tp", top - 8).DimH(f + 10, 290, 214, "Lh", "Lh", bot).DimV(300, bot, pb - 6, "hH", "hH", 200)
         .Tag(l + 3, top + 14, 25, 100, "kf", "kf3").Tag((l + f) / 2, pb - 10, 40, 200, "tst", "ts");
        return new List<(string, Sketch)> { ("Side", s), endPlate[0] };
    }
    /// <summary>Tick "Cap plate on the column top" of the side joints.</summary>
    /// <summary>The cap plate of a side joint. rise: slope of the picked beam away from the column (+ up), the flush plate is drawn level or along it;
    /// far: two plates meet on the column axis, slope of the other one out from the column.</summary>
    public static (string, Sketch) DimsTop(double rise = 0, bool rigid = false, int? far = null)
    {
        string flush = rigid ? "capS" : "capF", thick = rigid ? "capST" : "capT", leg = rigid ? "capSK" : "capK"; var s = Sketch.Plain();
        if (!rigid) s.When("!" + flush, true, Above); else s.When("!" + flush, false, q => Flush(q, false, false));
        if (rigid) s.When(flush + "&!capI", true, q => Flush(q, false, true)); else s.When(flush + "&!capI", false, q => Flush(q, false, true));
        s.When(flush + "&capI", false, q => Flush(q, true, true));
        return ("Cap plate", s);

        // flush with the beam top, within the column section
        void Flush(Sketch q, bool inclined, bool plate)
        {
            const double l = 90, f = 190, y = 60, tc = 12, h = 110; var k = MemberKind.ColumnI; var b = MemberKind.BeamI; var (bf, bl) = Sketch.MemberColors(b); var (cf, cl) = Sketch.MemberColors(k);
            double m = Math.Abs(rise) < 0.5 ? 0 : -Math.Sign(rise) * 0.2, i = inclined ? m : 0;           // drawing: y grows downwards
            double Beam(double x) => y + (x - f) * m; const double mid = (l + f) / 2; bool two = inclined && far != null;
            double Plate(double x) => two && x < mid ? y + (mid - f) * i - (mid - x) * 0.2 * Math.Sign(far.Value) : y + (x - f) * i;
            double t0 = plate ? tc : 0;
            q.MemPoly(two ? new[] { l, Plate(l) + t0, mid, Plate(mid) + t0, f, y + t0, f, 220, l, 220 } : new[] { l, Plate(l) + t0, f, y + t0, f, 220, l, 220 }, cf, cl).MemLine(l + 10, Plate(l + 10) + t0, l + 10, 220, k).MemLine(f - 10, Plate(f - 10) + t0, f - 10, 220, k);
            double x0 = f + 12;
            q.MemPoly(new[] { x0, Beam(x0), 330, Beam(330), 330, Beam(330) + h, x0, Beam(x0) + h }, bf, bl).MemLine(x0, Beam(x0) + 8, 330, Beam(330) + 8, b).MemLine(x0, Beam(x0) + h - 8, 330, Beam(330) + h - 8, b);
            if (!plate) return;
            if (two) q.Poly(new[] { l, Plate(l), mid, Plate(mid), mid, Plate(mid) + tc, l, Plate(l) + tc }, P).Poly(new[] { mid, Plate(mid), f, y, f, y + tc, mid, Plate(mid) + tc }, P);
            else q.Poly(new[] { l, Plate(l), f, y, f, y + tc, l, Plate(l) + tc }, P);
            q.Weld(l + 10, Plate(l + 10) + tc, 6, 6).Weld(f - 10, Plate(f - 10) + tc, -6, 6);
            q.DimV(32, Plate(l), Plate(l) + tc, thick, "tc", l).Tag(l + 13, Plate(l + 13) + tc + 3, 60, 150, leg, "kf");
        }

        void Above(Sketch q)
        {
            const double l = 90, f = 190, y = 50; var k = MemberKind.ColumnI; var b = MemberKind.BeamI;
            q.Mem(l, y + 12, f - l, 220 - y - 12, k).MemLine(l + 10, y + 12, l + 10, 220, k).MemLine(f - 10, y + 12, f - 10, 220, k)
                .Mem(f + 14, 95, 330 - f - 14, 90, b).MemLine(f + 14, 103, 330, 103, b).MemLine(f + 14, 177, 330, 177, b)
                .Rect(l - 18, y, f - l + 36, 12, P, true).Weld(l, y + 12, -6, 6).Weld(f, y + 12, 6, 6);
            q.DimV(300, y + 12, 95, "capZ", "z", f + 18).DimV(45, y, y + 12, "capT", "tc", l - 18).DimH(f, f + 18, 30, "capO", "c", y).Tag(l - 3, y + 16, 40, 110, "capK", "kf");
        }
    }

    /// <summary>The side view of a pinned joint follows the ticks "Cap plate on the column top" and "Flush with the beam top": the column ends there (Pavel 2026-12-24).</summary>
    public static IList<(string, Sketch)> Topped(string kind, IList<(string, Sketch)> views)
    {
        bool Is(string k) => kind.StartsWith("BeamColumn." + k, StringComparison.Ordinal);
        string view = Is("FinPlate") || Is("AngleCleats") ? "Front" : "Side"; if (Is("SeatAngles")) return views;   // the leg of the top angle takes the height of the picture
        var (l, r, beam, over) = view == "Front" ? (0.0, 45.0, 40.0, 16.0) : Is("EndPlateFull") ? (0, 50, 30, 6) : Is("EndPlateTube") ? (0, 50, 20, 4) : Is("EndPlate") ? (0, 50, 20, 4) : Is("BearingSeat") ? (0, 40, 30, 10) : (0.0, 40.0, 40.0, 8.0);
        var s = views.FirstOrDefault(v => v.Item1 == view).Item2; if (s == null) return views;
        void Clear(Sketch q, double y) => q.MemPoly(new[] { l - 2, -2, r + 1.5, -2, r + 1.5, y, l - 2, y }, Sketch.Background, Sketch.Background);
        s.When("cap&!capF", false, q => { Clear(q, over); q.Rect(l == 0 ? 0 : l - 8, over, r + 8 - (l == 0 ? 0 : l - 8), 7, P, true); });
        s.When("cap&capF", false, q => { Clear(q, beam); q.Rect(l, beam, r - l, 7, P, true); });
        return views;
    }
}
}
