using Ook.Steel.Core.UI;
/// <summary>Isometric cards for approval (Pavel 2026-12-22): three nodes on trial.</summary>
static class IsoProposals
{
    const double B = 180, Tf = 14, Tw = 9, H = 400, Top = 200;   // beam
    // Ж1: extended end plate on the column flange, stiffeners in the column
    static Sketch J1()
    {
        var s = new Iso(38, 21).ColumnI(300, 300, 19, 11, -390, 390).BeamI(20, 480, Top, H, B, Tf, Tw).Plate(0, 20, -110, 110, -290, 290);
        foreach (var z in new[] { -193.0, 193 }) s.Plate(-281, -19, -150, -5.5, z - 8, z + 8).Plate(-281, -19, 5.5, 150, z - 8, z + 8);
        foreach (var z in new[] { 245.0, 125, -125, -245 }) foreach (var y in new[] { -60.0, 60 }) s.Bolt('x', 0, y, z, 20, -19, 24);
        s.WeldY(20, Top, 12, 12, -B / 2, B / 2).WeldY(20, -Top, 12, -12, -B / 2, B / 2).WeldZ(20, -Tw / 2, 9, -9, -165, 165);
        return s.ToSketch();
    }
    // ЖТ2: beam butt welded to through diaphragms of a square tube, web on a fin plate
    static Sketch T2()
    {
        const double t = 20, a = 25, g = 8, zt = Top - Tf / 2, zb = -Top + Tf / 2, x0 = a + g;
        var s = new Iso().ColumnTube(300, 12, -390, zb - t / 2).ColumnTube(300, 12, zb + t / 2, zt - t / 2).ColumnTube(300, 12, zt + t / 2, 390);
        foreach (var z in new[] { zb, zt })
        {
            s.Plate(-300 - a, a, -150 - a, 150 + a, z - t / 2, z + t / 2).Butt(a, x0, -B / 2, B / 2, z - Tf / 2, z + Tf / 2);
            s.WeldY(0, z + t / 2, 10, 10, -150, 150).WeldY(0, z - t / 2, 10, -10, -150, 150);
        }
        s.BeamI(x0, 510, Top, H, B, Tf, Tw).Plate(0, 150, -Tw / 2 - 12, -Tw / 2, -130, 130).WeldZ(0, -Tw / 2 - 12, 9, -9, -130, 130);
        foreach (var z in new[] { 80.0, 0, -80 }) s.Bolt('y', 100, 0, z, Tw / 2, -Tw / 2 - 12, 24);
        return s.ToSketch();
    }
    // П3: beam on a stiffened seat, top plate
    static Sketch P3()
    {
        var s = new Iso(36, 13).ColumnI(300, 300, 19, 11, -460, 330).BeamI(15, 470, Top, H, B, Tf, Tw)
            .Plate(0, 170, -110, 110, -Top - 18, -Top).PlateXZ(-7, 7, 0, -Top - 178, 20, -Top - 178, 160, -Top - 38, 160, -Top - 18, 0, -Top - 18)
            .Plate(0, 120, -75, 75, Top, Top + 10)
            .WeldY(0, Top + 10, 9, 9, -75, 75).WeldY(0, -Top - 18, 10, -10, -110, -7).WeldZ(0, -7, 9, -9, -Top - 178, -Top - 28);
        foreach (var y in new[] { -50.0, 50 }) s.Bolt('z', 100, y, 0, -Top - 18, -Top + Tf, 22).Bolt('z', 80, y, 0, Top - Tf, Top + 10, 20);
        return s.ToSketch();
    }
    public static (string, string, Sketch)[] All => new[] { ("Ж1", "Ж1", J1()), ("ЖТ2", "ЖТ2", T2()), ("П3", "П3", P3()) };
}
