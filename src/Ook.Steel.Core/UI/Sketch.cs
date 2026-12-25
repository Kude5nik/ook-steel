using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
#if !SKETCH_NO_WPF
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
#endif

namespace Ook.Steel.Core.UI
{
    /// <summary>Colour (sRGB) of a sketch item. Kept free of WPF so the same pictures can also be written as SVG.</summary>
    public struct Ink3
    {
        public readonly byte R, G, B;
        public Ink3(byte r, byte g, byte b) { R = r; G = g; B = b; }
        public static Ink3 Hex(int rgb) => new Ink3((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        public string Css => $"#{R:x2}{G:x2}{B:x2}";
    }

    /// <summary>Sections of members in the pictures. Every kind always has the same pale colour in every picture.</summary>
    public enum MemberKind { ColumnI, ColumnRoundTube, ColumnSquareTube, BeamI, BeamChannel, BeamTube }

    /// <summary>Tiny vector sketch (drawing space 330 x 220) used for subtype previews.
    /// Members (columns, beams) are drawn pale, by section kind; connection parts (plates, bolts, welds) are strong.
    /// The picture is zoomed to the connection: members are cut off a little beyond the connection parts.</summary>
    public class Sketch
    {
        public const double W = 330, H = 220;
        public static readonly Ink3 Ink = Ink3.Hex(0x10131a), Plate = Ink3.Hex(0xc1121f), Bolt = Ink3.Hex(0x0b4f8a);
        public static readonly Ink3 Background = Ink3.Hex(0xffffff);

        /// <summary>Pale fill and outline of each member kind (one fixed pair per kind, the same in all plugins).</summary>
        public static (Ink3 fill, Ink3 line) MemberColors(MemberKind k)
        {
            switch (k)
            {
                case MemberKind.ColumnI: return (Ink3.Hex(0xdde7f1), Ink3.Hex(0x7d93a8));          // pale blue
                case MemberKind.ColumnRoundTube: return (Ink3.Hex(0xdcecd9), Ink3.Hex(0x7fa07a));  // pale green
                case MemberKind.ColumnSquareTube: return (Ink3.Hex(0xf1e6c8), Ink3.Hex(0xa8955f)); // pale sand
                case MemberKind.BeamI: return (Ink3.Hex(0xebe6f2), Ink3.Hex(0x968fab));            // pale lilac
                case MemberKind.BeamChannel: return (Ink3.Hex(0xf3e1e6), Ink3.Hex(0xa98591));      // pale rose
                default: return (Ink3.Hex(0xe0ecee), Ink3.Hex(0x7c9ba1));                          // BeamTube: pale cyan
            }
        }

        enum K { Rect, Line, Dot, Tri }
        class Item
        {
            public K Kind; public double X1, Y1, X2, Y2, R, Sw; public double[] Pts; public Ink3 C, FillC; public bool Fill, Dashed, Member; public double FillA; public string Plate;
        }
        readonly List<Item> _items = new List<Item>();
        bool _member;

        /// <summary>Following items are member geometry (pale, not used to find the zoom window).</summary>
        Sketch Members(bool on) { _member = on; return this; }

        public Sketch Rect(double x, double y, double w, double h, Ink3 c, bool fill = false, double sw = 2)
        {
            _items.Add(new Item { Kind = K.Rect, X1 = x, Y1 = y, X2 = x + w, Y2 = y + h, C = c, Sw = sw, Fill = fill, FillC = c, FillA = 0x50 / 255.0, Member = _member });
            return this;
        }
        public Sketch Solid(double x, double y, double w, double h, Ink3 c)
        {
            _items.Add(new Item { Kind = K.Rect, X1 = x, Y1 = y, X2 = x + w, Y2 = y + h, C = c, Sw = 0, Fill = true, FillC = c, FillA = 1, Member = _member });
            return this;
        }
        Sketch MemberRect(double x, double y, double w, double h, MemberKind k)
        {
            var (f, l) = MemberColors(k);
            _items.Add(new Item { Kind = K.Rect, X1 = x, Y1 = y, X2 = x + w, Y2 = y + h, C = l, Sw = 1.5, Fill = true, FillC = f, FillA = 1, Member = true });
            return this;
        }
        /// <summary>Member geometry drawn pale in its section colour (dimension views).</summary>
        public Sketch Mem(double x, double y, double w, double h, MemberKind k) => MemberRect(x, y, w, h, k);
        public Sketch MemLine(double x1, double y1, double x2, double y2, MemberKind k, bool dashed = false)
        { Members(true); Line(x1, y1, x2, y2, MemberColors(k).line, 1, dashed); return Members(false); }
        public Sketch Line(double x1, double y1, double x2, double y2, Ink3 c, double sw = 1.5, bool dashed = false)
        {
            _items.Add(new Item { Kind = K.Line, X1 = Math.Min(x1, x2), Y1 = Math.Min(y1, y2), X2 = Math.Max(x1, x2), Y2 = Math.Max(y1, y2), C = c, Sw = sw, Dashed = dashed, Member = _member,
                R = (x2 - x1) * (y2 - y1) < 0 ? -1 : 1 }); // R: +1 / -1 = which diagonal of the box
            return this;
        }
        /// <summary>Show fillet welds (filled triangles of the weld section) in the pictures.</summary>
        public static bool ShowWelds = true;
        /// <summary>Fillet weld seen in section: filled triangle in the corner (cx, cy), legs dx along x and dy along y (signed).</summary>
        public Sketch Weld(double cx, double cy, double dx, double dy)
        {
            if (!ShowWelds) return this;
            _items.Add(new Item { Kind = K.Tri, X1 = Math.Min(cx, cx + dx), Y1 = Math.Min(cy, cy + dy), X2 = Math.Max(cx, cx + dx), Y2 = Math.Max(cy, cy + dy),
                C = Ink, FillC = Ink, FillA = 1, Member = _member, Pts = new[] { cx, cy, cx + dx, cy, cx, cy + dy } });
            return this;
        }
        /// <summary>Triangle (haunch, gusset): outlined, filled like plates.</summary>
        public Sketch Tri(double x1, double y1, double x2, double y2, double x3, double y3, Ink3 c)
        {
            _items.Add(new Item { Kind = K.Tri, X1 = Math.Min(x1, Math.Min(x2, x3)), Y1 = Math.Min(y1, Math.Min(y2, y3)), X2 = Math.Max(x1, Math.Max(x2, x3)), Y2 = Math.Max(y1, Math.Max(y2, y3)),
                C = c, FillC = c, FillA = 0x50 / 255.0, Sw = 2, Member = _member, Pts = new[] { x1, y1, x2, y2, x3, y3 } });
            return this;
        }
        /// <summary>Closed polygon (x0, y0, x1, y1, ...): outlined, filled like plates (fillA = 1: solid fill, no outline when sw = 0).</summary>
        public Sketch Poly(double[] pts, Ink3 c, double fillA = 0x50 / 255.0, double sw = 2) => Poly(pts, c, c, fillA, sw, _member);
        Sketch Poly(double[] pts, Ink3 line, Ink3 fill, double fillA, double sw, bool member)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue;
            for (int j = 0; j + 1 < pts.Length; j += 2) { x0 = Math.Min(x0, pts[j]); x1 = Math.Max(x1, pts[j]); y0 = Math.Min(y0, pts[j + 1]); y1 = Math.Max(y1, pts[j + 1]); }
            _items.Add(new Item { Kind = K.Tri, X1 = x0, Y1 = y0, X2 = x1, Y2 = y1, C = line, FillC = fill, FillA = fillA, Sw = sw, Member = member, Pts = pts });
            return this;
        }
        /// <summary>One visible face of an isometric picture (Iso): opaque, outlined in its own colour so that no gaps show between pieces.</summary>
        /// <summary>Isometric picture (Iso.ToSketch): hundreds of small faces, drawn as one image instead of one WPF shape per face.</summary>
        internal bool OneImage;
        internal Sketch IsoGlass(double[] pts, Ink3 fill) => Poly(pts, fill, fill, 0.16, 0, false);
        internal Sketch IsoFace(double[] pts, Ink3 fill) => Poly(pts, fill, fill, 1, 0.8, false);
        /// <summary>Member outline (closed polygon) in member colours.</summary>
        public Sketch MemPoly(double[] pts, Ink3 fill, Ink3 line) => Poly(pts, line, fill, 1, 1.5, true);
        /// <summary>Points of a regular polygon with n corners round (cx, cy) (circles in plan: n = 48; octagon: n = 8, rotated by half a step).</summary>
        public static double[] Ngon(double cx, double cy, double r, int n, double rot = 0)
        {
            var pts = new double[2 * n];
            for (int j = 0; j < n; j++) { double f = rot + 2 * Math.PI * j / n; pts[2 * j] = cx + r * Math.Cos(f); pts[2 * j + 1] = cy + r * Math.Sin(f); }
            return pts;
        }
        /// <summary>Round tube in plan (member colours): outer circle, the hollow inside white with the wall line.</summary>
        public Sketch MemTube(double cx, double cy, double r, double wall, MemberKind k)
        {
            var (f, l) = MemberColors(k);
            Poly(Ngon(cx, cy, r, 48), l, f, 1, 1.5, true);
            return Poly(Ngon(cx, cy, r - wall, 48), l, Background, 1, 1, true);
        }

        /// <summary>Bolt seen from the side, axis horizontal in the picture: head outside xHead, nut outside xNut, shank between.</summary>
        public Sketch BoltH(double xHead, double xNut, double y, double r = 4)
        {
            double s = xNut > xHead ? 1 : -1, hk = 0.75 * r + 1, nk = 0.9 * r + 1;
            Line(xHead, y, xNut + s * (nk + 2), y, Bolt, 0.6 * r);
            Solid(s > 0 ? xHead - hk : xHead, y - 1.6 * r, hk, 3.2 * r, Bolt);   // head
            Solid(s > 0 ? xNut : xNut - nk, y - 1.6 * r, nk, 3.2 * r, Bolt);     // nut (+ washer)
            return this;
        }
        /// <summary>Bolt seen from the side, axis vertical in the picture: head outside yHead, nut outside yNut.</summary>
        public Sketch BoltV(double x, double yHead, double yNut, double r = 4)
        {
            double s = yNut > yHead ? 1 : -1, hk = 0.75 * r + 1, nk = 0.9 * r + 1;
            Line(x, yHead, x, yNut + s * (nk + 2), Bolt, 0.6 * r);
            Solid(x - 1.6 * r, s > 0 ? yHead - hk : yHead, 3.2 * r, hk, Bolt);
            Solid(x - 1.6 * r, s > 0 ? yNut : yNut - nk, 3.2 * r, nk, Bolt);
            return this;
        }
        public Sketch Dot(double cx, double cy, double r, Ink3 c)
        {
            _items.Add(new Item { Kind = K.Dot, X1 = cx - r, Y1 = cy - r, X2 = cx + r, Y2 = cy + r, R = r, C = c, Member = _member });
            return this;
        }

        /// <summary>Number of a plate, drawn where the plate is seen from its face (Pavel 2026-12-25). plate = <see cref="FieldDef.Part"/> of its fields; the window gives
        /// the numbers 1, 2, 3 in the order of the fields, a connection with one numbered plate shows none.</summary>
        public Sketch PlateNo(string plate, double cx, double cy)
        {
            const double r = 7.5;
            _items.Add(new Item { Kind = K.Dot, X1 = cx - r, Y1 = cy - r, X2 = cx + r, Y2 = cy + r, R = r, C = Plate, Plate = plate });
            return this;
        }
        /// <summary>Plates with a number in the picture as it is drawn now.</summary>
        public IEnumerable<string> Plates => _items.Where(i => i.Plate != null).Select(i => i.Plate).Distinct();

        // ---- dimensions for the dimensions window (key = parameter key; highlighted when its field has the focus) ----
        public static readonly Ink3 DimInk = Ink3.Hex(0x1f4e79), DimActive = Ink3.Hex(0xe8590c);
        class Dim { public double X1, Y1, X2, Y2, Ex1, Ey1, Ex2, Ey2, Lx, Ly, Out; public string Key, Label; public bool Ext, Leader; }
        readonly List<Dim> _dims = new List<Dim>();
        bool _fixed;
        /// <summary>A sketch drawn to fit the 330 x 220 space as is (no zoom), for dimension views.</summary>
        public static Sketch Plain() => new Sketch { _fixed = true };
        /// <summary>Parameter keys dimensioned in this sketch.</summary>
        public IEnumerable<string> DimKeys => _dims.Select(d => d.Key).Distinct();
        /// <summary>Horizontal dimension from x1 to x2 at height y; extension lines from yFrom (NaN: none).</summary>
        public Sketch DimH(double x1, double x2, double y, string key, string label, double yFrom = double.NaN)
        {
            _dims.Add(new Dim { X1 = x1, Y1 = y, X2 = x2, Y2 = y, Ext = !double.IsNaN(yFrom), Ex1 = x1, Ey1 = yFrom, Ex2 = x2, Ey2 = yFrom, Lx = (x1 + x2) / 2, Ly = y - 4, Key = key, Label = label });
            return this;
        }
        /// <summary>Horizontal dimension of a narrow gap: the line runs on to the right and carries the label beside the gap.</summary>
        public Sketch DimHSide(double x1, double x2, double y, string key, string label, double yFrom)
        {
            DimH(x1, x2, y, key, label, yFrom); var d = _dims[_dims.Count - 1]; d.Out = 20; d.Lx = x2 + 13;
            return this;
        }
        /// <summary>Vertical dimension from y1 to y2 at x; extension lines from xFrom (NaN: none). Label right of the line.</summary>
        public Sketch DimV(double x, double y1, double y2, string key, string label, double xFrom = double.NaN)
        {
            _dims.Add(new Dim { X1 = x, Y1 = y1, X2 = x, Y2 = y2, Ext = !double.IsNaN(xFrom), Ex1 = xFrom, Ey1 = y1, Ex2 = xFrom, Ey2 = y2, Lx = x + 9, Ly = (y1 + y2) / 2 + 3, Key = key, Label = label });
            return this;
        }
        /// <summary>Leader from a point on a part to a label (weld legs, thicknesses).</summary>
        public Sketch Tag(double x, double y, double lx, double ly, string key, string label)
        {
            _dims.Add(new Dim { X1 = x, Y1 = y, X2 = lx, Y2 = ly, Leader = true, Lx = lx + (lx >= x ? 6 : -6), Ly = ly + 3, Key = key, Label = label });
            return this;
        }
        /// <summary>Plain text note (e.g. "n rows").</summary>
        public Sketch Note(double x, double y, string text)
        {
            _dims.Add(new Dim { X1 = x, Y1 = y, X2 = x, Y2 = y, Leader = true, Lx = x, Ly = y, Key = "", Label = text });
            return this;
        }

        // ---- bolt rows that follow the number typed in the dimensions window (Pavel 2026-12-22: only the count changes, the layout stays) ----
        class Group
        {
            public string Key; public double A, B, Lo, Hi; public bool Inclusive; public int Drawn;
            public Action<Sketch, double> Draw; public Action<Sketch, double, double> Gap, Ends;
            public HashSet<Item> Items = new HashSet<Item>(); public HashSet<Dim> Dims = new HashSet<Dim>();
        }
        readonly List<Group> _groups = new List<Group>();

        static double[] Positions(double a, double b, int n, bool inclusive)
        {
            if (n <= 0) return new double[0];
            if (inclusive) return n == 1 ? new[] { (a + b) / 2 } : Enumerable.Range(0, n).Select(i => a + (b - a) * i / (n - 1)).ToArray();
            return Enumerable.Range(0, n).Select(i => a + (b - a) * (i + 1) / (n + 1)).ToArray();
        }

        /// <summary>Smallest distance between two drawn rows; with more rows the span grows towards Lo..Hi.</summary>
        const double MinPitch = 14;

        void DrawGroup(Group g, int n)
        {
            double a = g.A, b = g.B;
            if (g.Inclusive && n > 1 && (b - a) / (n - 1) < MinPitch && !double.IsNaN(g.Lo))
            {
                double need = MinPitch * (n - 1), mid = (a + b) / 2;
                a = Math.Max(g.Lo, mid - need / 2); b = Math.Min(g.Hi, a + need); a = Math.Max(g.Lo, b - need);
            }
            var pos = Positions(a, b, n, g.Inclusive);
            if (g.Ends != null && pos.Length > 0) g.Ends(this, pos[0], pos[pos.Length - 1]);
            foreach (var p in pos) g.Draw(this, p);
            if (g.Gap == null || pos.Length < 2) return;
            // pitch dimensions between neighbouring rows; when the rows stand close, only the first one keeps its label
            // rows close together: one pitch dimension in the middle, so its label stays clear of the edge distances
            if (Math.Abs(pos[1] - pos[0]) < 20) { int m = (pos.Length - 1) / 2; g.Gap(this, pos[m], pos[m + 1]); return; }
            for (int i = 0; i + 1 < pos.Length; i++) g.Gap(this, pos[i], pos[i + 1]);
        }

        /// <summary>Rows (or columns) of bolts whose number is the parameter <paramref name="key"/>: drawn <paramref name="drawn"/> times
        /// between a and b (inclusive: the first and last row stand on a and b; otherwise they stand strictly between a and b).
        /// draw(s, position) draws one row; gap(s, p, q) draws the pitch dimension between two rows. <see cref="WithCounts"/> redraws them.</summary>
        /// <param name="lo">with many rows the first and last may move out to lo..hi (NaN: they stay on a and b)</param>
        /// <param name="ends">draws what hangs on the first and last row (edge distances)</param>
        public Sketch Repeat(string key, double a, double b, int drawn, bool inclusive, Action<Sketch, double> draw, Action<Sketch, double, double> gap = null,
            double lo = double.NaN, double hi = double.NaN, Action<Sketch, double, double> ends = null)
        {
            var g = new Group { Key = key, A = a, B = b, Lo = lo, Hi = hi, Inclusive = inclusive, Drawn = drawn, Draw = draw, Gap = gap, Ends = ends };
            int i0 = _items.Count, d0 = _dims.Count;
            DrawGroup(g, drawn);
            for (int i = i0; i < _items.Count; i++) g.Items.Add(_items[i]);
            for (int i = d0; i < _dims.Count; i++) g.Dims.Add(_dims[i]);
            _groups.Add(g);
            return this;
        }

        /// <summary>Ticks can be joined: "cap&!capF" is 1 while cap is ticked and capF is not (a tick the connection does not have is off).</summary>
        static int? Number(string key, Func<string, int?> count) => key.IndexOf('&') < 0 && key[0] != '!' ? count(key)
            : key.Split('&').All(k => k[0] == '!' ? (count(k.Substring(1)) ?? 0) == 0 : (count(k) ?? 0) != 0) ? 1 : 0;

        /// <summary>A part of the picture that is there only while the ticks <paramref name="key"/> are set (or, with !, not set).</summary>
        public Sketch When(string key, bool drawn, Action<Sketch> draw) => Repeat(key, 0, 1, drawn ? 1 : 0, false, (s, _) => draw(s));

        static readonly HashSet<string> WeldKeys = new HashSet<string> { "kj", "kr", "krc", "seK", "capK", "capSK" };

        /// <summary>A copy with the bolt rows redrawn for the numbers now typed (count(key) = null: as drawn). Counts above 12 are drawn as 12.</summary>
        public Sketch WithCounts(Func<string, int?> count)
        {
            if (count == null) return this; bool bare = count("welds") == 0;   // tick "Build welds" off: no welds in the picture
            if (_groups.Count == 0 && !bare) return this;
            var items = new List<Item>(_items); var dims = new List<Dim>(_dims);
            var redo = new List<(Group g, int n)>();
            foreach (var g in _groups)
            {
                int? n = Number(g.Key, count);
                if (n == null || n.Value < 0 || n.Value == g.Drawn) continue;
                items.RemoveAll(g.Items.Contains); dims.RemoveAll(g.Dims.Contains);
                redo.Add((g, Math.Min(12, n.Value)));
            }
            if (redo.Count == 0 && !bare) return this;
            var fresh = new Sketch { _fixed = _fixed, _wide = _wide, _fx0 = _fx0, _fx1 = _fx1, _fy0 = _fy0, _fy1 = _fy1 };
            fresh._items.AddRange(items); fresh._dims.AddRange(dims);
            foreach (var (g, n) in redo) fresh.DrawGroup(g, n);
            if (bare)
            {
                fresh._items.RemoveAll(i => !i.Member && i.C.Css == Ink.Css);
                fresh._dims.RemoveAll(d => d.Key.StartsWith("kf", StringComparison.Ordinal) || WeldKeys.Contains(d.Key));
            }
            return fresh;
        }

        // ---- column wide, beam short (Pavel 2026-12-25): the pictures are drawn with a narrow column and the beam up to the edge ----
        double[] _wide;   // lo, hi: the column between its flanges, stretched by add; from rigid on x is drawn at the scale k; end: the beam is cut there; dx: centred
        Sketch _laid; int _laidOf;

        /// <summary>The column is stretched between lo and hi (its flanges and what stands on them keep their size) by up to <paramref name="most"/>, the
        /// beam is cut a little beyond the connection. Call it when the parts are drawn; parts added later follow.</summary>
        public Sketch Wide(double lo, double hi, double rigid, double most = 62)
        {
            const double limit = W - 6, least = 0.8;
            // the room to the right that each part and label needs
            var need = _items.Where(i => !i.Member).Select(i => (x: i.X2, more: 4.0)).ToList();
            foreach (var d in _dims) need.Add(d.Leader ? (Math.Max(d.X1, d.Lx), d.Lx >= d.X1 ? 48.0 : 4) : d.X1 == d.X2 ? (d.X1, 56.0) : (Math.Max(d.X1, d.X2), 6.0));
            need = need.Where(n => n.x > rigid).ToList();
            double add = most, k = 1;
            for (; add > 0; add -= 2)
            {
                k = need.Count == 0 ? 1 : Math.Min(1, need.Min(n => (limit - n.more - rigid - add) / (n.x - rigid)));
                if (k >= least) break;
            }
            if (add <= 0) { add = 0; k = 1; }
            double X(double x) => x <= rigid ? x + add : rigid + add + (x - rigid) * k;
            double end = Math.Min(W, Math.Max(X(rigid) + 60, need.Count == 0 ? 0 : need.Max(n => X(n.x) + Math.Min(n.more, 46)) + 6));
            // the picture starts where its left end is (a column at 0, a wall at 12)
            double left = Math.Max(0, Math.Min(_items.Min(i => i.X1), _dims.Count == 0 ? W : _dims.Min(d => Math.Min(d.X1, d.X2))));
            _wide = new[] { lo, hi, add, rigid, k, end, (W - end - left) / 2 }; _laid = null; return this;
        }

        /// <summary>The picture as it is shown.</summary>
        Sketch Laid()
        {
            if (_wide == null) return this; if (_laid != null && _laidOf == _items.Count + _dims.Count) return _laid;
            double lo = _wide[0], hi = _wide[1], add = _wide[2], rigid = _wide[3], k = _wide[4], end = _wide[5], dx = _wide[6];
            double X(double x) => x <= lo ? x : x < hi ? x + add * (x - lo) / (hi - lo) : x <= rigid ? x + add : rigid + add + (x - rigid) * k;
            var res = new Sketch { _fixed = _fixed, OneImage = OneImage };
            foreach (var i in _items)
            {
                var n = new Item { Kind = i.Kind, Y1 = i.Y1, Y2 = i.Y2, R = i.R, Sw = i.Sw, C = i.C, FillC = i.FillC, Fill = i.Fill, Dashed = i.Dashed, Member = i.Member, FillA = i.FillA, Plate = i.Plate };
                if (i.Kind == K.Dot) { double c = X((i.X1 + i.X2) / 2) + dx; n.X1 = c - i.R; n.X2 = c + i.R; res._items.Add(n); continue; }
                n.X1 = X(i.X1); n.X2 = X(i.X2);
                if (i.Pts != null)
                {
                    var pts = (double[])i.Pts.Clone(); for (int j = 0; j < pts.Length; j += 2) pts[j] = X(pts[j]);
                    if (i.Member) pts = Cut(pts, end); if (pts.Length < 6) continue;
                    for (int j = 0; j < pts.Length; j += 2) pts[j] += dx;
                    n.Pts = pts; n.X1 = Enumerable.Range(0, pts.Length / 2).Min(j => pts[2 * j]); n.X2 = Enumerable.Range(0, pts.Length / 2).Max(j => pts[2 * j]); res._items.Add(n); continue;
                }
                if (i.Member && n.X2 > end)
                {
                    if (n.X1 >= end) continue;
                    if (i.Kind == K.Line) { double y = (n.Y2 - n.Y1) * (n.X2 - end) / (n.X2 - n.X1); if (i.R > 0) n.Y2 -= y; else n.Y1 += y; }
                    n.X2 = end;
                }
                n.X1 += dx; n.X2 += dx; res._items.Add(n);
            }
            foreach (var d in _dims)
            {
                double x1 = X(d.X1) + dx, x2 = X(d.X2) + dx;
                res._dims.Add(new Dim { X1 = x1, Y1 = d.Y1, X2 = x2, Y2 = d.Y2, Ex1 = X(d.Ex1) + dx, Ey1 = d.Ey1, Ex2 = X(d.Ex2) + dx, Ey2 = d.Ey2, Ly = d.Ly, Out = d.Out, Key = d.Key, Label = d.Label, Ext = d.Ext, Leader = d.Leader,
                    Lx = d.Leader || d.Out > 0 || d.X1 == d.X2 ? x2 + d.Lx - d.X2 : (x1 + x2) / 2 });
            }
            _laidOf = _items.Count + _dims.Count; return _laid = res;
        }

        /// <summary>The part of a polygon left of x = end.</summary>
        static double[] Cut(double[] p, double end)
        {
            var res = new List<double>(); int n = p.Length / 2;
            for (int j = 0; j < n; j++)
            {
                double ax = p[2 * j], ay = p[2 * j + 1], bx = p[2 * ((j + 1) % n)], by = p[2 * ((j + 1) % n) + 1];
                if (ax <= end) { res.Add(ax); res.Add(ay); }
                if (ax <= end != bx <= end) { res.Add(end); res.Add(ay + (by - ay) * (end - ax) / (bx - ax)); }
            }
            return res.ToArray();
        }

        // ---- zoom window: connection parts + the column, with a margin, at the picture's aspect ratio ----
        double _fx0 = double.NaN, _fx1, _fy0, _fy1;   // area that must stay visible (column width at the beam)
        const double Pad = 18;

        /// <summary>The visible window (x0, y0) and the zoom factor, in drawing units.</summary>
        (double x0, double y0, double k) View()
        {
            if (_fixed) return (0, 0, 1);
            var parts = _items.Where(i => !i.Member).ToList();
            double x0 = parts.Count > 0 ? parts.Min(i => i.X1) : 0, x1 = parts.Count > 0 ? parts.Max(i => i.X2) : W;
            double y0 = parts.Count > 0 ? parts.Min(i => i.Y1) : 0, y1 = parts.Count > 0 ? parts.Max(i => i.Y2) : H;
            if (!double.IsNaN(_fx0)) { x0 = Math.Min(x0, _fx0); x1 = Math.Max(x1, _fx1); y0 = Math.Min(y0, _fy0); y1 = Math.Max(y1, _fy1); }
            x0 -= Pad; x1 += Pad; y0 -= Pad; y1 += Pad;
            x1 = Math.Max(x1, x0 + 1.25 * (y1 - y0));  // leave some beam visible on the right
            double w = x1 - x0, h = y1 - y0;
            if (w / h < W / H) { double nw = h * W / H; w = nw; } else { double nh = w * H / W; y0 -= (nh - h) / 2; h = nh; }
            if (w > W) { w = W; h = H; }
            x0 = Math.Max(0, Math.Min(W - w, x0)); y0 = Math.Max(0, Math.Min(H - h, y0));
            return (x0, y0, W / w);
        }

        // ---- labels of the dimensions: letter and present size ("p1 = 70"), moved apart where they would touch (Pavel 2026-12-23) ----
        class Tagged { public Dim D; public string Text; public double X, Y, W, H = 10.5, X0, Y0; public bool Moved; }
        static double TextW(string t, double size = 9)
        {
            double w = 0; foreach (char ch in t) w += ch == ' ' ? 2.6 : ch == '.' || ch == '1' && size < 9 ? 3 : ch == 'M' || ch == '=' || ch == '×' ? 7 : 5.5;
            return w * size / 9 + 4;
        }
        static double Common(double x, double y, double w, double h, double x2, double y2, double w2, double h2)
        {
            double a = Math.Min(x + w, x2 + w2) - Math.Max(x, x2), b = Math.Min(y + h, y2 + h2) - Math.Max(y, y2);
            return a > 0 && b > 0 ? a * b : 0;
        }

        /// <summary>Places of all labels. value(key): present size of a field as text (null: the letter only). A size that finds no free
        /// place is left out (the letter stays), so labels never cover each other.</summary>
        List<Tagged> Labels(string active, Func<string, string> value, Func<string, int?> number = null)
        {
            var notes = _dims.Where(d => d.Key == "").Select(d => (x: d.Lx, y: d.Ly - 8, w: TextW(d.Label, 8), h: 9.5)).ToList();
            var (vx, vy, k) = View();
            // bolts and welds: better not covered
            var marks = _items.Where(i => !i.Member && (i.Plate == null || number?.Invoke(i.Plate) != null) && (i.Kind == K.Dot || i.FillA >= 1 && i.Fill || i.Kind == K.Tri && i.FillA >= 1))
                .Select(i => (x: (i.X1 - vx) * k, y: (i.Y1 - vy) * k, w: (i.X2 - i.X1) * k, h: (i.Y2 - i.Y1) * k)).ToList();
            // plate outlines: a label across one hides the edge and is hard to read (Pavel 2026-12-24)
            var edges = new List<(double x, double y, double w, double h)>();
            foreach (var i in _items.Where(i => !i.Member && i.Sw >= 1.5 && (i.Kind == K.Rect || i.Kind == K.Line)))
            {
                double ax = (Math.Min(i.X1, i.X2) - vx) * k, ay = (Math.Min(i.Y1, i.Y2) - vy) * k, bx = (Math.Max(i.X1, i.X2) - vx) * k, by = (Math.Max(i.Y1, i.Y2) - vy) * k;
                if (i.Kind == K.Rect) { edges.Add((ax, ay - 1, bx - ax, 2)); edges.Add((ax, by - 1, bx - ax, 2)); edges.Add((ax - 1, ay, 2, by - ay)); edges.Add((bx - 1, ay, 2, by - ay)); }
                else if (bx - ax < 1 || by - ay < 1) edges.Add((ax - 1, ay - 1, bx - ax + 2, by - ay + 2));
            }
            var all = new List<Tagged>(); var valued = new HashSet<string>();
            foreach (var d in _dims.Where(d => d.Key != ""))
            {
                string v = value?.Invoke(d.Key), t = d.Label;
                if (!string.IsNullOrEmpty(v) && v.Length <= 8 && !t.Contains("=") && valued.Add(d.Key)) t += " = " + v;
                all.Add(new Tagged { D = d, Text = t });
            }
            void Default(Tagged l)
            {
                l.W = TextW(l.Text); var d = l.D; bool vert = !d.Leader && d.X1 == d.X2;
                l.X0 = vert ? d.Lx - 2 : d.Leader ? d.Lx < d.X1 ? d.Lx - l.W + 2 : d.Lx - 2 : d.Lx - l.W / 2; l.Y0 = d.Ly - 8.5;
            }
            foreach (var l in all) { Default(l); l.X = l.X0; l.Y = l.Y0; }
            double Hard(Tagged l, double x, double y)
            {
                double c = 0;
                foreach (var o in all) if (o != l) c += Common(x, y, l.W, l.H, o.X, o.Y, o.W, o.H);
                foreach (var n in notes) c += Common(x, y, l.W, l.H, n.x, n.y, n.w, n.h);
                return c + l.W * l.H - Common(x, y, l.W, l.H, 1, 1, W - 2, H - 2);
            }
            double Soft(Tagged l, double x, double y)
            {
                double c = 0;
                foreach (var m in marks) c += (m.w > 14.5 * k ? 4 : 0.5) * Common(x, y, l.W, l.H, m.x, m.y, m.w, m.h);
                foreach (var m in edges) c += 1.0 * Common(x, y, l.W, l.H, m.x, m.y, m.w, m.h);
                foreach (var d in _dims)
                    if (d.Key != "") c += (d == l.D ? 0.8 : 1.2) * Common(x, y, l.W, l.H, Math.Min(d.X1, d.X2) - 0.5, Math.Min(d.Y1, d.Y2) - 0.5, Math.Abs(d.X2 - d.X1) + 1, Math.Abs(d.Y2 - d.Y1) + 1);
                return c + 0.9 * Math.Sqrt((x - l.X0) * (x - l.X0) + (y - l.Y0) * (y - l.Y0));
            }
            void Best(Tagged l)
            {
                Default(l); double best = double.MaxValue, bx = l.X0, by = l.Y0;
                for (int i = -10; i <= 10; i++)
                    for (int j = -16; j <= 16; j++)
                    {
                        double x = l.X0 + 5 * i, y = l.Y0 + 2 * j, c = 50 * Hard(l, x, y) + Soft(l, x, y);
                        if (c < best - 1e-6) { best = c; bx = x; by = y; }
                    }
                l.X = bx; l.Y = by;
            }
            var order = all.OrderByDescending(l => l.D.Key == active).ThenBy(l => l.Text.Length).ToList();
            for (int round = 0; round < 4; round++) foreach (var l in order) Best(l);
            foreach (var l in Enumerable.Reverse(order))
                if (l.Text != l.D.Label && Hard(l, l.X, l.Y) > 0.5) { l.Text = l.D.Label; Best(l); }
            foreach (var l in all) l.Moved = Math.Abs(l.Y - l.Y0) > 9 || Math.Abs(l.X - l.X0) > l.W * 0.7;
            return all;
        }
        /// <summary>Thin line from a moved label back to its dimension: (x1, y1) on the label, (x2, y2) on the dimension.</summary>
        static (double x1, double y1, double x2, double y2) Pointer(Tagged l)
        {
            double tx = l.D.Leader ? l.D.X2 : (l.D.X1 + l.D.X2) / 2, ty = l.D.Leader ? l.D.Y2 : (l.D.Y1 + l.D.Y2) / 2;
            return (Math.Max(l.X, Math.Min(l.X + l.W, tx)), Math.Max(l.Y, Math.Min(l.Y + l.H, ty)), tx, ty);
        }
        /// <summary>Labels that still touch each other or leave the picture (picture sheets check this; 0 = fine), and sizes left out.</summary>
        public (int touching, int leftOut) LabelProblems(string active, Func<string, string> value, Func<string, int?> number = null)
        {
            if (_wide != null) return Laid().LabelProblems(active, value, number);
            var l = Labels(active, value, number); int bad = 0;
            foreach (var i in _items.Where(i => i.Plate != null && number?.Invoke(i.Plate) != null))
            {
                var (vx, vy, k) = View(); if (l.Any(t => Common(t.X, t.Y, t.W, t.H, (i.X1 - vx) * k, (i.Y1 - vy) * k, 2 * i.R * k, 2 * i.R * k) > 6)) bad++;
                if (_items.Any(o => o.Plate == null && !o.Member && o.Kind == K.Dot && Common(o.X1, o.Y1, 2 * o.R, 2 * o.R, i.X1, i.Y1, 2 * i.R, 2 * i.R) > 1)) bad++;   // a bolt under the number
            }
            for (int i = 0; i < l.Count; i++)
            {
                if (l[i].X < 0 || l[i].Y < 0 || l[i].X + l[i].W > W || l[i].Y + l[i].H > H) bad++;
                for (int j = 0; j < i; j++) if (Common(l[i].X, l[i].Y, l[i].W, l[i].H, l[j].X, l[j].Y, l[j].W, l[j].H) > 0.5) bad++;
            }
            return (bad, value == null ? 0 : l.Select(x => x.D.Key).Distinct().Count(key => { var v = value(key); return !string.IsNullOrEmpty(v) && v.Length <= 8 && l.All(x => x.D.Key != key || x.Text == x.D.Label); }));
        }

        // ---- SVG (to show the same pictures outside Revit) ----
        static string F(double v) { var s = v.ToString("0.##", CultureInfo.InvariantCulture); return s == "-0" ? "0" : s; }
        public string ToSvg(double width, string active = null, Func<string, string> value = null, Func<string, int?> number = null)
        {
            if (_wide != null) return Laid().ToSvg(width, active, value, number);
            var (vx, vy, k) = View();
            double sw = Math.Min(k, 1.4);
            var sb = new StringBuilder();
            sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {F(W)} {F(H)}\" width=\"{F(width)}\" height=\"{F(width * H / W)}\">");
            sb.Append($"<rect width=\"{F(W)}\" height=\"{F(H)}\" fill=\"{Background.Css}\"/>");
            foreach (var i in _items.OrderBy(x => x.Plate != null))
            {
                double X(double x) => (x - vx) * k; double Y(double y) => (y - vy) * k;
                switch (i.Kind)
                {
                    case K.Rect:
                        sb.Append($"<rect x=\"{F(X(i.X1))}\" y=\"{F(Y(i.Y1))}\" width=\"{F((i.X2 - i.X1) * k)}\" height=\"{F((i.Y2 - i.Y1) * k)}\" fill=\"{(i.Fill ? i.FillC.Css : "none")}\""
                            + (i.Fill && i.FillA < 1 ? $" fill-opacity=\"{F(i.FillA)}\"" : "")
                            + (i.Sw > 0 ? $" stroke=\"{i.C.Css}\" stroke-width=\"{F(i.Sw * sw)}\"" : "") + "/>");
                        break;
                    case K.Line:
                        double ya = i.R > 0 ? i.Y1 : i.Y2, yb = i.R > 0 ? i.Y2 : i.Y1;
                        string dash = i.Dashed ? $" stroke-dasharray=\"{F(4 * sw)} {F(3 * sw)}\"" : "";
                        sb.Append($"<line x1=\"{F(X(i.X1))}\" y1=\"{F(Y(ya))}\" x2=\"{F(X(i.X2))}\" y2=\"{F(Y(yb))}\" stroke=\"{i.C.Css}\" stroke-width=\"{F(i.Sw * sw)}\"{dash}/>");
                        break;
                    case K.Tri:
                        var pp = string.Join(" ", Enumerable.Range(0, i.Pts.Length / 2).Select(j => $"{F(X(i.Pts[2 * j]))},{F(Y(i.Pts[2 * j + 1]))}"));
                        sb.Append($"<polygon points=\"{pp}\" fill=\"{i.FillC.Css}\"" + (i.FillA < 1 ? $" fill-opacity=\"{F(i.FillA)}\"" : "") + (i.Sw > 0 ? $" stroke=\"{i.C.Css}\" stroke-width=\"{F(i.Sw * sw)}\" stroke-linejoin=\"round\"" : "") + "/>");
                        break;
                    case K.Dot when i.Plate != null:
                        if (!(number?.Invoke(i.Plate) is int no)) break;
                        sb.Append($"<circle cx=\"{F(X((i.X1 + i.X2) / 2))}\" cy=\"{F(Y((i.Y1 + i.Y2) / 2))}\" r=\"{F(i.R * k)}\" fill=\"#ffffff\" stroke=\"{i.C.Css}\" stroke-width=\"1.4\"/>"
                            + $"<text x=\"{F(X((i.X1 + i.X2) / 2))}\" y=\"{F(Y((i.Y1 + i.Y2) / 2) + 3.8)}\" text-anchor=\"middle\" font-size=\"10.5\" font-weight=\"700\" fill=\"{i.C.Css}\" font-family=\"Segoe UI,Arial\">{no}</text>");
                        break;
                    case K.Dot:
                        sb.Append($"<circle cx=\"{F(X((i.X1 + i.X2) / 2))}\" cy=\"{F(Y((i.Y1 + i.Y2) / 2))}\" r=\"{F(i.R * k)}\" fill=\"{i.C.Css}\"/>");
                        break;
                }
            }
            foreach (var d in _dims)
            {
                bool on = d.Key == active && d.Key != "";
                string c = (on ? DimActive : DimInk).Css, w = F(on ? 1.6 : 0.7);
                if (d.Key == "" ) { sb.Append($"<text x=\"{F(d.Lx)}\" y=\"{F(d.Ly)}\" font-size=\"8\" fill=\"#6b5b7b\" font-family=\"Segoe UI,Arial\">{d.Label}</text>"); continue; }
                if (d.Ext) sb.Append($"<line x1=\"{F(d.Ex1)}\" y1=\"{F(d.Ey1)}\" x2=\"{F(d.X1)}\" y2=\"{F(d.Y1)}\" stroke=\"{c}\" stroke-width=\"0.4\" stroke-dasharray=\"2 1.5\"/><line x1=\"{F(d.Ex2)}\" y1=\"{F(d.Ey2)}\" x2=\"{F(d.X2)}\" y2=\"{F(d.Y2)}\" stroke=\"{c}\" stroke-width=\"0.4\" stroke-dasharray=\"2 1.5\"/>");
                sb.Append($"<line x1=\"{F(d.X1 - d.Out / 4)}\" y1=\"{F(d.Y1)}\" x2=\"{F(d.X2 + d.Out)}\" y2=\"{F(d.Y2)}\" stroke=\"{c}\" stroke-width=\"{w}\"/>");
                if (!d.Leader) foreach (var (x, y) in new[] { (d.X1, d.Y1), (d.X2, d.Y2) }) sb.Append($"<line x1=\"{F(x - 2.5)}\" y1=\"{F(y + 2.5)}\" x2=\"{F(x + 2.5)}\" y2=\"{F(y - 2.5)}\" stroke=\"{c}\" stroke-width=\"{w}\"/>");
            }
            foreach (var l in Labels(active, value, number))
            {
                bool on = l.D.Key == active; string c = (on ? DimActive : DimInk).Css;
                if (l.Moved) { var (x1, y1, x2, y2) = Pointer(l); sb.Append($"<line x1=\"{F(x1)}\" y1=\"{F(y1)}\" x2=\"{F(x2)}\" y2=\"{F(y2)}\" stroke=\"{c}\" stroke-width=\"0.4\"/>"); }
                sb.Append($"<rect x=\"{F(l.X)}\" y=\"{F(l.Y)}\" width=\"{F(l.W)}\" height=\"{F(l.H)}\" rx=\"2\" fill=\"{(on ? c : "#ffffff")}\"{(on ? "" : " fill-opacity=\"0.7\"")}/>");
                sb.Append($"<text x=\"{F(l.X + l.W / 2)}\" y=\"{F(l.Y + 8.3)}\" text-anchor=\"middle\" font-size=\"9\" font-style=\"italic\" font-weight=\"700\" fill=\"{(on ? "#ffffff" : c)}\" font-family=\"Segoe UI,Arial\">{l.Text}</text>");
            }
            return sb.Append("</svg>").ToString();
        }

#if !SKETCH_NO_WPF
        static Color C(Ink3 c, double a = 1) => Color.FromArgb((byte)Math.Round(a * 255), c.R, c.G, c.B);
        FrameworkElement AsImage(double width)
        {
            var (vx, vy, k) = View(); double sw = Math.Min(k, 1.4);
            Point Pt(double x, double y) => new Point((x - vx) * k, (y - vy) * k);
            var brushes = new Dictionary<(Ink3, double), Brush>(); var pens = new Dictionary<(Ink3, double), Pen>();
            Brush B(Ink3 c, double a = 1) { if (!brushes.TryGetValue((c, a), out var b)) { b = new SolidColorBrush(C(c, a)); b.Freeze(); brushes[(c, a)] = b; } return b; }
            Pen P(Ink3 c, double w) { if (!pens.TryGetValue((c, w), out var q)) { q = new Pen(B(c), w * sw) { LineJoin = PenLineJoin.Bevel }; q.Freeze(); pens[(c, w)] = q; } return q; }
            var g = new DrawingGroup();
            using (var dc = g.Open())
            {
                var all = new Rect(0, 0, W, H);
                dc.PushClip(new RectangleGeometry(all)); dc.DrawRectangle(B(Background), null, all);   // also fixes the size of the image
                foreach (var i in _items)
                    if (i.Kind == K.Line) dc.DrawLine(P(i.C, i.Sw), Pt(i.X1, i.R > 0 ? i.Y1 : i.Y2), Pt(i.X2, i.R > 0 ? i.Y2 : i.Y1));
                    else if (i.Kind == K.Tri)
                    {
                        var geo = new StreamGeometry();
                        using (var o = geo.Open())
                        {
                            o.BeginFigure(Pt(i.Pts[0], i.Pts[1]), true, true);
                            for (int j = 2; j < i.Pts.Length; j += 2) o.LineTo(Pt(i.Pts[j], i.Pts[j + 1]), true, false);
                        }
                        geo.Freeze(); dc.DrawGeometry(B(i.FillC, i.FillA), i.Sw > 0 ? P(i.C, i.Sw) : null, geo);
                    }
                dc.Pop();
            }
            g.Freeze(); var img = new DrawingImage(g); img.Freeze();
            return new Image { Source = img, Width = width, Height = width * H / W, Stretch = Stretch.Uniform };
        }

        public FrameworkElement ToElement(double width, string active = null, Func<string, string> value = null, Func<string, int?> number = null)
        {
            if (_wide != null) return Laid().ToElement(width, active, value, number);
            if (OneImage) return AsImage(width);
            var (vx, vy, k) = View();
            double sw = Math.Min(k, 1.4);
            var c = new Canvas { Width = W, Height = H, Background = new SolidColorBrush(C(Background)), ClipToBounds = true };
            foreach (var i in _items.OrderBy(x => x.Plate != null))
            {
                double X(double x) => (x - vx) * k; double Y(double y) => (y - vy) * k;
                if (i.Plate != null)
                {
                    if (!(number?.Invoke(i.Plate) is int no)) continue; var ink = new SolidColorBrush(C(i.C));
                    var mark = new Border { Width = 2 * i.R * k, Height = 2 * i.R * k, CornerRadius = new CornerRadius(i.R * k), Background = Brushes.White, BorderBrush = ink, BorderThickness = new Thickness(1.4),
                        Child = new TextBlock { Text = no.ToString(), FontSize = 10, FontWeight = FontWeights.Bold, Foreground = ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
                    Canvas.SetLeft(mark, X(i.X1)); Canvas.SetTop(mark, Y(i.Y1)); c.Children.Add(mark); continue;
                }
                Shape s;
                switch (i.Kind)
                {
                    case K.Rect:
                        s = new Rectangle { Width = (i.X2 - i.X1) * k, Height = (i.Y2 - i.Y1) * k };
                        if (i.Fill) s.Fill = new SolidColorBrush(C(i.FillC, i.FillA));
                        if (i.Sw > 0) { s.Stroke = new SolidColorBrush(C(i.C)); s.StrokeThickness = i.Sw * sw; }
                        Canvas.SetLeft(s, X(i.X1)); Canvas.SetTop(s, Y(i.Y1));
                        break;
                    case K.Line:
                        double ya = i.R > 0 ? i.Y1 : i.Y2, yb = i.R > 0 ? i.Y2 : i.Y1;
                        var l = new Line { X1 = X(i.X1), Y1 = Y(ya), X2 = X(i.X2), Y2 = Y(yb), Stroke = new SolidColorBrush(C(i.C)), StrokeThickness = i.Sw * sw };
                        if (i.Dashed) l.StrokeDashArray = new DoubleCollection { 4, 3 };
                        s = l; break;
                    case K.Tri:
                        s = new Polygon { Fill = new SolidColorBrush(C(i.FillC, i.FillA)), Stroke = i.Sw > 0 ? new SolidColorBrush(C(i.C)) : null, StrokeThickness = i.Sw * sw, Points = new PointCollection(Enumerable.Range(0, i.Pts.Length / 2).Select(j => new Point(X(i.Pts[2 * j]), Y(i.Pts[2 * j + 1])))) };
                        break;
                    default:
                        s = new Ellipse { Width = 2 * i.R * k, Height = 2 * i.R * k, Fill = new SolidColorBrush(C(i.C)) };
                        Canvas.SetLeft(s, X(i.X1)); Canvas.SetTop(s, Y(i.Y1));
                        break;
                }
                c.Children.Add(s);
            }
            foreach (var d in _dims)
            {
                bool on = d.Key == active && d.Key != "";
                var br = new SolidColorBrush(C(on ? DimActive : DimInk)); double w = on ? 1.6 : 0.7;
                if (d.Key == "")
                {
                    var nt = new TextBlock { Text = d.Label, FontSize = 8, Foreground = new SolidColorBrush(Color.FromRgb(0x6b, 0x5b, 0x7b)) };
                    Canvas.SetLeft(nt, d.Lx); Canvas.SetTop(nt, d.Ly - 9); c.Children.Add(nt); continue;
                }
                if (d.Ext)
                {
                    c.Children.Add(new Line { X1 = d.Ex1, Y1 = d.Ey1, X2 = d.X1, Y2 = d.Y1, Stroke = br, StrokeThickness = 0.4, StrokeDashArray = new DoubleCollection { 4, 3 } });
                    c.Children.Add(new Line { X1 = d.Ex2, Y1 = d.Ey2, X2 = d.X2, Y2 = d.Y2, Stroke = br, StrokeThickness = 0.4, StrokeDashArray = new DoubleCollection { 4, 3 } });
                }
                c.Children.Add(new Line { X1 = d.X1 - d.Out / 4, Y1 = d.Y1, X2 = d.X2 + d.Out, Y2 = d.Y2, Stroke = br, StrokeThickness = w });
                if (!d.Leader) foreach (var (x, y) in new[] { (d.X1, d.Y1), (d.X2, d.Y2) }) c.Children.Add(new Line { X1 = x - 2.5, Y1 = y + 2.5, X2 = x + 2.5, Y2 = y - 2.5, Stroke = br, StrokeThickness = w });
            }
            foreach (var l in Labels(active, value, number))
            {
                bool on = l.D.Key == active; var br = new SolidColorBrush(C(on ? DimActive : DimInk));
                if (l.Moved) { var (x1, y1, x2, y2) = Pointer(l); c.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = br, StrokeThickness = 0.4 }); }
                var tb = new TextBlock { Text = l.Text, FontSize = 9, LineHeight = l.H, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, FontStyle = FontStyles.Italic, FontWeight = FontWeights.Bold,
                    Foreground = on ? Brushes.White : br, TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                // a wider font on this PC is made smaller instead of growing over its neighbours
                var box = new Border { Width = l.W, Height = l.H, CornerRadius = new CornerRadius(2), Background = on ? (Brush)br : new SolidColorBrush(Color.FromArgb(0xb3, 0xff, 0xff, 0xff)),
                    Child = new Viewbox { Child = tb, StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform } };
                Canvas.SetLeft(box, l.X); Canvas.SetTop(box, l.Y); c.Children.Add(box);
            }
            return new Viewbox { Child = c, Width = width, Height = width * H / W, Stretch = Stretch.Uniform };
        }

#endif

        // ---- member backgrounds (pale, one colour per section kind) ----
        Sketch Column(double x, double line1, double line2, bool dashed, MemberKind kind)
        {
            Members(true);
            var (_, ln) = MemberColors(kind);
            MemberRect(x, -60, 70, 340, kind);   // runs past the picture edges: members are shown cut, never with an end
            Line(line1, -60, line1, 280, ln, 1.5, dashed).Line(line2, -60, line2, 280, ln, 1.5, dashed);
            _fx0 = x; _fx1 = x + 70; _fy0 = 70; _fy1 = 150;   // keep the whole column width beside the beam in view
            return Members(false);
        }
        Sketch IBeam(double beamStartX)
        {
            Members(true);
            var (_, ln) = MemberColors(MemberKind.BeamI);
            MemberRect(beamStartX, 70, 400 - beamStartX, 80, MemberKind.BeamI);
            Line(beamStartX, 77, 400, 77, ln).Line(beamStartX, 143, 400, 143, ln);
            return Members(false);
        }

        Sketch IBeamLeft(double beamEndX)
        {
            Members(true);
            var (_, ln) = MemberColors(MemberKind.BeamI);
            MemberRect(-70, 70, beamEndX + 70, 80, MemberKind.BeamI);
            Line(-70, 77, beamEndX, 77, ln).Line(-70, 143, beamEndX, 143, ln);
            return Members(false);
        }
        /// <summary>Beams on both sides of an I-column (column in the middle, seen on the flange or from the flange tips).</summary>
        public static Sketch BeamColumnBeam(bool web, double gapL = 10, double gapR = 10)
        {
            var s = new Sketch().Column(130, web ? 163 : 139, web ? 167 : 191, web, MemberKind.ColumnI);
            return s.IBeamLeft(130 - gapL).IBeam(200 + gapR);
        }

        /// <summary>I-column on the left (seen on the flange), I-beam on the right.</summary>
        public static Sketch ColumnBeam(double beamStartX = 120) => new Sketch().Column(40, 49, 101, false, MemberKind.ColumnI).IBeam(beamStartX);

        /// <summary>I-column seen from the flange tips (web in the middle, dashed), I-beam framing into the web.</summary>
        public static Sketch ColumnWebBeam(double beamStartX = 122) => new Sketch().Column(40, 73, 77, true, MemberKind.ColumnI).IBeam(beamStartX);

        /// <summary>Round tube column (wall lines), I-beam on the right.</summary>
        public static Sketch RoundTubeBeam(double beamStartX = 120) => new Sketch().Column(40, 46, 104, true, MemberKind.ColumnRoundTube).IBeam(beamStartX);

        /// <summary>Square tube column (wall lines), I-beam on the right.</summary>
        public static Sketch SquareTubeBeam(double beamStartX = 120) => new Sketch().Column(40, 46, 104, true, MemberKind.ColumnSquareTube).IBeam(beamStartX);
    }
}
