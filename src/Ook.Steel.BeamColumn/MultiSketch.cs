using System;
using Ook.Steel.Core.UI;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Plan pictures of the multi-sided tube joints: tube in the middle, beams on the right and left (solid) and above and
    /// below (dashed: optional, 2–4 beams), the diaphragm per level in plate colour.</summary>
    public static class MultiSketch
    {
        public enum Kind { External, Through, Stub }
        const double Cx = 165, Cy = 110, T = 32, Bf = 22;

        public static Sketch Plan(bool round, Kind kind)
        {
            var s = new Sketch();
            var ink = Sketch.Plate;
            // beam ends: at the diaphragm edge (through), the splice (stub) or close to the tube (external)
            double a = kind == Kind.External ? T + 4 : kind == Kind.Through ? T + 11 : T + 70;
            s.Mem(Cx + a, Cy - Bf, 300, 2 * Bf, MemberKind.BeamI).MemLine(Cx + a, Cy, Cx + 300, Cy, MemberKind.BeamI, true);
            s.Mem(Cx - a - 300, Cy - Bf, 300, 2 * Bf, MemberKind.BeamI).MemLine(Cx - a - 300, Cy, Cx - a, Cy, MemberKind.BeamI, true);
            foreach (var sg in new[] { -1, 1 })
            {
                double y0 = Cy + sg * a, y1 = Cy + sg * 300;
                s.MemLine(Cx - Bf, y0, Cx - Bf, y1, MemberKind.BeamI, true).MemLine(Cx + Bf, y0, Cx + Bf, y1, MemberKind.BeamI, true)
                 .MemLine(Cx - Bf, y0, Cx + Bf, y0, MemberKind.BeamI, true);
            }
            if (kind == Kind.External)
            {
                double h = T + 12, Lp = 95, fw = 20, w0 = round ? 0.62 * h : h;
                if (round)
                {
                    // central ring: square round the tube, corners chamfered toward an octagon but kept straight where the arms join
                    double o = h * (2 - Math.Sqrt(2)), lr = h - w0;
                    s.Poly(new[] { Cx - h + o, Cy - h, Cx + h - o, Cy - h, Cx + h, Cy - h + lr, Cx + h, Cy + h - lr, Cx + h - o, Cy + h, Cx - h + o, Cy + h, Cx - h, Cy + h - lr, Cx - h, Cy - h + lr }, ink);
                }
                else
                {
                    // plain pieces on the sides without beams (between the tube faces)
                    s.Poly(new[] { Cx - T, Cy - h, Cx + T, Cy - h, Cx + T, Cy - T, Cx - T, Cy - T }, ink);
                    s.Poly(new[] { Cx - T, Cy + T, Cx + T, Cy + T, Cx + T, Cy + h, Cx - T, Cy + h }, ink);
                }
                foreach (var sg in new[] { -1, 1 })
                {
                    double x0 = Cx + sg * (round ? h : T), xm = Cx + sg * (h + 14), x1 = Cx + sg * Lp;
                    s.Poly(new[] { x0, Cy - w0, xm, Cy - w0, x1 - sg * 30, Cy - fw, x1, Cy - fw, x1, Cy + fw, x1 - sg * 30, Cy + fw, xm, Cy + w0, x0, Cy + w0 }, ink);
                    foreach (var bx in new[] { 70.0, 85.0 }) foreach (var by in new[] { -10.0, 10.0 }) s.Dot(Cx + sg * bx, Cy + by, 3, Sketch.Bolt);
                }
            }
            else
            {
                double h = T + 10, k = round ? 12 : 0;
                // through diaphragm: square, corners chamfered (round tube) where no beam comes
                s.Poly(new[] { Cx - h + k, Cy - h, Cx + h - k, Cy - h, Cx + h, Cy - h + k, Cx + h, Cy + h - k, Cx + h - k, Cy + h, Cx - h + k, Cy + h, Cx - h, Cy + h - k, Cx - h, Cy - h + k }, ink);
                if (kind == Kind.Stub)
                    foreach (var sg in new[] { -1, 1 })
                    {
                        double x0 = Cx + sg * h, x1 = Cx + sg * (T + 66);
                        s.Rect(Math.Min(x0, x1), Cy - Bf, Math.Abs(x1 - x0), 2 * Bf, ink, true);
                        s.Solid(Math.Min(x1, x1 + sg * 4), Cy - Bf - 4, 4, 2 * Bf + 8, ink).Solid(Math.Min(x1 + sg * 4, x1 + sg * 8), Cy - Bf - 4, 4, 2 * Bf + 8, ink);
                        s.Dot(x1 + sg * 4, Cy - Bf - 8, 3, Sketch.Bolt).Dot(x1 + sg * 4, Cy + Bf + 8, 3, Sketch.Bolt);
                    }
            }
            if (round) s.MemTube(Cx, Cy, T + 2, 5, MemberKind.ColumnRoundTube);
            else
            {
                s.Mem(Cx - T, Cy - T, 2 * T, 2 * T, MemberKind.ColumnSquareTube).Solid(Cx - T + 5, Cy - T + 5, 2 * T - 10, 2 * T - 10, Sketch.Background)
                 .MemLine(Cx - T + 5, Cy - T + 5, Cx + T - 5, Cy - T + 5, MemberKind.ColumnSquareTube).MemLine(Cx - T + 5, Cy + T - 5, Cx + T - 5, Cy + T - 5, MemberKind.ColumnSquareTube)
                 .MemLine(Cx - T + 5, Cy - T + 5, Cx - T + 5, Cy + T - 5, MemberKind.ColumnSquareTube).MemLine(Cx + T - 5, Cy - T + 5, Cx + T - 5, Cy + T - 5, MemberKind.ColumnSquareTube);
            }
            return s;
        }
    }
}
