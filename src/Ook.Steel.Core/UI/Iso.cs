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

        /// <summary>One viewpoint for every card (Pavel 2026-12-22, as on P3): low, so that both beam flanges and the parts under the beam are seen.</summary>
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
        /// from above) and rising by slope degrees along its x. plumb: uprights stay upright (a sloped beam whose end is cut plumb and its
        /// plates); else the frame is turned as a whole (a beam on a sloped cap plate, square to it).</summary>
        public Iso At(double ox = 0, double oy = 0, double oz = 0, double yaw = 0, double slope = 0, bool plumb = false)
        {
            double a = yaw * Math.PI / 180, b = slope * Math.PI / 180;
            _o = new P3(ox, oy, oz); _y = new P3(-Math.Sin(a), Math.Cos(a), 0);
            _x = plumb ? new P3(Math.Cos(a), Math.Sin(a), Math.Tan(b)) : new P3(Math.Cos(a) * Math.Cos(b), Math.Sin(a) * Math.Cos(b), Math.Sin(b));
            _z = plumb ? Uz : _x.Cross(_y);
            return this;
        }
        P3 Dir(P3 p) => _x * p.X + _y * p.Y + _z * p.Z;

        static readonly P3 Glow = new P3(-0.1, -1, 0).Unit();
        void Add(List<P3> p, List<bool> edge, P3 n, Ink3 fill, Ink3 line, double sw, bool round = false)
        {
            if (p.Count < 3 || !(n.Dot(_view) >= 1e-6)) return;    // faces away from the viewer, and those without an area (no normal)
            if (p.Any(q => Math.Abs(n.Dot(q - p[0])) > 0.05)) Folded++;
            // light from above (weaker on dark and red parts: they must keep their colour), a little from the front: top light, front middle, right side dark
            double k = n.Z > 0.5 ? 0 : Math.Min(1, 0.35 + 0.65 * Math.Max(0, n.X) + 0.5 * Math.Max(0, -n.Z));
            // round tube: one soft change from the light on the left to both edges, so that it reads as round
            if (round) k = 0.05 + 0.95 * Math.Pow(Math.Acos(Math.Max(-1, Math.Min(1, n.Dot(Glow)))) / Math.PI * 1.7, 1.5);
            k = Math.Min(1, k); bool own = fill.G < 110;
            _faces.Add(new Face { P = p, Edge = edge, N = n, Fill = Mix(Mix(fill, White, own ? 0.1 : 0.35), Mix(fill, line, own ? 0.28 : 0.38), k), Line = line, Sw = sw });
        }

        /// <summary>Normal of a flat outline (some of its points may lie on one line).</summary>
        static P3 NormalOf(List<P3> p)
        {
            var n = new P3(0, 0, 0);
            for (int i = 1; i + 1 < p.Count; i++) n += (p[i] - p[0]).Cross(p[i + 1] - p[0]);
            return n.Unit();
        }
        /// <summary>Extruded section. cells: convex pieces of the section in (u, v), counter-clockwise seen against u × v; a side shared by two
        /// pieces is marked by the same points in both and is not drawn. top: height added to the far end by the picture x (a column cut under
        /// sloped plates). beside: pieces drawn separately that touch these; a side shared with them is not drawn either.</summary>
        Iso Extrude(P3 o, P3 u, P3 v, double len, IList<double[]> cells, Ink3 fill, Ink3 line, double sw, bool smooth = false, Func<double, double> top = null,
            IList<double[]> beside = null)
        {
            var w = Dir(u.Cross(v));                                   // not square to the section in a plumb frame
            o = _o + Dir(o); u = Dir(u); v = Dir(v);
            var nw = u.Cross(v).Unit();
            if (top != null && Math.Abs(top(-100) + top(100) - 2 * top(0)) > 1e-6) cells = cells.SelectMany(c => Fold(c, o.X, u.X, v.X)).ToList();
            string Key(double x1, double y1, double x2, double y2) => $"{x1:0.##},{y1:0.##},{x2:0.##},{y2:0.##}";
            var sides = new HashSet<string>();
            foreach (var c in beside == null ? cells : cells.Concat(beside)) for (int i = 0, n = c.Length / 2; i < n; i++) { int j = (i + 1) % n; sides.Add(Key(c[2 * i], c[2 * i + 1], c[2 * j], c[2 * j + 1])); }
            // no lengthwise line where a side only goes on in the next piece
            var ends = new Dictionary<string, List<(double x, double y)>>();
            foreach (var c in cells)
                for (int i = 0, n = c.Length / 2; i < n; i++)
                {
                    int j = (i + 1) % n; if (sides.Contains(Key(c[2 * j], c[2 * j + 1], c[2 * i], c[2 * i + 1]))) continue;
                    double dx = c[2 * j] - c[2 * i], dy = c[2 * j + 1] - c[2 * i + 1], l = Math.Sqrt(dx * dx + dy * dy);
                    foreach (var q in new[] { i, j }) { string k = $"{c[2 * q]:0.##},{c[2 * q + 1]:0.##}"; if (!ends.TryGetValue(k, out var d)) ends[k] = d = new List<(double, double)>(); d.Add((dx / l, dy / l)); }
                }
            bool Straight(double[] c, int q) => ends.TryGetValue($"{c[2 * q]:0.##},{c[2 * q + 1]:0.##}", out var d) && d.Count == 2 && Math.Abs(d[0].x - d[1].x) + Math.Abs(d[0].y - d[1].y) < 1e-6;
            foreach (var c in cells)
            {
                int n = c.Length / 2;
                var a = Enumerable.Range(0, n).Select(i => o + u * c[2 * i] + v * c[2 * i + 1]).ToList();
                var real = Enumerable.Range(0, n).Select(i => { int j = (i + 1) % n; return !sides.Contains(Key(c[2 * j], c[2 * j + 1], c[2 * i], c[2 * i + 1])); }).ToList();
                P3 Far(P3 q) => q + w * (len + (top?.Invoke(q.X) ?? 0));
                var far = a.Select(Far).ToList();
                Add(far, real.ToList(), top == null ? nw : NormalOf(far), fill, line, sw);
                var back = a.AsEnumerable().Reverse().ToList();
                Add(back, Enumerable.Range(0, n).Select(i => real[((n - 2 - i) % n + n) % n]).ToList(), nw * -1, fill, line, sw);
                P3 Out(int i) => (a[(i + 1) % n] - a[i]).Cross(w).Unit();
                for (int i = 0; i < n; i++)
                {
                    if (!real[i]) continue;
                    int j = (i + 1) % n;
                    // round section: lengthwise lines only at the outline
                    bool e0 = !Straight(c, i) && (!smooth || Out((i + n - 1) % n).Dot(_view) < 1e-6), e1 = !Straight(c, j) && (!smooth || Out(j).Dot(_view) < 1e-6);
                    Add(new List<P3> { a[i], a[j], far[j], far[i] }, new List<bool> { true, e1, true, e0 }, Out(i), fill, line, sw);
                }
            }
            return this;
        }

        /// <summary>A ridge or a valley on the column axis: a piece of the section that lies on both sides of it is divided there, else its cut
        /// top would not be flat.</summary>
        static IEnumerable<double[]> Fold(double[] c, double o, double u, double v)
        {
            int n = c.Length / 2; double X(int i) => o + u * c[2 * i] + v * c[2 * i + 1];
            if (Enumerable.Range(0, n).All(i => X(i) > -1e-6) || Enumerable.Range(0, n).All(i => X(i) < 1e-6)) { yield return c; yield break; }
            foreach (int s in new[] { -1, 1 })
            {
                var p = new List<double>();
                for (int i = 0; i < n; i++)
                {
                    int j = (i + 1) % n; double a = s * X(i), b = s * X(j);
                    if (a >= 0) { p.Add(c[2 * i]); p.Add(c[2 * i + 1]); }
                    if (a * b < 0) { double k = a / (a - b); p.Add(c[2 * i] + (c[2 * j] - c[2 * i]) * k); p.Add(c[2 * i + 1] + (c[2 * j + 1] - c[2 * i + 1]) * k); }
                }
                yield return p.ToArray();
            }
        }

        static readonly P3 Ux = new P3(1, 0, 0), Uy = new P3(0, 1, 0), Uz = new P3(0, 0, 1);

        /// <summary>I-section cells: h along v, b along u, centred.</summary>
        static double[][] ISection(double h, double b, double tf, double tw)
        {
            double x = b / 2, w = tw / 2, y = h / 2, z = h / 2 - tf;
            return new[]
            {
                new[] { -x, z, -w, z, w, z, x, z, x, y, -x, y },
                new[] { -w, -z, w, -z, w, 0, -w, 0 }, new[] { -w, 0, w, 0, w, z, -w, z },
                new[] { -x, -y, x, -y, x, -z, w, -z, -w, -z, -x, -z },
            };
        }

        /// <summary>I-column on the frame origin, web along x (web = true: across, its flanges at ±y), from z0 to z1. top: cut of its top.
        /// open: heights between which the near flange of a column seen across is left out, so that a joint on the web is seen.</summary>
        public Iso ColumnI(double h, double b, double tf, double tw, double z0, double z1, bool web = false, Func<double, double> top = null, double[] open = null)
        {
            var sec = ISection(h, b, tf, tw); P3 u = web ? Ux : Uy * -1, v = web ? Uy : Ux;
            if (!web || open == null) return Extrude(new P3(0, 0, z0), u, v, z1 - z0, sec, Column, LineOf(Column), 1.2, false, top);
            return Opened(u, v, z0, z1, sec.Take(sec.Length - 1).ToArray(), sec[sec.Length - 1], open);
        }
        /// <summary>Column whose near part (flange, tube wall) is cut away between two heights; the part taken out is shown as a pale glass pane
        /// (Pavel 2026-12-23: it must be clear that the opening is meant).</summary>
        Iso Opened(P3 u, P3 v, double z0, double z1, double[][] rest, double[] near, double[] open)
        {
            var one = new[] { near }; var line = LineOf(Column);
            Extrude(new P3(0, 0, z0), u, v, z1 - z0, rest, Column, line, 1.2, false, null, one);
            Extrude(new P3(0, 0, z0), u, v, open[0] - z0, one, Column, line, 1.2, false, null, rest);
            Extrude(new P3(0, 0, open[1]), u, v, z1 - open[1], one, Column, line, 1.2, false, null, rest);
            P3 At(double[] c, int i, double z) => _o + Dir(u * c[2 * i] + v * c[2 * i + 1]) + Dir(Uz * z);
            bool Same(double[] c, int i, double[] d, int j) => Math.Abs(c[2 * i] - d[2 * j]) + Math.Abs(c[2 * i + 1] - d[2 * j + 1]) < 0.01;
            int m = near.Length / 2;
            // the sides laid open by the cut
            foreach (var c in rest)
                for (int i = 0, n = c.Length / 2; i < n; i++)
                {
                    int j = (i + 1) % n;
                    if (!Enumerable.Range(0, m).Any(q => Same(c, i, near, (q + 1) % m) && Same(c, j, near, q))) continue;
                    var p = new List<P3> { At(c, i, open[0]), At(c, j, open[0]), At(c, j, open[1]), At(c, i, open[1]) };
                    Add(p, new List<bool> { true, true, true, true }, NormalOf(p), Column, line, 1.2);
                }
            // nothing of the joint stands in front of the near part, so the pane is drawn last
            for (int i = 0; i < m; i++)
            {
                int j = (i + 1) % m; if (rest.Any(c => Enumerable.Range(0, c.Length / 2).Any(q => Same(near, i, c, (q + 1) % (c.Length / 2)) && Same(near, j, c, q)))) continue;
                var p = new List<P3> { At(near, i, open[0]), At(near, j, open[0]), At(near, j, open[1]), At(near, i, open[1]) };
                if (NormalOf(p).Dot(_view) > 1e-6) _glass.Add(p);
            }
            return this;
        }
        readonly List<List<P3>> _glass = new List<List<P3>>();
        /// <summary>Square tube column round the frame origin. open: heights between which the near wall is left out.</summary>
        public Iso ColumnTube(double b, double t, double z0, double z1, Func<double, double> top = null, double[] open = null)
        {
            double o = b / 2, i = b / 2 - t;
            var sec = new[]
            {
                new[] { -o, -o, o, -o, i, -i, -i, -i }, new[] { o, -o, o, o, i, i, i, -i },
                new[] { o, o, -o, o, -i, i, i, i }, new[] { -o, o, -o, -o, -i, -i, -i, i },
            };
            if (open == null) return Extrude(new P3(0, 0, z0), Ux, Uy, z1 - z0, sec, Column, LineOf(Column), 1.2, false, top);
            return Opened(Ux, Uy, z0, z1, sec.Skip(1).ToArray(), sec[0], open);
        }
        /// <summary>Round tube column (outer diameter d) round the frame origin.</summary>
        public Iso ColumnRound(double d, double t, double z0, double z1, Func<double, double> top = null)
        {
            const int N = 64; var line = LineOf(Column); double r = d / 2, ri = r - t;
            P3 At(double q, int i, bool far) { double f = 2 * Math.PI * (i + 0.5) / N, x = q * Math.Cos(f), y = q * Math.Sin(f); return _o + Dir(new P3(x, y, z0)) + Uz * (far ? z1 - z0 + (top?.Invoke(_o.X + x) ?? 0) : 0); }
            P3 Rad(int i) { double f = 2 * Math.PI * (i + 1.0) / N; return Dir(new P3(Math.Cos(f), Math.Sin(f), 0)); }
            for (int i = 0; i < N; i++)
            {
                // lengthwise lines only where the surface turns away from the viewer
                bool Turn(int k, int s) => s * Rad((k + N) % N).Dot(_view) < 1e-6;
                Add(new List<P3> { At(r, i, false), At(r, i + 1, false), At(r, i + 1, true), At(r, i, true) }, new List<bool> { true, Turn(i + 1, 1), true, Turn(i - 1, 1) }, Rad(i), Column, line, 1.2, true);
                Add(new List<P3> { At(ri, i + 1, false), At(ri, i, false), At(ri, i, true), At(ri, i + 1, true) }, new List<bool> { true, Turn(i - 1, -1), true, Turn(i + 1, -1) }, Rad(i) * -1, Column, line, 1.2, true);
                var ring = new List<P3> { At(r, i, true), At(r, i + 1, true), At(ri, i + 1, true), At(ri, i, true) };
                Add(ring, new List<bool> { true, false, true, false }, NormalOf(ring), Column, line, 1.2);
            }
            return this;
        }
        /// <summary>I-beam from x0 to x1, its top at z = top; c: another role (a stub).</summary>
        public Iso BeamI(double x0, double x1, double top, double h, double b, double tf, double tw, Ink3? c = null) =>
            Extrude(new P3(x0, 0, top - h / 2), Uy, Uz, x1 - x0, ISection(h, b, tf, tw), c ?? Beam, LineOf(c ?? Beam), 1.2);
        /// <summary>Channel beam: web from y = 0 to tw away from the viewer's side, flanges behind it.</summary>
        public Iso BeamU(double x0, double x1, double top, double h, double b, double tf, double tw) =>
            Extrude(new P3(x0, 0, top - h / 2), Uy, Uz, x1 - x0, new[]
            {
                new[] { 0, h / 2 - tf, tw, h / 2 - tf, b, h / 2 - tf, b, h / 2, 0, h / 2 },
                new[] { 0, -h / 2 + tf, tw, -h / 2 + tf, tw, h / 2 - tf, 0, h / 2 - tf },
                new[] { 0, -h / 2, b, -h / 2, b, -h / 2 + tf, tw, -h / 2 + tf, 0, -h / 2 + tf },
            }, Beam, LineOf(Beam), 1.2);
        /// <summary>Plate: a box between two corners; c: colour of its role.</summary>
        public Iso Plate(double x0, double x1, double y0, double y1, double z0, double z1, Ink3 c) => Box(x0, x1, y0, y1, z0, z1, c, LineOf(c), 1.2);
        /// <summary>Plate with any convex outline in the x–z plane, between y0 and y1; points counter-clockwise seen from the viewer.</summary>
        public Iso PlateXZ(double y0, double y1, Ink3 c, params double[] pts) =>
            Extrude(new P3(0, y1, 0), Ux, Uz, y1 - y0, new[] { pts }, c, LineOf(c), 1.2);
        /// <summary>The same from several convex pieces (a side with the same points in two pieces is not drawn).</summary>
        public Iso PlateXZ(double y0, double y1, Ink3 c, double[][] cells) => Extrude(new P3(0, y1, 0), Ux, Uz, y1 - y0, cells, c, LineOf(c), 1.2);
        /// <summary>Level plate from convex pieces in plan (counter-clockwise from above; a side with the same points in two pieces is not drawn).</summary>
        public Iso PlateXY(double z0, double z1, Ink3 c, params double[][] cells) => Extrude(new P3(0, 0, z0), Ux, Uy, z1 - z0, cells, c, LineOf(c), 1.2);
        /// <summary>Stiffener that stands between the flanges of a member and meets its web at y = yWeb; its two corners at the web are cut at 45°.
        /// yTip: its free edge. Level: a plate of the column (x0..x1 between the flanges, z0..z1 its thickness).</summary>
        public Iso RibLevel(double x0, double x1, double yWeb, double yTip, double z0, double z1, double cut = 30)
        {
            double c = Math.Sign(yTip - yWeb) * cut;
            return PlateXY(z0, z1, Rib, c > 0 ? new[] { x0 + cut, yWeb, x1 - cut, yWeb, x1, yWeb + c, x1, yTip, x0, yTip, x0, yWeb + c } : new[] { x0, yTip, x1, yTip, x1, yWeb + c, x1 - cut, yWeb, x0 + cut, yWeb, x0, yWeb + c });
        }
        /// <summary>The same, upright across a beam (x0..x1 its thickness, z0..z1 between the flanges).</summary>
        public Iso RibUp(double x0, double x1, double yWeb, double yTip, double z0, double z1, double cut = 24)
        {
            double c = Math.Sign(yTip - yWeb) * cut;
            var p = c > 0 ? new[] { yWeb, z0 + cut, yWeb + c, z0, yTip, z0, yTip, z1, yWeb + c, z1, yWeb, z1 - cut } : new[] { yTip, z0, yWeb + c, z0, yWeb, z0 + cut, yWeb, z1 - cut, yWeb + c, z1, yTip, z1 };
            return Extrude(new P3(x0, 0, 0), Uy, Uz, x1 - x0, new[] { p }, Rib, LineOf(Rib), 1.2);
        }
        /// <summary>Rib under a plate, upright across a beam (x0..x1 its thickness), welded at y = yWeb and at the top; its free lower corner at yTip is cut.</summary>
        public Iso RibFree(double x0, double x1, double yWeb, double yTip, double z0, double z1)
        {
            double y = yWeb + (yTip - yWeb) / 3, z = z1 - (z1 - z0) / 3;
            var p = yTip > yWeb ? new[] { yWeb, z0, y, z0, yTip, z, yTip, z1, yWeb, z1 } : new[] { yTip, z, y, z0, yWeb, z0, yWeb, z1, yTip, z1 };
            return Extrude(new P3(x0, 0, 0), Uy, Uz, x1 - x0, new[] { p }, Rib, LineOf(Rib), 1.2);
        }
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

        /// <summary>Weld round a tube of radius r at height z, on the upper (dz > 0) or the lower side of a plate.</summary>
        public Iso WeldRing(double r, double z, double dr, double dz)
        {
            if (!Sketch.ShowWelds) return this;
            const int N = 48; double[] P(double q, int i) { double f = 2 * Math.PI * (i % N) / N; return new[] { q * Math.Cos(f), q * Math.Sin(f) }; }
            var cells = Enumerable.Range(0, N).Select(i => P(r, i).Concat(P(r + dr, i)).Concat(P(r + dr, i + 1)).Concat(P(r, i + 1)).ToArray()).ToArray();
            return Extrude(new P3(0, 0, Math.Min(z, z + dz)), Ux, Uy, Math.Abs(dz), cells, WeldInk, WeldInk, 0.6);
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

        /// <summary>Faces that do not lie in one plane, counted for tools/SketchSvg (fuzz).</summary>
        public static int Folded;

        static Node Build(List<Face> fs)
        {
            if (fs.Count == 0) return null;
            // a card without a picture is better than Revit closing: an exception can be caught, a stack overflow cannot
            System.Runtime.CompilerServices.RuntimeHelpers.EnsureSufficientExecutionStack();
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
                // the chosen face always stays here, also when its points do not lie quite in its plane: every step has fewer faces, so this ends
                if (f == best || lo >= -Eps && hi <= Eps) n.On.Add(f);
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
            var s = Sketch.Plain(); s.OneImage = true;
            Draw(Build(_faces), f =>
            {
                var q = new double[2 * f.P.Count];
                for (int i = 0; i < f.P.Count; i++) { q[2 * i] = ox + k * X(f.P[i]); q[2 * i + 1] = oy + k * Y(f.P[i]); }
                s.IsoFace(q, f.Fill);
                for (int i = 0; i < f.P.Count; i++)
                    if (f.Edge[i]) { int j = (i + 1) % f.P.Count; s.Line(q[2 * i], q[2 * i + 1], q[2 * j], q[2 * j + 1], f.Line, f.Sw); }
            });
            foreach (var g in _glass)
            {
                var q = g.SelectMany(p => new[] { ox + k * X(p), oy + k * Y(p) }).ToArray();
                s.IsoGlass(q, Column);
                for (int i = 1; i < g.Count; i += 2) { int j = (i + 1) % g.Count; s.Line(q[2 * i], q[2 * i + 1], q[2 * j], q[2 * j + 1], Mix(Column, White, 0.15), 0.7); }
            }
            return s;
        }
    }
}
