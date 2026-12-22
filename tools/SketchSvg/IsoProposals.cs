using System;
using Ook.Steel.Core.UI;
/// <summary>Isometric cards for approval (Pavel 2026-12-23), in the colours of the part roles: О1 under a sloped beam, ЖТ2м with three beams, Ж5.</summary>
static class IsoProposals
{
    const double B = 180, Tf = 14, Tw = 9, H = 400, Top = 200;   // beam
    // О1: a sloped beam runs over the column; cap plate and column top follow the slope, stiffeners square to the beam
    static Sketch O1()
    {
        const double deg = 12, tc = 20, hc = 300; double m = Math.Tan(deg * Math.PI / 180), k = Math.Cos(deg * Math.PI / 180);
        var s = new Iso().At(hc / 2).ColumnI(hc, 300, 19, 11, -420, -tc / k + m * hc / 2, m);
        s.At(0, 0, 0, 0, deg).Plate(-172, 172, -170, 170, -tc, 0, Iso.End).BeamI(-430, 430, H, H, B, Tf, Tw);
        foreach (var x in new[] { -140.5, 140.5 })
        {
            // the wall centre meets the underside of the plate at x / k - tc * m along the beam
            double u = x / k - tc * m;
            s.Plate(u - 8, u + 8, -B / 2 + 2, -Tw / 2, Tf, H - Tf, Iso.Rib).Plate(u - 8, u + 8, Tw / 2, B / 2 - 2, Tf, H - Tf, Iso.Rib);
            s.WeldZ(u + 8, -Tw / 2, 7, -7, Tf, H - Tf);
        }
        foreach (var x in new[] { -60.0, 60 }) foreach (var y in new[] { -55.0, 55 }) s.Bolt('z', x, y, 0, Tf, -tc, 22);
        s.WeldY(150 / k - tc * m, -tc, 9, -9, -150, 150);
        return s.ToSketch();
    }
    // ЖТ2м: three beams on the through diaphragms of a square tube
    static Sketch T2m()
    {
        const double t = 20, a = 25, g = 8, zt = Top - Tf / 2, zb = -Top + Tf / 2, x0 = 150 + a + g, bo = 150 + a;
        var s = new Iso().At(150).ColumnTube(300, 12, -390, zb - t / 2).ColumnTube(300, 12, zb + t / 2, zt - t / 2).ColumnTube(300, 12, zt + t / 2, 390).At();
        foreach (var z in new[] { zb, zt }) s.Plate(-bo, bo, -bo, bo, z - t / 2, z + t / 2, Iso.Rib);
        foreach (var yaw in new[] { 0.0, -90, 180 })
        {
            s.At(0, 0, 0, yaw);
            foreach (var z in new[] { zb, zt }) s.Butt(bo, x0, -B / 2, B / 2, z - Tf / 2, z + Tf / 2).WeldY(150, z + t / 2, 10, 10, -150, 150).WeldY(150, z - t / 2, 10, -10, -150, 150);
            s.BeamI(x0, 520, Top, H, B, Tf, Tw).Plate(150, 300, -Tw / 2 - 12, -Tw / 2, -130, 130, Iso.Cover).WeldZ(150, -Tw / 2 - 12, 9, -9, -130, 130);
            foreach (var z in new[] { 80.0, 0, -80 }) s.Bolt('y', 250, 0, z, Tw / 2, -Tw / 2 - 12, 24);
        }
        return s.ToSketch();
    }
    // Ж5: end plate with a haunch below the beam
    static Sketch J5()
    {
        const double hh = 240, lh = 430, zh = -Top - hh;
        var s = new Iso().ColumnI(300, 300, 19, 11, -620, 350).BeamI(20, 640, Top, H, B, Tf, Tw).Plate(0, 20, -110, 110, zh - 35, Top + 90, Iso.End);
        foreach (var z in new[] { Top - Tf / 2, zh + 7 }) s.Plate(-281, -19, -150, -5.5, z - 8, z + 8, Iso.Rib).Plate(-281, -19, 5.5, 150, z - 8, z + 8, Iso.Rib);
        double q = 14 * Math.Sqrt(1 + hh * hh / (lh * lh));       // flange thickness measured upright
        s.PlateXZ(-B / 2, B / 2, Iso.Extension, 20, zh, 20 + lh, -Top - q, 20 + lh, -Top, 20, zh + q);
        s.PlateXZ(-5, 5, Iso.Extension, 20, zh + q, 20 + lh, -Top, 20, -Top);
        foreach (var z in new[] { Top + 50, Top - 65, 0, -Top + 65, -Top - 75, zh + 75 }) foreach (var y in new[] { -60.0, 60 }) s.Bolt('x', 0, y, z, 20, -19, 24);
        s.WeldY(20, Top, 12, 12, -B / 2, B / 2).WeldZ(20, -Tw / 2, 9, -9, -Top + Tf, Top - Tf).WeldZ(20, -5, 8, -8, zh + q, -Top);
        return s.ToSketch();
    }
    public static (string, string, Sketch)[] All => new[] { ("О1", "О1", O1()), ("ЖТ2м", "ЖТ2м", T2m()), ("Ж5", "Ж5", J5()) };
}
