using System;
using System.Collections.Generic;
using System.Linq;

namespace Ook.Steel.Core.UI
{
    /// <summary>Isometric picture of a connection drawn from a short list of parts (Pavel 2026-12-22): no model, no screenshots, the result is
    /// an ordinary Sketch. Axes in mm: x from the column along the beam, y away from the viewer, z up. Hidden surfaces: the visible faces are
    /// sorted in a BSP tree (faces that cross are split), so parts always cover each other correctly.</summary>
    public class Iso
    {
        public struct P3
        {
            public double X, Y, Z;
            public P3(double x, double y, double z) { X = x; Y = y; Z = z; }
            public static P3 operator +(P3 a, P3 b) => new P3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
            public static P3 operator -(P3 a, P3 b) => new P3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
            public static P3 operator *(P3 a, double k) => new P3(a.X * k, a.Y * k, a.Z * k);
            public double Dot(P3 b) => X * b.X + Y * b.Y + Z * b.Z;
            public P3 Cross(P3 b) => new P3(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
            public P3 Unit() { double l = Math.Sqrt(Dot(this)); return this * (1 / l); }
        }
        /// <summary>Convex face; Edge[i]: the side from point i to i + 1 is a real edge (drawn), not a cut.</summary>
        class Face { public List<P3> P; public List<bool> Edge; public P3 N; public Ink3 Fill, Line; public double Sw; }

        readonly List<Face> _faces = new List<Face>();
        readonly P3 _view, _right, _up;

        /// <summary>One viewpoint for every card (Pavel 2026-12-22, as on П3): low, so that both beam flanges and the parts under the beam are seen.</summary>
        /// <param name="azimuth">Degrees the viewer stands round toward the free end of the beam (0 = straight from the front).</param>
        public Iso(double azimuth = 36, double elevation = 13)
        {
            double a = azimuth * Math.PI / 180, e = elevation * Math.PI / 180;
            _view = new P3(Math.Sin(a) * Math.Cos(e), -Math.Cos(a) * Math.Cos(e), Math.Sin(e));
            _right = new P3(Math.Cos(a), Math.Sin(a), 0);
            _up = _view.Cross(_right) * 1.0;
        }

        static Ink3 Mix(Ink3 a, Ink3 b, double k) => new Ink3((byte)(a.R + (b.R - a.R) * k), (byte)(a.G + (b.G - a.G) * k), (byte)(a.B + (b.B - a.B) * k));
        static readonly Ink3 White = Ink3.Hex(0xffffff), Black = Ink3.Hex(0x000000);

        // colours of the cards = the default colours of Section Colors (Ook.Steel.Colors.Palette), one picture language in the window and in the
        // model; only the red is brighter here (Pavel 2026-12-23)
        public static readonly Ink3 Column = Ink3.Hex(0xb4b4b4), Beam = Ink3.Hex(0x7e7e7e), Rib = Ink3.Hex(0x515352), Cover = Ink3.Hex(0xe04338),
            End = Ink3.Hex(0xa6c1b0), Extension = Ink3.Hex(0x686868), WeldInk = Ink3.Hex(0x4a78a8), BoltInk = Ink3.Hex(0x303236);
        static Ink3 LineOf(Ink3 c) => Mix(c, Black, 0.62);

        // ---- frame of the next parts ----
        P3 _o = new P3(0, 0, 0), _x = Ux, _y = Uy, _z = Uz;
        /// <summary>The next parts are given in a frame of their own: origin in the picture axes, turned by yaw (degrees, counter-clockwise
        /// from above) and rising by slope degrees along its x.</summary>
        public Iso At(double ox = 0, double oy = 0, double oz = 0, double yaw = 0, double slope = 0)
        {
            double a = yaw * Math.PI / 180, b = slope * Math.PI / 180;
            _o = new P3(ox, oy, oz); _x = new P3(Math.Cos(a) * Math.Cos(b), Math.Sin(a) * Math.Cos(b), Math.Sin(b));
            _y = new P3(-Math.Sin(a), Math.Cos(a), 0); _z = _x.Cross(_y);
            return this;
        }
        P3 Dir(P3 p) => _x * p.X + _y * p.Y + _z * p.Z;

        void Add(List<P3> p, List<bool> edge, P3 n, Ink3 fill, Ink3 line, double sw)
        {
            if (n.Dot(_view) < 1e-6) return;                       // faces away from the viewer
            // light from above (weaker on dark and red parts: they must keep their colour), a little from the front: top light, front middle, right side dark
            double k = n.Z > 0.5 ? 0 : Math.Min(1, 0.35 + 0.65 * Math.Max(0, n.X) + 0.5 * Math.Max(0, -n.Z));
            bool own = fill.G < 110;
            _faces.Add(new Face { P = p, Edge = edge, N = n, Fill = Mix(Mix(fill, White, own ? 0.1 : 0.35), Mix(fill, line, own ? 0.28 : 0.38), k), Line = line, Sw = sw });
        }

        /// <summary>Extruded section. cells: convex pieces of the section in (u, v), counter-clockwise seen against w; a side shared by two
        /// pieces is marked by the same points in both and is not drawn. rise: slope of the far end along the picture x (a column cut under a
        /// sloped plate).</summary>
        Iso Extrude(P3 o, P3 u, P3 v, double len, IList<double[]> cells, Ink3 fill, Ink3 line, double sw, bool smooth = false, double rise = 0)
        {
            o = _o + Dir(o); u = Dir(u); v = Dir(v);
            var w = u.Cross(v).Unit();
            string Key(double x1, double y1, double x2, double y2) => $"{x1:0.##},{y1:0.##},{x2:0.##},{y2:0.##}";
            var sides = new HashSet<string>();
            foreach (var c in cells) for (int i = 0, n = c.Length / 2; i < n; i++) { int j = (i + 1) % n; sides.Add(Key(c[2 * i], c[2 * i + 1], c[2 * j], c[2 * j + 1])); }
            foreach (var c in cells)
            {
                int n = c.Length / 2;
                var a = Enumerable.Range(0, n).Select(i => o + u * c[2 * i] + v * c[2 * i + 1]).ToList();
                var real = Enumerable.Range(0, n).Select(i => { int j = (i + 1) % n; return !sides.Contains(Key(c[2 * j], c[2 * j + 1], c[2 * i], c[2 * i + 1])); }).ToList();
                P3 Far(P3 q) => q + w * (len + rise * (q.X - _o.X));
                Add(a.Select(Far).ToList(), real.ToList(), (w - Ux * rise).Unit(), fill, line, sw);
                var back = a.AsEnumerable().Reverse().ToList();
                Add(back, Enumerable.Range(0, n).Select(i => real[((n - 2 - i) % n + n) % n]).ToList(), w * -1, fill, line, sw);
                P3 Out(int i) => (a[(i + 1) % n] - a[i]).Cross(w).Unit();
                for (int i = 0; i < n; i++)
                {
                    if (!real[i]) continue;
                    int j = (i + 1) % n;
                    // round section: lengthwise lines only at the outline
                    bool e0 = !smooth || Out((i + n - 1) % n).Dot(_view) < 1e-6, e1 = !smooth || Out(j).Dot(_view) < 1e-6;
                    Add(new List<P3> { a[i], a[j], Far(a[j]), Far(a[i]) }, new List<bool> { true, e1, true, e0 }, Out(i), fill, line, sw);
                }
            }
            return this;
        }

        static readonly P3 Ux = new P3(1, 0, 0), Uy = new P3(0, 1, 0), Uz = new P3(0, 0, 1);

        /// <summary>I-section cells: h along v, b along u, centred.</summary>
        static double[][] ISection(double h, double b, double tf, double tw)
        {
            double x = b / 2, w = tw / 2, y = h / 2, z = h / 2 - tf;
            return new[]
            {
                new[] { -x, z, -w, z, w, z, x, z, x, y, -x, y },
                new[] { -w, -z, w, -z, w, z, -w, z },
                new[] { -x, -y, x, -y, x, -z, w, -z, -w, -z, -x, -z },
            };
        }

        /// <summary>I-column, flange toward the beam at x = 0, from z0 to z1.</summary>
        public Iso ColumnI(double h, double b, double tf, double tw, double z0, double z1, double rise = 0) =>
            Extrude(new P3(-h / 2, 0, z0), Uy * -1, Ux, z1 - z0, ISection(h, b, tf, tw), Column, LineOf(Column), 1.2, false, rise);
        /// <summary>Square tube column, wall toward the beam at x = 0.</summary>
        public Iso ColumnTube(double b, double t, double z0, double z1)
        {
            double o = b / 2, i = b / 2 - t;
            return Extrude(new P3(-o, 0, z0), Ux, Uy, z1 - z0, new[]
            {
                new[] { -o, -o, o, -o, i, -i, -i, -i }, new[] { o, -o, o, o, i, i, i, -i },
                new[] { o, o, -o, o, -i, i, i, i }, new[] { -o, o, -o, -o, -i, -i, -i, i },
            }, Column, LineOf(Column), 1.2);
        }
        /// <summary>I-beam from x0 to x1, its top at z = top.</summary>
        public Iso BeamI(double x0, double x1, double top, double h, double b, double tf, double tw)
        {
            return Extrude(new P3(x0, 0, top - h / 2), Uy, Uz, x1 - x0, ISection(h, b, tf, tw), Beam, LineOf(Beam), 1.2);
        }
        /// <summary>Plate: a box between two corners; c: colour of its role.</summary>
        public Iso Plate(double x0, double x1, double y0, double y1, double z0, double z1, Ink3 c) => Box(x0, x1, y0, y1, z0, z1, c, LineOf(c), 1.2);
        /// <summary>Plate with any convex outline in the x–z plane, between y0 and y1; points counter-clockwise seen from the viewer.</summary>
        public Iso PlateXZ(double y0, double y1, Ink3 c, params double[] pts) =>
            Extrude(new P3(0, y1, 0), Ux, Uz, y1 - y0, new[] { pts }, c, LineOf(c), 1.2);
        Iso Box(double x0, double x1, double y0, double y1, double z0, double z1, Ink3 f, Ink3 l, double sw) =>
            Extrude(new P3(x0, y0, z0), Ux, Uy, z1 - z0, new[] { new[] { 0, 0, x1 - x0, 0, x1 - x0, y1 - y0, 0, y1 - y0 } }, f, l, sw);

        /// <summary>Flat butt weld (a box).</summary>
        public Iso Butt(double x0, double x1, double y0, double y1, double z0, double z1) => Sketch.ShowWelds ? Box(x0, x1, y0, y1, z0, z1, WeldInk, LineOf(WeldInk), 0.6) : this;
        /// <summary>Fillet weld in the corner (x, z), legs dx and dz (signed), along y.</summary>
        public Iso WeldY(double x, double z, double dx, double dz, double y0, double y1)
        {
            var p = dx * dz > 0 ? new[] { x, z, x + dx, z, x, z + dz } : new[] { x, z, x, z + dz, x + dx, z };
            return Sketch.ShowWelds ? Extrude(new P3(0, y1, 0), Ux, Uz, y1 - y0, new[] { p }, WeldInk, LineOf(WeldInk), 0.6) : this;
        }
        /// <summary>Upright fillet weld in the corner (x, y), legs dx and dy (signed), from z0 to z1.</summary>
        public Iso WeldZ(double x, double y, double dx, double dy, double z0, double z1)
        {
            var p = dx * dy > 0 ? new[] { x, y, x + dx, y, x, y + dy } : new[] { x, y, x, y + dy, x + dx, y };
            return Sketch.ShowWelds ? Extrude(new P3(0, 0, z0), Ux, Uy, z1 - z0, new[] { p }, WeldInk, LineOf(WeldInk), 0.6) : this;
        }

        /// <summary>Bolt along an axis ('x', 'y', 'z') through (x, y, z); a, b: the two faces it clamps (coordinates on the axis).
        /// Hexagon head beyond a, nut and shank end beyond b. d: bolt diameter.</summary>
        public Iso Bolt(char axis, double x, double y, double z, double a, double b, double d = 24)
        {
            P3 w = axis == 'x' ? Ux : axis == 'y' ? Uy : Uz, u = axis == 'x' ? Uy : axis == 'y' ? Uz : Ux, v = axis == 'x' ? Uz : axis == 'y' ? Ux : Uy;
            var o = new P3(axis == 'x' ? 0 : x, axis == 'y' ? 0 : y, axis == 'z' ? 0 : z);
            int s = b > a ? 1 : -1;
            void Cyl(double p, double q, double r, int n, bool round) =>
                Extrude(o + w * Math.Min(p, q), u, v, Math.Abs(q - p), new[] { Sketch.Ngon(0, 0, r, n, round ? 0 : Math.PI / 6) }, BoltInk, LineOf(BoltInk), 0.9, round);
            Cyl(a - s * 0.65 * d, a, d, 6, false);
            Cyl(b, b + s * 0.8 * d, d, 6, false);
            Cyl(b + s * 0.8 * d, b + s * 1.15 * d, d / 2, 14, true);
            return this;
        }

        // ---- hidden surfaces ----
        class Node { public Face F; public double D; public List<Face> On = new List<Face>(); public Node Front, Back; }

        static Node Build(List<Face> fs)
        {
            if (fs.Count == 0) return null;
            // of a few candidates, the plane that cuts the fewest faces
            Face best = null; double bestScore = double.MaxValue;
            for (int k = 0, step = Math.Max(1, fs.Count / 12); k < fs.Count; k += step)
            {
                int cut = 0, fr = 0, bk = 0; double d = fs[k].N.Dot(fs[k].P[0]);
                foreach (var f in fs) { var (lo, hi) = Range(f, fs[k].N, d); if (lo < -Eps && hi > Eps) cut++; else if (hi > Eps) fr++; else if (lo < -Eps) bk++; }
                double sc = 6 * cut + Math.Abs(fr - bk);
                if (sc < bestScore) { bestScore = sc; best = fs[k]; }
            }
            var n = new Node { F = best, D = best.N.Dot(best.P[0]) };
            var front = new List<Face>(); var back = new List<Face>();
            foreach (var f in fs)
            {
                var (lo, hi) = Range(f, best.N, n.D);
                if (lo >= -Eps && hi <= Eps) n.On.Add(f);
                else if (lo >= -Eps) front.Add(f);
                else if (hi <= Eps) back.Add(f);
                else { front.Add(Cut(f, best.N, n.D, 1)); back.Add(Cut(f, best.N, n.D, -1)); }
            }
            n.Front = Build(front); n.Back = Build(back);
            return n;
        }
        const double Eps = 0.01;
        static (double lo, double hi) Range(Face f, P3 n, double d)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var p in f.P) { double q = n.Dot(p) - d; lo = Math.Min(lo, q); hi = Math.Max(hi, q); }
            return (lo, hi);
        }
        /// <summary>Part of a face on the side s of a plane; the cut itself is not an edge.</summary>
        static Face Cut(Face f, P3 n, double d, int s)
        {
            var p = new List<P3>(); var e = new List<bool>();
            for (int i = 0; i < f.P.Count; i++)
            {
                P3 a = f.P[i], b = f.P[(i + 1) % f.P.Count]; double da = s * (n.Dot(a) - d), db = s * (n.Dot(b) - d);
                if (da >= 0) { p.Add(a); e.Add(f.Edge[i]); }
                if (da > 0 && db < 0) { p.Add(a + (b - a) * (da / (da - db))); e.Add(false); }
                else if (da < 0 && db > 0) { p.Add(a + (b - a) * (da / (da - db))); e.Add(f.Edge[i]); }
                else if (da == 0 && db < 0) e[e.Count - 1] = false;
            }
            return new Face { P = p, Edge = e, N = f.N, Fill = f.Fill, Line = f.Line, Sw = f.Sw };
        }

        void Draw(Node n, Action<Face> draw)
        {
            if (n == null) return;
            // every kept face looks at the viewer: what lies behind its plane comes first
            Draw(n.Back, draw); foreach (var f in n.On) draw(f); Draw(n.Front, draw);
        }

        /// <summary>The picture, fitted into the 330 x 220 space.</summary>
        public Sketch ToSketch(double margin = 6)
        {
            double X(P3 p) => _right.Dot(p); double Y(P3 p) => -_up.Dot(p);
            var all = _faces.SelectMany(f => f.P).ToList();
            double x0 = all.Min(X), x1 = all.Max(X), y0 = all.Min(Y), y1 = all.Max(Y);
            double k = Math.Min((Sketch.W - 2 * margin) / (x1 - x0), (Sketch.H - 2 * margin) / (y1 - y0));
            double ox = (Sketch.W - k * (x1 - x0)) / 2 - k * x0, oy = (Sketch.H - k * (y1 - y0)) / 2 - k * y0;
            var s = Sketch.Plain();
            Draw(Build(_faces), f =>
            {
                var q = new double[2 * f.P.Count];
                for (int i = 0; i < f.P.Count; i++) { q[2 * i] = ox + k * X(f.P[i]); q[2 * i + 1] = oy + k * Y(f.P[i]); }
                s.IsoFace(q, f.Fill);
                for (int i = 0; i < f.P.Count; i++)
                    if (f.Edge[i]) { int j = (i + 1) % f.P.Count; s.Line(q[2 * i], q[2 * i + 1], q[2 * j], q[2 * j + 1], f.Line, f.Sw); }
            });
            return s;
        }
    }
}
