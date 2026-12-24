using System.Collections.Generic;
using System.Linq;
using Ook.Steel.Core.UI;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Cards of the common nodes K1–K5 of an I column: main beams at the flanges, secondary beams at the web (approved by Pavel 2026-12-24).</summary>
    static class IsoCommon
    {
        /// <summary>The picture for the selected beams; code: K1…K5, without members the usual place (two main beams, one secondary beam, column running on).</summary>
        internal static Sketch Card(string code, CommonView c)
        {
            int k = code[1] - '0'; c = c ?? new CommonView { Ends = code == "K5s" }; bool top = c.Top || c.Roof > 0 || k == 5;
            double drop = c.Lower ? 90 : k == 2 && top ? c.Roof == 2 ? 40 : 22 : k == 4 && top ? c.Roof == 2 ? 60 : Cap : 0;
            return Draw(k, top, new V { Mains = System.Math.Max(1, System.Math.Min(2, c.Mains)), Seconds = System.Math.Max(1, System.Math.Min(2, c.Seconds)), Channel = c.Channel, Drop = drop, Roof = c.Roof, Joined = c.Joined, Ends = c.Ends, Sec = c.Falls * 8 });
        }

        const double Hc = 300, Tfc = 19, Twc = 11, Face = Hc / 2, Web = Twc / 2;             // column
        const double H = 400, B = 180, Tf = 14, Tw = 9, Top = 200, Bot = -200;               // main beam
        const double Hs = 260, Bs = 130, Tfs = 11, Tws = 8, Cap = 16;                        // secondary beam, cap plate

        internal class V { public int Mains = 2, Seconds = 1; public double Drop; public bool Channel; /* roof: 0 level, 1 both main beams fall from the column, 2 one slope through; Sec: slope of the secondary beam */ public int Roof; public bool Joined, Ends; public double Sec; }
        static double M => System.Math.Tan(Deg * System.Math.PI / 180); const double Deg = 12;

        /// <summary>k: 1 fin plates, 2 end plates, 3 rigid main + plate between the stiffeners, 4 rigid both ways, 5 main beams over the column.</summary>
        internal static Sketch Draw(int k, bool top, V v)
        {
            var s = new Iso(); double zs = Top - v.Drop, zt = top ? Top - Cap : 390;   // the cap plate is flush with the beam tops: purlins and deck pass over it (Pavel 2026-12-24)
            if (k == 5) return Over(v);
            double m = v.Roof == 2 ? M : 0, deg = v.Roof == 2 ? Deg : 0;
            // ridge: two cap plates that meet on the column axis (Pavel 2026-12-25); K4 with all beams at one height: its level flange plates close the column
            bool two = top && v.Roof == 1 && (k != 4 || v.Drop > Cap); double lift = two ? Face * M : 0;
            if (two) IsoCards.TwoTops(s, -400, -1, -1, Cap); else s.At().ColumnI(Hc, Hc, Tfc, Twc, -400, zt, false, top && m > 0 ? x => x * m : null);
            if (top && !two) s.At(0, 0, 0, 0, deg, true).Plate(-150, 150, -158, 158, Top - Cap, Top, Iso.End);
            bool rigid = k >= 3; double lower = k == 4 ? zs - Hs - 6 : Bot + Tf / 2;
            if (rigid)
            {
                Stiff(s, Bot + Tf / 2, deg); if (!top && k == 3) Stiff(s, Top - Tf / 2, deg);
                if (k == 4) { Stiff(s, lower); }
            }
            for (int i = v.Mains - 1; i >= 0; i--) Main(s, k, top, i, v);
            for (int i = v.Seconds - 1; i >= 0; i--) Second(s, k, top, i, zs, v, lower, lift);
            return s.ToSketch();
        }

        static void Stiff(Iso s, double z, double deg = 0)
        {
            s.At(0, 0, 0, 0, deg, true); foreach (var q in new[] { -1, 1 }) s.Plate(-131, 131, q < 0 ? -150 : 5.5, q < 0 ? -5.5 : 150, z - 7, z + 7, Iso.Rib);
        }

        static void Main(Iso s, int k, bool top, int i, V v)
        {
            int n = i == 0 ? -1 : 1; const double L = 400; var three = new[] { 70.0, 0, -70 };
            double sl = v.Roof == 1 ? -Deg : v.Roof == 2 ? i == 0 ? Deg : -Deg : 0;
            s.At(i == 0 ? Face : -Face, 0, v.Roof == 2 ? (i == 0 ? 1 : -1) * Face * M : 0, i * 180, sl, true);
            if (k == 1)
            {
                s.BeamI(10, L, Top, H, B, Tf, Tw);
                s.Plate(0, 115, n < 0 ? -Tw / 2 - 10 : Tw / 2, n < 0 ? -Tw / 2 : Tw / 2 + 10, -115, 115, Iso.Cover).WeldZ(0, n * (Tw / 2 + 10), 9, n * 9, -115, 115);
                foreach (var z in three) s.Bolt('y', 60, 0, z, -n * Tw / 2, n * (Tw / 2 + 10), 22);
                return;
            }
            double t = k == 2 ? 12 : 20, w = k == 2 ? 85 : 110, lo = k == 2 ? -115 : -290, hi = k == 2 ? 115 : top ? Top : 290;
            var zs = k == 2 ? three : top ? new[] { 125, 0, -125, -245.0 } : new[] { 245.0, 125, -125, -245 };
            s.Plate(0, t, -w, w, lo, hi, Iso.End).BeamI(t, L, Top, H, B, Tf, Tw).WeldZ(t, n * Tw / 2, 9, n * 9, k == 2 ? lo : Bot + Tf, k == 2 ? hi : Top - Tf);
            if (k > 2) s.WeldY(t, Top, 12, top ? -1 : 12, -B / 2, B / 2);
            foreach (var z in zs) foreach (var y in new[] { -1, 1 }) s.Bolt('x', 0, y * (k == 2 ? 50 : 60), z, t, -Tfc, 22);
        }

        static void Second(Iso s, int k, bool top, int i, double zs, V v, double lower, double lift)
        {
            // seen from the free end: the plate is on the side of the web that looks to the viewer
            int n = i == 0 ? 1 : -1; double mid = zs - Hs / 2, xb = k == 2 ? Web : 165;
            s.At(0, i == 0 ? -Web : Web, 0, i == 0 ? -90 : 90);
            double yf = v.Channel ? -40 * n : 0, near = v.Channel ? n > 0 ? 40 : -40 : n * Tws / 2, far = v.Channel ? near - n * Tws : -near;
            void Member(double x0, double x1)
            {
                if (!v.Channel) { s.BeamI(x0, x1, zs, Hs, Bs, Tfs, Tws); return; }
                // the back of the channel looks to the viewer
                s.PlateXZ(near - Tws, near, Iso.Beam, x0, zs - Hs, x1, zs - Hs, x1, zs, x0, zs);
                s.Plate(x0, x1, near - 85, near - Tws, zs - Tfs, zs, Iso.Beam).Plate(x0, x1, near - 85, near - Tws, zs - Hs, zs - Hs + Tfs, Iso.Beam);
            }
            var rows = new[] { mid + 60, mid, mid - 60 };
            if (k == 2)
            {
                double t = 12, h = 90; s.Plate(0, t, -75, 75, mid - h, mid + h, Iso.End); Member(t, 430);
                s.WeldZ(t, near, 8, n * 8, mid - h, mid + h);
                foreach (var z in rows) foreach (var y in new[] { -45, 45 }) s.Bolt('x', 0, y, z, t, -Twc, 20);
                return;
            }
            if (k == 4)
            {
                // flange plates = column stiffeners run out to the beam
                double L = 380, w = 65; top &= v.Roof != 2 && v.Drop <= Cap;   // one slope through, or a lower beam: the flange plate is level, under the cap
                double zt = top ? Top - Cap : zs, tt = top ? Cap : 12;
                // beyond the column they taper to the beam flange
                s.PlateXY(zt, zt + tt, top ? Iso.End : Iso.Cover, top ? new[] { new[] { 152.5, -125, L, -w, L, w, 152.5, 125 } } : new[] { new[] { 0.0, -131, 144.5, -131, 144.5, 131, 0, 131 }, new[] { 144.5, -131, L, -w, L, w, 144.5, 131 } });
                s.PlateXY(lower - 7, lower + 7, Iso.Rib, new[] { 144.5, -131, L, -w, L, w, 144.5, 131 });
                double hx = 60; double r0 = lower + 7, r1 = zt;
                s.PlateXZ(System.Math.Min(near, near + n * 10), System.Math.Max(near, near + n * 10), Iso.Cover, new[] { new[] { 0, r0, 135, r0, 158, mid - 85, 158, mid + 85, 135, r1, 0, r1 }, new[] { 158, mid - 85, 270, mid - 85, 270, mid + 85, 158, mid + 85 } });
                s.WeldZ(0, near + n * 10, 9, n * 9, r0, r1); Member(165, 560);
                foreach (var z in new[] { mid + hx - 10, mid, mid - hx + 10 }) s.Bolt('y', 215, 0, z, far, near + n * 10, 20);
                foreach (var x in new[] { L - 150, L - 95, L - 40 }) foreach (var y in new[] { -40, 40 }) s.Bolt('z', x, y, 0, zs - Tfs, zt + tt, 18).Bolt('z', x, y, 0, zs - Hs + Tfs, lower - 7, 18);
                return;
            }
            double y0 = System.Math.Min(near, near + n * 10), y1 = System.Math.Max(near, near + n * 10), a = mid + 88, b = mid - 88;
            if (k == 3 || top)
            {
                // the plate fills the space between the column stiffeners (cap plate above) and goes out past the flanges
                double q = -System.Math.Tan(v.Sec * System.Math.PI / 180), hi = top ? Top - Cap + lift : Top - Tf, lo = k == 3 ? Bot + Tf : b;
                s.PlateXZ(y0, y1, Iso.Cover, new[] { Clean(0, lo, 135, lo, 158, b + 158 * q, 158, a + 158 * q, 135, hi, 0, hi), new[] { 158, b + 158 * q, 272, b + 272 * q, 272, a + 272 * q, 158, a + 158 * q } });
            }
            else
            {
                // plumb at the column, then along the beam: the plate leans with the slope
                double q = -System.Math.Tan(v.Sec * System.Math.PI / 180);
                s.PlateXZ(y0, y1, Iso.Cover, 0, b, 272, b + 272 * q, 272, a + 272 * q, 0, a);
            }
            s.At(0, i == 0 ? -Web : Web, 0, i == 0 ? -90 : 90, -v.Sec, true); Member(165, 470); double yo = near + n * 10;
            s.At(0, i == 0 ? -Web : Web, 0, i == 0 ? -90 : 90);
            s.WeldZ(0, yo, 9, n * 9, k == 3 ? Bot + Tf : b, k == 3 && !top ? Top - Tf : top ? Top - Cap + lift : a);
            s.At(0, i == 0 ? -Web : Web, 0, i == 0 ? -90 : 90, -v.Sec, true);
            foreach (var z in rows) s.Bolt('y', 217, 0, z, far, yo, 20);
        }
        static double[] Clean(params double[] p)
        {
            var l = new List<double>();
            for (int i = 0; i < p.Length; i += 2) if (l.Count == 0 || System.Math.Abs(l[l.Count - 2] - p[i]) + System.Math.Abs(l[l.Count - 1] - p[i + 1]) > 0.01) { l.Add(p[i]); l.Add(p[i + 1]); }
            return l.ToArray();
        }

        /// <summary>The main beam runs over the column (T1), the secondary beams meet the column web under the cap plate.</summary>
        static Sketch Over(V v)
        {
            var s = new Iso(); const double tc = 20, z0 = 0; double zs = -tc - 30 - v.Drop, mid = zs - Hs / 2, a = mid + 88, b = mid - 88;
            if (v.Roof == 1 || v.Ends) { Ridge(s, v, tc); goto second; }
            double deg = v.Roof == 0 ? 0 : Deg, m = v.Roof == 0 ? 0 : M;
            s.At().ColumnI(Hc, Hc, Tfc, Twc, -480, -tc, false, x => x * m); s.At(0, 0, 0, 0, deg).Plate(-172, 172, -170, 170, -tc, z0, Iso.End).WeldY(Face, -tc, 9, -9, -150, 150);
            s.BeamI(-430, 430, H, H, B, Tf, Tw);
            foreach (var x in new[] { -140.5, 140.5 }) s.Plate(x - 8, x + 8, -B / 2 + 2, -Tw / 2, Tf, H - Tf, Iso.Rib).Plate(x - 8, x + 8, Tw / 2, B / 2 - 2, Tf, H - Tf, Iso.Rib);
            foreach (var x in new[] { -60.0, 60 }) foreach (var y in new[] { -55.0, 55 }) s.Bolt('z', x, y, 0, Tf, -tc, 22);
            second:
            for (int i = v.Seconds - 1; i >= 0; i--)
            {
                int n = i == 0 ? 1 : -1; s.At(0, i == 0 ? -Web : Web, 0, i == 0 ? -90 : 90); double near = n * Tws / 2, yo = near + n * 10;
                s.PlateXZ(System.Math.Min(near, yo), System.Math.Max(near, yo), Iso.Cover, new[] { new[] { 0, b, 158, b, 158, a, 135, -tc, 0, -tc }, new[] { 158, b, 272, b, 272, a, 158, a } });
                s.BeamI(180, 470, zs, Hs, Bs, Tfs, Tws).WeldZ(0, yo, 9, n * 9, b, -tc);
                foreach (var z in new[] { mid + 60, mid, mid - 60 }) s.Bolt('y', 217, 0, z, -near, yo, 20);
            }
            return s.ToSketch();
        }

        /// <summary>Ridge over the column: the rafters meet on it, each on its half of the cap plate (as T3). Joined: with end plates bolted together.</summary>
        static void Ridge(Iso s, V v, double tc)
        {
            double deg = v.Roof == 1 ? Deg : 0, m = v.Roof == 1 ? M : 0;
            s.At().ColumnI(Hc, Hc, Tfc, Twc, -480, -tc, false, x => -System.Math.Abs(x) * m);
            for (int i = 1; i >= 0; i--)
            {
                int n = i == 0 ? -1 : 1; s.At(0, 0, 0, i * 180, -deg, true).Plate(0, 172, -170, 170, -tc, 0, Iso.End);
                if (v.Joined) s.Plate(0, 20, -B / 2 - 10, B / 2 + 10, 1, H, Iso.End);
                s.BeamI(v.Joined ? 20 : 6, 440, H, H, B, Tf, Tw).Plate(132, 148, -B / 2 + 2, -Tw / 2, Tf, H - Tf, Iso.Rib).Plate(132, 148, Tw / 2, B / 2 - 2, Tf, H - Tf, Iso.Rib);
                if (v.Joined) s.WeldZ(20, n * Tw / 2, 8, n * 8, Tf, H - Tf);
                foreach (var y in new[] { -55.0, 55 }) s.Bolt('z', 75, y, 0, Tf, -tc, 22);
            }
            s.At(); if (v.Joined) foreach (var z in new[] { 75.0, 160, 245, 330 }) foreach (var y in new[] { -58.0, 58 }) s.Bolt('x', 0, y, z, 20, -20, 22);
        }
    }
}
