using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;

namespace Ook.Steel.Core
{
    /// <summary>What the user chose in the Node Views window.</summary>
    public class NodeViewOptions
    {
        public string Name = "";
        public int Scale = 10;
        public List<string> Sides = new List<string>();   // Front, Right, Back, Left, Top, Bottom (order of NodeViews.AllSides)
        public bool View3D = true;
        public bool Hidden;                               // edges behind other parts as dashed lines; off by default (Pavel 2026-12-24)
        public bool Rotate;                               // sides turned to the nearest column (object) face
        public bool Dims; public ElementId DimType;       // dimensions at once (pictures for tests); the user adds them per view in Connection Templates
        public bool UseBox;                               // limits = section box of the open 3D view
    }

    /// <summary>Sides, 3D view and scale chosen last in "Node Views": the next new node starts with them (Pavel 2026-12-24). One line: "Front,Right,Top,3D;10;0", the last number: hidden lines.</summary>
    static class LastNodeViews
    {
        static string PathName => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ook", "SteelConnections", "last-node-views.txt");
        public static void Into(NodeViewOptions o)
        {
            try
            {
                if (!System.IO.File.Exists(PathName)) return;
                var s = System.IO.File.ReadAllText(PathName).Trim().Split(';'); if (s.Length < 2) return;
                var names = s[0].Split(','); var sides = NodeViews.AllSides.Where(names.Contains).ToList(); bool v3 = names.Contains("3D");
                if (sides.Count == 0 && !v3 || !int.TryParse(s[1], out var scale) || scale < 1 || scale > 1000) return;
                o.Sides = sides; o.View3D = v3; o.Scale = scale; o.Hidden = s.Length > 2 && s[2] == "1";
            }
            catch (Exception ex) { Log.Write("Last node views: " + ex.Message); }
        }
        public static void Set(NodeViewOptions o)
        {
            try
            {
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathName));
                System.IO.File.WriteAllText(PathName, string.Join(",", o.Sides.Concat(o.View3D ? new[] { "3D" } : new string[0])) + ";" + o.Scale + ";" + (o.Hidden ? "1" : "0"));
            }
            catch (Exception ex) { Log.Write("Last node views: " + ex.Message); }
        }
    }

    /// <summary>
    /// "Node Views": sections of one node or of any selected objects from the sides of Revit's ViewCube (Pavel 2026-12-22: by the cube, not
    /// by the beam, because a node can have 2–4 beams) and a separate 3D view cropped to them. Views are named "&lt;name&gt; A, B, C…" and
    /// "&lt;name&gt; 3D". Every view carries what it was made for, so running the tool again updates it (dimensions and sheets are kept).
    /// </summary>
    public static class NodeViews
    {
        public static readonly string[] AllSides = { "Front", "Right", "Back", "Left", "Top", "Bottom" };
        const string Id3D = "3D";
        /// <summary>Beam and column shown beyond the parts of the node on every side, mm.</summary>
        const double MarginMm = 200;

        // ---------- what is shown ----------

        /// <summary>What the views are made for: Ook connections of one node, any other elements, or just the section box of a 3D view.</summary>
        public class Source
        {
            public List<ConnectionRecord> Conns = new List<ConnectionRecord>();
            public List<Element> Elements = new List<Element>();
            public View3D BoxView;                      // open 3D view with an active section box, or null
            public bool FromBox;                        // nothing was selected: the section box is the only limit
            public bool BoxOnly => Conns.Count == 0 && Elements.Count == 0;
        }

        static bool IsCat(Element e, BuiltInCategory c) => e?.Category != null && Ids.Value(e.Category.Id) == (long)c;
        static bool IsColumn(Element e) => Pairs.IsColumn(e) || IsCat(e, BuiltInCategory.OST_Columns);

        /// <summary>Groups and assemblies are replaced by their elements; annotations and elements without a size are left out.</summary>
        static List<Element> Physical(Document doc, IEnumerable<Element> els)
        {
            var res = new Dictionary<long, Element>();
            void Take(Element e, int depth)
            {
                if (e == null || depth > 10) return;
                if (e is Group g) { foreach (var id in g.GetMemberIds()) Take(doc.GetElement(id), depth + 1); return; }
                if (e is AssemblyInstance a) { foreach (var id in a.GetMemberIds()) Take(doc.GetElement(id), depth + 1); return; }
                if (e.ViewSpecific || e is View || e is DatumPlane || e.Category == null || e.Category.CategoryType != CategoryType.Model || e.get_BoundingBox(null) == null) return;
                res[Ids.Value(e.Id)] = e;
            }
            foreach (var e in els) Take(e, 0);
            return res.Values.ToList();
        }

        /// <summary>Selected elements: parts of an Ook connection stand for their whole node; the rest is taken as it is.</summary>
        public static Source SourceOf(Document doc, IEnumerable<Element> selected, View3D boxView)
        {
            var src = new Source { BoxView = boxView };
            var els = Physical(doc, selected);
            foreach (var id in els.Select(ConnectionStore.IdOf).Where(x => x != null).Distinct().ToList())
            {
                if (src.Conns.Any(c => c.Id == id)) continue;
                var rec = ConnectionStore.Load(doc, id);
                if (rec == null || rec.Members.Any(m => doc.GetElement(m) == null)) continue; // broken connection: its parts are ordinary elements
                foreach (var c in Node(doc, rec)) if (src.Conns.All(x => x.Id != c.Id)) src.Conns.Add(c);
            }
            var own = new HashSet<ElementId>(src.Conns.SelectMany(c => c.Parts.Concat(c.Members)));
            src.Elements = els.Where(e => !own.Contains(e.Id)).ToList();
            return src;
        }

        /// <summary>The section box of the view is active: the view, else null.</summary>
        public static View3D BoxView(View v) => v is View3D a && !a.IsTemplate && a.IsSectionBoxActive ? a : null;

        static List<XYZ> BoxCorners(View3D v)
        {
            var bb = v.GetSectionBox(); var res = new List<XYZ>();
            foreach (var x in new[] { bb.Min.X, bb.Max.X }) foreach (var y in new[] { bb.Min.Y, bb.Max.Y }) foreach (var z in new[] { bb.Min.Z, bb.Max.Z }) res.Add(bb.Transform.OfPoint(new XYZ(x, y, z)));
            return res;
        }

        /// <summary>The connections of one node: the picked one and the others on the same column at the same height
        /// (a fin plate on each side of a column is two connections but one node on the drawing).</summary>
        public static List<ConnectionRecord> Node(Document doc, ConnectionRecord rec)
        {
            var z = ZRange(doc, rec);
            var res = new List<ConnectionRecord> { rec };
            foreach (var r in ConnectionStore.All(doc))
            {
                if (r.Id == rec.Id || r.Members.Count == 0 || rec.Members.Count == 0 || r.Members[0] != rec.Members[0]) continue;
                var q = ZRange(doc, r);
                if (q.lo < z.hi && q.hi > z.lo) res.Add(r);
            }
            return res;
        }

        static (double lo, double hi) ZRange(Document doc, ConnectionRecord r)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (var id in r.Parts)
            {
                var bb = doc.GetElement(id)?.get_BoundingBox(null); if (bb == null) continue;
                lo = Math.Min(lo, bb.Min.Z); hi = Math.Max(hi, bb.Max.Z);
            }
            return (lo, hi);
        }

        static double Reduce(XYZ dir)
        {
            if (dir == null || Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y) < 1e-6) return 0;
            double a = Math.Atan2(dir.Y, dir.X) * 180 / Math.PI;
            a -= 90 * Math.Round(a / 90);
            return Math.Abs(a) < 0.1 ? 0 : a;
        }

        /// <summary>Angle in plan (degrees, −45…45) from the project axes to the nearest column face; without a column, to the largest
        /// vertical face of the objects; for a round column to the first beam. With the section box: the turn of the box, if it is turned.</summary>
        public static double Angle(Document doc, Source src, bool useBox)
        {
            if (useBox && src.BoxView != null)
            {
                double a = Reduce(src.BoxView.GetSectionBox().Transform.BasisX);
                if (a != 0 || src.BoxOnly) return a;
            }
            var all = src.Conns.SelectMany(c => c.Members).Distinct().Select(doc.GetElement).Concat(src.Elements).Where(e => e != null).ToList();
            var cols = all.Where(IsColumn).ToList();
            XYZ dir = null; double best = 0;
            foreach (var e in cols.Count > 0 ? cols : all.Take(200).ToList())
                foreach (var f in GeoUtil.PlanarFaces(e))
                {
                    if (Math.Abs(f.Normal.Z) > 0.5 || f.Area <= best) continue;
                    best = f.Area; dir = f.Normal;
                }
            if (dir == null && all.FirstOrDefault(e => !IsColumn(e) && e.Location is LocationCurve) is Element b)
            { var c = ((LocationCurve)b.Location).Curve; if (c.IsBound) dir = c.GetEndPoint(1) - c.GetEndPoint(0); }
            return Reduce(dir);
        }

        /// <summary>There is a column among the objects (text of the "turn" tick).</summary>
        public static bool HasColumn(Document doc, Source src) =>
            src.Conns.SelectMany(c => c.Members).Select(doc.GetElement).Concat(src.Elements).Any(IsColumn);

        /// <summary>Box round the node in axes R (right of the Front view), N (away from its viewer) and Z.</summary>
        public class Box
        {
            public XYZ R, N, Z = XYZ.BasisZ;
            public double[] Lo = { double.MaxValue, double.MaxValue, double.MaxValue }, Hi = { double.MinValue, double.MinValue, double.MinValue };
            public Box(double angleDeg)
            {
                double a = angleDeg * Math.PI / 180;
                R = new XYZ(Math.Cos(a), Math.Sin(a), 0); N = new XYZ(-Math.Sin(a), Math.Cos(a), 0);
            }
            XYZ Axis(int i) => i == 0 ? R : i == 1 ? N : Z;
            public void Add(XYZ p, params int[] axes)
            {
                foreach (var i in axes) { double v = p.DotProduct(Axis(i)); Lo[i] = Math.Min(Lo[i], v); Hi[i] = Math.Max(Hi[i], v); }
            }
            public XYZ P(double r, double n, double z) => R * r + N * n + Z * z;
            public XYZ Center => P((Lo[0] + Hi[0]) / 2, (Lo[1] + Hi[1]) / 2, (Lo[2] + Hi[2]) / 2);
            public IEnumerable<XYZ> Corners()
            {
                foreach (var r in new[] { Lo[0], Hi[0] }) foreach (var n in new[] { Lo[1], Hi[1] }) foreach (var z in new[] { Lo[2], Hi[2] }) yield return P(r, n, z);
            }
            public Solid ToSolid(double[] lo, double[] hi)
            {
                var a = P(lo[0], lo[1], lo[2]); var b = P(hi[0], lo[1], lo[2]); var c = P(hi[0], hi[1], lo[2]); var d = P(lo[0], hi[1], lo[2]);
                var loop = CurveLoop.Create(new List<Curve> { Line.CreateBound(a, b), Line.CreateBound(b, c), Line.CreateBound(c, d), Line.CreateBound(d, a) });
                return Native.Keep(GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisZ, hi[2] - lo[2]));
            }
        }

        static IEnumerable<XYZ> Points(Solid s)
        {
            foreach (Edge e in s.Edges) foreach (var p in e.Tessellate()) yield return p;
        }

        /// <summary>Points of the element inside the box; when Revit cannot cut the solid, its own points inside the box.</summary>
        static List<XYZ> Slice(Element e, Box b, double[] lo, double[] hi)
        {
            var res = new List<XYZ>();
            if (e == null) return res;
            var cut = b.ToSolid(lo, hi);
            foreach (var s in GeoUtil.Solids(e))
            {
                try
                {
                    var x = Native.Keep(BooleanOperationsUtils.ExecuteBooleanOperation(s, cut, BooleanOperationsType.Intersect));
                    if (x != null && x.Volume > 1e-9) res.AddRange(Points(x));
                }
                catch (Autodesk.Revit.Exceptions.ApplicationException)
                {
                    res.AddRange(Points(s).Where(p =>
                    {
                        double r = p.DotProduct(b.R), n = p.DotProduct(b.N);
                        return r >= lo[0] && r <= hi[0] && n >= lo[1] && n <= hi[1] && p.Z >= lo[2] && p.Z <= hi[2];
                    }));
                }
            }
            return res;
        }

        static IEnumerable<XYZ> Points(Element e)
        {
            var pts = GeoUtil.Solids(e).SelectMany(Points).ToList();
            if (pts.Count > 0) return pts;
            var bb = e.get_BoundingBox(null); if (bb == null) return pts; // links, imports, meshes: their bounding box
            foreach (var x in new[] { bb.Min.X, bb.Max.X }) foreach (var y in new[] { bb.Min.Y, bb.Max.Y }) foreach (var z in new[] { bb.Min.Z, bb.Max.Z }) pts.Add(new XYZ(x, y, z));
            return pts;
        }

        static double Size(Element e) { var bb = e.get_BoundingBox(null); return bb == null ? 0 : U.Mm(Math.Max(bb.Max.X - bb.Min.X, Math.Max(bb.Max.Y - bb.Min.Y, bb.Max.Z - bb.Min.Z))); }

        public static Box BoxOf(Document doc, Source src, double angleDeg, bool useBox)
        {
            var b = new Box(angleDeg);
            if (useBox)
            {
                if (src.BoxView == null) throw new OokException("The open view is not a 3D view with a section box.");
                foreach (var p in BoxCorners(src.BoxView)) b.Add(p, 0, 1, 2);
                return b; // exactly what the user cropped
            }
            // node: the parts give the size, the columns and beams are only shown beside them
            var parts = src.Conns.SelectMany(r => r.Parts).Distinct().Select(doc.GetElement).Where(e => e != null).ToList();
            var members = src.Conns.SelectMany(r => r.Members).Distinct().Select(doc.GetElement).Where(e => e != null).ToList();
            var others = src.Elements.ToList();
            // a node made by hand or by another program: small parts together with long columns and beams
            var longOnes = others.Where(e => (IsColumn(e) || IsCat(e, BuiltInCategory.OST_StructuralFraming)) && Size(e) > 1500).ToList();
            var small = others.Where(e => Size(e) <= 1000).ToList();
            if (longOnes.Count > 0 && longOnes.Count + small.Count == others.Count && (small.Count > 0 || parts.Count > 0))
            {
                var t = new Box(angleDeg);
                foreach (var e in small.Concat(parts)) foreach (var p in Points(e)) t.Add(p, 0, 1, 2);
                if (Enumerable.Range(0, 3).All(i => U.Mm(t.Hi[i] - t.Lo[i]) <= 3000)) { parts.AddRange(small); members.AddRange(longOnes); others.Clear(); }
            }
            foreach (var e in parts) foreach (var p in Points(e)) b.Add(p, 0, 1, 2);
            double m = U.Ft(MarginMm), far = U.Ft(5000);
            if (parts.Count > 0)
            {
                var lo = (double[])b.Lo.Clone(); var hi = (double[])b.Hi.Clone();
                // column: its whole section at the height of the node; beams: their whole depth beside the node
                foreach (var e in members)
                    if (IsColumn(e))
                        foreach (var p in Slice(e, b, new[] { lo[0] - far, lo[1] - far, lo[2] }, new[] { hi[0] + far, hi[1] + far, hi[2] })) b.Add(p, 0, 1);
                    else
                        foreach (var p in Slice(e, b, new[] { lo[0] - m, lo[1] - m, lo[2] - far }, new[] { hi[0] + m, hi[1] + m, hi[2] + far })) b.Add(p, 2);
            }
            foreach (var e in others) foreach (var p in Points(e)) b.Add(p, 0, 1, 2);
            if (b.Lo[0] > b.Hi[0]) throw new OokException("The selected objects have no geometry to show.");
            for (int i = 0; i < 3; i++) { b.Lo[i] -= m; b.Hi[i] += m; }
            return b;
        }

        /// <summary>A scale at which the longest side of the box takes at most about 300 mm on paper (nodes stay at 1:10).</summary>
        static int ScaleFor(Box b)
        {
            double mm = Enumerable.Range(0, 3).Max(i => U.Mm(b.Hi[i] - b.Lo[i]));
            return new[] { 10, 15, 20, 25, 50, 100, 200, 500 }.FirstOrDefault(s => mm / s <= 300) is int n && n > 0 ? n : 1000;
        }

        /// <summary>Direction of sight and "up" on the screen for a side of the ViewCube.</summary>
        public static (XYZ look, XYZ up) Sight(Box b, string side)
        {
            switch (side)
            {
                case "Front": return (b.N, b.Z);
                case "Back": return (-b.N, b.Z);
                case "Right": return (-b.R, b.Z);
                case "Left": return (b.R, b.Z);
                case "Top": return (-b.Z, b.N);
                case "Bottom": return (b.Z, -b.N);
                default: throw new ArgumentException(side);
            }
        }

        // ---------- views ----------

        /// <summary>The marks of neighbouring sections would meet in the corners of the node (Pavel 2026-12-25): each ends this much short of the corner, mm on
        /// paper. Revit gives no access to the ends of a mark, but it takes them from the width with which the section is made; the crop is widened
        /// afterwards. MarksTest compares the ways.</summary>
        internal static double MarkShort = 9;
        /// <summary>0: Top is made looking down; 1: with the opposite "up" and turned round the plumb line; 2: looking up and turned over. Where its number stands.</summary>
        internal static int TopWay;

        static ViewSection NewSection(Document doc, ElementId type, Box b, string side, int scale)
        {
            var (look, up) = Sight(b, side); var v = Aimed(doc, type, b, side, look, up, MarkShort * scale);
            if (MarkShort > 0)
                try { Crop(v, b); }
                catch (Exception ex) { Log.Write("Node views: crop not widened: " + ex.Message); doc.Delete(v.Id); v = Aimed(doc, type, b, side, look, up, 0); }
            return v;
        }

        static ViewSection Aimed(Document doc, ElementId type, Box b, string side, XYZ look, XYZ up, double shorter)
        {
            if (side == "Top" && TopWay > 0)
            {
                var w = NewSection(doc, type, b, TopWay == 1 ? look : -look, TopWay == 1 ? -up : up, shorter); doc.Regenerate();
                // the mark (not the view) is the element that can be turned
                var mark = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Viewers).WhereElementIsNotElementType().FirstOrDefault(e => e.Name == w.Name);
                if (mark != null) ElementTransformUtils.RotateElement(doc, mark.Id, Line.CreateUnbound(b.Center, TopWay == 1 ? look : up), Math.PI);
                doc.Regenerate(); Log.Write($"Top, way {TopWay}: mark {(mark == null ? "not found" : "turned")}, looks {w.ViewDirection}, up {w.UpDirection}");
                return w;
            }
            var v = NewSection(doc, type, b, look, up, shorter);
            doc.Regenerate();
            // Revit 2022 turns a section that looks straight down by 180° (Self Test v89: Top came out with up = -N).
            // Ask for the opposite "up" then, so the view ends up the way the ViewCube shows it.
            if (v.UpDirection.DotProduct(up) < 0)
            {
                doc.Delete(v.Id);
                v = NewSection(doc, type, b, look, -up, shorter);
                doc.Regenerate();
                if (v.UpDirection.DotProduct(up) < 0) Log.Write($"Node view {side}: Revit keeps the view turned, up {v.UpDirection}");
            }
            return v;
        }

        static ViewSection NewSection(Document doc, ElementId type, Box b, XYZ look, XYZ up, double shorter)
        {
            // Revit: BasisZ = direction of sight, BasisY = up; the right hand of the screen is look × up
            var t = Transform.Identity; t.Origin = b.Center; t.BasisZ = look; t.BasisY = up; t.BasisX = up.CrossProduct(look);
            double[] lo = { double.MaxValue, double.MaxValue, double.MaxValue }, hi = { double.MinValue, double.MinValue, double.MinValue };
            foreach (var c in b.Corners())
            {
                var d = c - t.Origin; var v = new[] { d.DotProduct(t.BasisX), d.DotProduct(t.BasisY), d.DotProduct(t.BasisZ) };
                for (int i = 0; i < 3; i++) { lo[i] = Math.Min(lo[i], v[i]); hi[i] = Math.Max(hi[i], v[i]); }
            }
            double less = Math.Min(U.Ft(shorter), (hi[0] - lo[0]) * 0.2); lo[0] += less; hi[0] -= less;
            return ViewSection.CreateSection(doc, type, new BoundingBoxXYZ { Transform = t, Min = new XYZ(lo[0], lo[1], lo[2]), Max = new XYZ(hi[0], hi[1], hi[2]) });
        }

        /// <summary>True when the view looks from this side. View.ViewDirection points at the viewer.</summary>
        public static bool LooksFrom(View v, Box b, string side)
        {
            var (look, up) = Sight(b, side);
            return v.ViewDirection.DotProduct(-look) > 0.9999 && v.UpDirection.DotProduct(up) > 0.9999;
        }

        /// <summary>Fits an existing section to the node again. False: it looks from another direction or its cutting plane has to move
        /// (Revit cannot do that through the view), so it must be made anew.</summary>
        static bool Refit(ViewSection v, Box b, string side)
        {
            if (!LooksFrom(v, b, side)) return false;
            var look = Sight(b, side).look;
            var depth = b.Corners().Select(c => (c - v.Origin).DotProduct(look)).ToList();
            double m = U.Ft(MarginMm);
            if (depth.Min() < -m * 0.75 || depth.Min() > m) return false; // cutting plane inside the parts or far in front of them
            var far = v.get_Parameter(BuiltInParameter.VIEWER_BOUND_OFFSET_FAR);
            if (far != null && !far.IsReadOnly) far.Set(depth.Max());
            Crop(v, b);
            return true;
        }

        static void Crop(ViewSection v, Box b)
        {
            var cb = v.CropBox; var inv = cb.Transform.Inverse;
            var pts = b.Corners().Select(inv.OfPoint).ToList();
            cb.Min = new XYZ(pts.Min(p => p.X), pts.Min(p => p.Y), cb.Min.Z); cb.Max = new XYZ(pts.Max(p => p.X), pts.Max(p => p.Y), cb.Max.Z);
            v.CropBox = cb;
        }

        static void Dress(View v, int scale)
        {
            v.ViewTemplateId = ElementId.InvalidElementId; // a template of the view type would fix scale and detail level
            v.Scale = scale;
            v.DetailLevel = ViewDetailLevel.Fine;
            // the reference planes of our own parts and the levels are of no use here; the section marks stay, they get their numbers on the sheet (Pavel 2026-12-25)
            foreach (var c in new[] { BuiltInCategory.OST_CLines, BuiltInCategory.OST_Levels })
                try { var id = new ElementId(c); if (v.CanCategoryBeHidden(id) && !v.GetCategoryHidden(id)) v.SetCategoryHidden(id, true); } catch (Exception ex) { Log.Write($"Node views: {c} stays visible: {ex.Message}"); }
        }

        /// <summary>For tests: stands for the open view.</summary>
        internal static View TestFrom;

        static View3D New3D(Document doc)
        {
            // Always a new view: Revit cannot copy a 3D view with displaced elements (a friend of Pavel, 2026-12-23), and a copy also takes over
            // what the user hid or isolated there. Colours, filters and the display style come from the open 3D view.
            var type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(t => t.ViewFamily == ViewFamily.ThreeDimensional)
                ?? throw new OokException("The project has no 3D view type.");
            var v = View3D.CreateIsometric(doc, type.Id);
            v.ViewTemplateId = ElementId.InvalidElementId;
            v.DisplayStyle = DisplayStyle.ShadingWithEdges;
            if ((TestFrom ?? Views.Open(doc)) is View3D a && !a.IsTemplate && !a.IsPerspective) Graphics(doc, a, v);
            return v;
        }

        /// <summary>Gives a view the graphics of another one, through a view template that is deleted again. A failure is only logged.</summary>
        static void Graphics(Document doc, View from, View to)
        {
            using (var st = new SubTransaction(doc))
                try
                {
                    st.Start();
                    var tpl = from.CreateViewTemplate();
                    to.ApplyViewTemplateParameters(tpl); doc.Delete(tpl.Id);
                    to.ViewTemplateId = ElementId.InvalidElementId;
                    st.Commit();
                }
                catch (Exception ex) { Log.Write("Node views: graphics of the open view not taken: " + ex.Message); if (st.HasStarted() && !st.HasEnded()) st.RollBack(); }
        }

        static bool ShowsHidden(View v) { try { using (var m = v.GetViewDisplayModel()) return m.ShowHiddenLines == ShowHiddenLinesValues.All; } catch { return false; } }

        /// <summary>Edges behind other parts as dashed lines (Pavel 2026-12-23), by the tick in the window; off by default: they make many nodes hard to read
        /// (Pavel 2026-12-24).</summary>
        static void HiddenLines(View v, bool on)
        {
            try { using (var m = v.GetViewDisplayModel()) { m.ShowHiddenLines = on ? ShowHiddenLinesValues.All : ShowHiddenLinesValues.None; v.SetViewDisplayModel(m); } }
            catch (Exception ex) { Log.Write("Node views: hidden lines: " + ex.Message); }
            if (!on) return;
            // a project where hidden lines are solid in Object Styles: in this view they are dashed, or nobody can tell them from the visible edges
            var doc = v.Document; ElementId dash = null;
            foreach (var bic in new[] { BuiltInCategory.OST_HiddenStructuralFramingLines, BuiltInCategory.OST_HiddenStructuralColumnLines, BuiltInCategory.OST_ColumnsHiddenLines, BuiltInCategory.OST_StructConnectionHiddenLines, BuiltInCategory.OST_GenericModelHiddenLines })
                try
                {
                    var cat = Category.GetCategory(doc, bic); if (cat == null) continue;
                    var set = cat.GetLinePatternId(GraphicsStyleType.Projection);
                    if (set != null && doc.GetElement(set) is LinePatternElement) continue;
                    if (dash == null) dash = Dashed(doc);
                    var o = v.GetCategoryOverrides(cat.Id); o.SetProjectionLinePatternId(dash); v.SetCategoryOverrides(cat.Id, o);
                    Log.Write($"Node views: {cat.Name} ({bic}) is solid in the project, dashed in '{v.Name}'");
                }
                catch (Exception ex) { Log.Write($"Node views: dashed lines, {bic}: {ex.Message}"); }
        }

        /// <summary>Dash 3 mm, gap 1.5 mm on paper.</summary>
        static ElementId Dashed(Document doc)
        {
            const string name = "Ook Hidden";
            var e = LinePatternElement.GetLinePatternElementByName(doc, name); if (e != null) return e.Id;
            var p = new LinePattern(name); p.SetSegments(new List<LinePatternSegment> { new LinePatternSegment(LinePatternSegmentType.Dash, U.Ft(3)), new LinePatternSegment(LinePatternSegmentType.Space, U.Ft(1.5)) });
            return LinePatternElement.Create(doc, p).Id;
        }

        static void Fit3D(View3D v, Box b, bool isNew)
        {
            var t = Transform.Identity; t.BasisX = b.R; t.BasisY = b.N; t.BasisZ = b.Z;
            v.IsSectionBoxActive = true;
            v.SetSectionBox(new BoundingBoxXYZ { Transform = t, Min = new XYZ(b.Lo[0], b.Lo[1], b.Lo[2]), Max = new XYZ(b.Hi[0], b.Hi[1], b.Hi[2]) });
            try { v.SetCategoryHidden(new ElementId(BuiltInCategory.OST_SectionBox), true); } catch (Exception ex) { Log.Write("Node views: section box stays visible: " + ex.Message); }
            if (!isNew) return; // the user may have turned it
            try
            {
                if (v.IsLocked) v.Unlock();
                v.CropBoxActive = false; v.CropBoxVisible = false;
                // from the corner Front–Right–Top of the cube
                var f = (b.N - b.R - b.Z).Normalize(); var up = (b.Z - f * b.Z.DotProduct(f)).Normalize();
                v.SetOrientation(new ViewOrientation3D(b.Center - f * U.Ft(5000), up, f));
                v.SaveOrientation();
            }
            catch (Exception ex) { Log.Write("Node views: 3D orientation: " + ex.Message); }
        }

        // ---------- remembered views ----------

        static readonly Guid SchemaGuid = new Guid("2c7a5d14-8e3b-4f60-a1d9-5b0c7e2f9a63");
        const string FData = "Data";

        static Schema GetSchema()
        {
            var s = Schema.Lookup(SchemaGuid); if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("OokSteelNodeView");
            b.SetReadAccessLevel(AccessLevel.Public); b.SetWriteAccessLevel(AccessLevel.Public);
            b.SetDocumentation("View made by Ook Node Views: name, side and the objects it shows");
            b.AddSimpleField(FData, typeof(string));
            return b.Finish();
        }

        /// <summary>One view made by the tool, with what it was made for.</summary>
        class Made
        {
            public View View; public string Name, Side, Letter; public int Scale; public bool Rotate, UseBox, Dims; public string DimType = "";
            public HashSet<string> Conns = new HashSet<string>(), Els = new HashSet<string>(), Auto = new HashSet<string>();   // Auto: break lines and dimensions of the tool

            public void Save()
            {
                var p = new ParamSet { ["name"] = Name, ["side"] = Side, ["letter"] = Letter, ["conns"] = string.Join(";", Conns), ["els"] = string.Join(";", Els), ["auto"] = string.Join(";", Auto), ["dimtype"] = DimType };
                p.Set("scale", Scale); p.Set("rot", Rotate); p.Set("box", UseBox); p.Set("dims", Dims);
                var ent = new Entity(GetSchema()); ent.Set(FData, p.Serialize()); View.SetEntity(ent);
            }
        }

        /// <summary>Views made by the tool. A view the user renamed or copied is theirs: it no longer has the name it was given.</summary>
        static List<Made> AllMade(Document doc)
        {
            var res = new List<Made>();
            var sc = Schema.Lookup(SchemaGuid); if (sc == null) return res;
            foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(View)).WherePasses(new ExtensibleStorageFilter(SchemaGuid)).Cast<View>())
                if (Read(v, sc) is Made m && string.Equals(v.Name, m.Name + " " + m.Letter, StringComparison.CurrentCultureIgnoreCase)) res.Add(m);
            return res;
        }

        static Made Read(View v, Schema sc)
        {
            HashSet<string> Set(string x) => new HashSet<string>(x.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            var ent = v.GetEntity(sc); if (!ent.IsValid()) return null;
            var p = ParamSet.Parse(ent.Get<string>(FData));
            return new Made { View = v, Name = p.S("name"), Side = p.S("side"), Letter = p.S("letter"), Scale = p.I("scale", 10), Rotate = p.B("rot"), UseBox = p.B("box"), Conns = Set(p.S("conns")), Els = Set(p.S("els")), Auto = Set(p.S("auto")), Dims = p.B("dims"), DimType = p.S("dimtype") };
        }

        /// <summary>The views made earlier for the same thing: a common connection; without connections the same elements;
        /// for a bare section box any set made from a box (the name tells which).</summary>
        static List<Made> MadeFor(Document doc, Source src)
        {
            var conns = new HashSet<string>(src.Conns.Select(c => c.Id)); var els = new HashSet<string>(src.Elements.Select(e => e.UniqueId));
            return AllMade(doc).Where(m => conns.Count > 0 ? m.Conns.Overlaps(conns) : m.Conns.Count == 0 && m.Els.SetEquals(els)).ToList();
        }

        /// <summary>A connection was replaced by another one: its views now belong to the new one (inside a transaction).</summary>
        public static void Handover(Document doc, string oldId, string newId)
        {
            foreach (var m in AllMade(doc).Where(m => m.Conns.Remove(oldId))) { m.Conns.Add(newId); m.Save(); }
        }
        public static bool HasViews(Document doc, string connId) => AllMade(doc).Any(m => m.Conns.Contains(connId));

        /// <summary>After a rebuild: weld symbols in the views of the node (own transaction).</summary>
        public static void RefreshWelds(Document doc, string connId)
        {
            var views = AllMade(doc).Where(m => m.Conns.Contains(connId)).Select(m => m.View).OfType<ViewSection>().ToList();
            if (views.Count == 0) return;
            foreach (var v in views) WeldSymbols.Refresh(doc, v);
            foreach (var set in AllMade(doc).Where(m => m.Conns.Contains(connId)).GroupBy(m => m.Name).ToList())
                using (var t = new Transaction(doc, "Ook: node views")) { SelfTest.Quiet(t); t.Start(); Annotate(doc, set.ToList(), null); t.Commit(); }
        }

        /// <summary>Break lines and dimensions of one set of views. Inside a transaction.</summary>
        static bool Annotate(Document doc, List<Made> set, Source src)
        {
            var secs = set.Where(m => m.View is ViewSection).ToList(); bool noAxes = false;
            foreach (var m in secs)
            {
                var recs = m.Conns.Select(id => ConnectionStore.Load(doc, id)).Where(r => r != null).ToList();
                var els = src?.Elements ?? m.Els.Select(doc.GetElement).Where(e => e != null).ToList();
                bool Long(Element e) => IsColumn(e) || IsCat(e, BuiltInCategory.OST_StructuralFraming) && !Probe.IsPlate(e);
                var parts = recs.SelectMany(r => r.Parts).Distinct().Select(doc.GetElement).Where(e => e != null).Concat(els.Where(e => !Long(e))).ToList();
                var own = new HashSet<ElementId>(recs.SelectMany(r => r.Members).Concat(els.Where(Long).Select(e => e.Id)));
                // members that belong to no connection of the node but cross the view are cut off too; plates and angles of connections are not
                var members = new FilteredElementCollector(doc, m.View.Id).WhereElementIsNotElementType()
                    .WherePasses(new ElementMulticategoryFilter(new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_Columns }))
                    .Where(e => own.Contains(e.Id) || Long(e) && ConnectionStore.IdOf(e) == null && Size(e) > 500).ToList();
                var type = doc.GetElement(m.DimType) is DimensionType dt ? dt.Id : ElementId.InvalidElementId;
                m.Auto = new HashSet<string>(NodeAnnotations.Update(doc, m.View, members, parts, m.Auto, m.Dims, type));
                m.Save(); noAxes |= m.Dims && NodeAnnotations.NoBoltAxes;
            }
            return noAxes;
        }

        const string OldBolts = "The bolts of this node were made by an older version and cannot be dimensioned. Open the node with Edit Connection, press Rebuild, then add the dimensions again.";

        /// <summary>The open view, when it is a section made by the tool (also one that the user renamed).</summary>
        static Made Opened(Document doc)
        {
            var sc = Schema.Lookup(SchemaGuid); return Views.Open(doc) is ViewSection v && sc != null ? Read(v, sc) : null;
        }
        static Made Open(Document doc)
        {
            if (Opened(doc) is Made m) return m;
            var v = Views.Open(doc); Log.Write($"Dimensions refused: open view '{v?.Name}' {v?.ViewType}, Document.ActiveView '{doc.ActiveView?.Name}' {doc.ActiveView?.ViewType}");
            throw new OokException(Lang.T("The open view is") + " \"" + v?.Name + "\". " + Lang.T(v is View3D ? "Dimensions are not added to 3D views." : "It was not made with Node Views, so the plugin cannot dimension it.") + "\n\n"
                + Lang.T("Select a part of the node and press Node Views: open one of the views it makes (a section, not the 3D one) and press Dimensions again."));
        }

        /// <summary>Menu "Add dimensions" in Connection Templates (Pavel 2026-12-23): the dimension types of the project, the present one first.</summary>
        public static List<ScheduleOffer> DimensionOffers(Document doc)
        {
            var m = Open(doc); var types = NodeAnnotations.Types(doc); if (types.Count == 0) throw new OokException("The project has no linear dimension type.");
            var first = (m.Dims ? doc.GetElement(m.DimType) as DimensionType : null)?.Id ?? LastDimType.Of(types)?.Id ?? NodeAnnotations.DefaultType(doc);
            return types.OrderBy(t => t.Id == first ? 0 : 1).Select(t => new ScheduleOffer { Key = t.UniqueId, Label = (m.Dims && t.Id == first ? "✓ " : "") + t.Name, Enabled = true })
                .Concat(new[] { new ScheduleOffer { Key = "", Label = Lang.T("Remove the dimensions of the plugin"), Enabled = m.Dims } }).ToList();
        }

        /// <summary>Dimensions of the open view: made, made anew with another type, or removed (key ""). The user's own dimensions stay.</summary>
        public static void SetDimensions(Document doc, string typeKey, System.Windows.Window owner)
        {
            var m = Open(doc); NodeAnnotations.Ensure(doc); bool old;
            using (var t = new Transaction(doc, "Ook: dimensions"))
            {
                t.Start(); m.Dims = typeKey != ""; if (m.Dims) m.DimType = typeKey;
                old = Annotate(doc, new List<Made> { m }, null);
                if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit did not accept the dimensions.");
            }
            if (m.Dims) { LastDimType.Set(((DimensionType)doc.GetElement(typeKey)).Name); _asked.Add(Key(doc)); }
            if (old) Msg.Info(Lang.T(OldBolts), null, owner);
            else if (m.Dims && NodeAnnotations.Made == 0) Msg.Info(Lang.T("There is nothing to dimension in this view: no bolted plates or angles are seen square to it."), null, owner);
            else if (!Flow.Quiet) Msg.Toast(m.Dims ? Lang.T("Dimensions") + ": " + NodeAnnotations.Made + ", " + ((DimensionType)doc.GetElement(typeKey)).Name : Lang.T("The dimensions are removed"));
        }

        /// <summary>Files in which the type was chosen since they were opened.</summary>
        static readonly HashSet<string> _asked = new HashSet<string>();
        static string Key(Document doc) => doc.PathName + "|" + doc.Title;
        /// <summary>The file is being closed: the next time the type is asked again.</summary>
        internal static void Closed(Document doc) => _asked.Remove(Key(doc));

        /// <summary>Ribbon button "Dimensions" (Pavel 2026-12-23): the type is asked at the first use after every opening of a file (2026-12-25), the last
        /// one is marked; afterwards the open view is dimensioned at once with the last one.</summary>
        public static Result DimensionsCommand(UIApplication uiapp)
        {
            var doc = uiapp.ActiveUIDocument.Document;
            try
            {
                Open(doc); var types = NodeAnnotations.Types(doc); if (types.Count == 0) throw new OokException("The project has no linear dimension type.");
                var key = _asked.Contains(Key(doc)) ? LastDimType.Of(types)?.UniqueId : null;
                if (key == null)
                {
                    key = AskType(doc, types); if (key == null) return Result.Cancelled;
                }
                SetDimensions(doc, key, null); Redraw(uiapp);
                return Result.Succeeded;
            }
            catch (OokException ex) { Msg.Info(Lang.T(ex.Message)); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); Msg.Error(Lang.T("Error") + ": " + Lang.T(ex.Message)); return Result.Failed; }
        }

        /// <summary>A view that is worked in on a sheet is not always drawn again by itself.</summary>
        static void Redraw(UIApplication ui) { try { ui.ActiveUIDocument.RefreshActiveView(); } catch (Exception ex) { Log.Write("Redraw: " + ex.Message); } }

        static string AskType(Document doc, List<DimensionType> types)
        {
            var w = new DimensionTypeWindow(types.Select(t => new ScheduleOffer { Key = t.UniqueId, Label = t.Name, Enabled = true }).ToList(), LastDimType.Of(types)?.UniqueId ?? doc.GetElement(NodeAnnotations.DefaultType(doc))?.UniqueId);
            return w.ShowDialog() == true ? w.Key : null;
        }

        /// <summary>Arrow under "Dimensions", line "Dimension Type" (Pavel 2026-12-23): another type for the button; the open view gets it at once when
        /// it is a section made by the tool.</summary>
        public static Result DimensionTypeCommand(UIApplication uiapp)
        {
            var doc = uiapp.ActiveUIDocument.Document;
            try
            {
                var types = NodeAnnotations.Types(doc); if (types.Count == 0) throw new OokException("The project has no linear dimension type.");
                var key = AskType(doc, types); if (key == null) return Result.Cancelled;
                LastDimType.Set(doc.GetElement(key).Name); _asked.Add(Key(doc));
                if (Opened(doc) != null) { SetDimensions(doc, key, null); Redraw(uiapp); }
                return Result.Succeeded;
            }
            catch (OokException ex) { Msg.Info(Lang.T(ex.Message)); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); Msg.Error(Lang.T("Error") + ": " + Lang.T(ex.Message)); return Result.Failed; }
        }

        /// <summary>Names of all views of the model, with the views that have each.</summary>
        static ILookup<string, ElementId> ViewNames(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate).ToLookup(v => v.Name, v => v.Id, StringComparer.CurrentCultureIgnoreCase);

        /// <summary>The options used before for these objects, or the defaults with the next free name ("Node 1", "Node 2"…).</summary>
        public static NodeViewOptions Initial(Document doc, Source src)
        {
            var o = new NodeViewOptions { Sides = new List<string> { "Front", "Right", "Top" }, Rotate = true, UseBox = src.FromBox || src.BoxOnly && src.BoxView != null };
            var made = src.BoxOnly || src.FromBox ? new List<Made>() : MadeFor(doc, src);
            if (made.Count > 0)
            {
                var set = made.GroupBy(m => m.Name).OrderByDescending(g => g.Max(m => Ids.Value(m.View.Id))).First().ToList(); // the latest set
                o.Name = set[0].Name; o.Scale = set[0].Scale; o.Rotate = set[0].Rotate;
                if (src.BoxView != null) o.UseBox = set[0].UseBox || o.UseBox;
                o.Sides = AllSides.Where(s => set.Any(a => a.Side == s)).ToList(); o.View3D = set.Any(a => a.Side == Id3D);
                o.Hidden = set.Any(a => a.Side != Id3D && ShowsHidden(a.View));
                return o;
            }
            LastNodeViews.Into(o);
            var names = ViewNames(doc).Select(g => g.Key).ToList(); int n = 1; string stem = Lang.T("Node");
            while (names.Any(x => x.StartsWith(stem + " " + n + " ", StringComparison.CurrentCultureIgnoreCase))) n++;
            o.Name = stem + " " + n;
            try { o.Scale = ScaleFor(BoxOf(doc, src, Angle(doc, src, o.UseBox), o.UseBox)); } catch (OokException) { }
            return o;
        }

        /// <summary>The user cropped the 3D view to about one node (every side up to 5 m): the box is offered as the limits.
        /// A box round half of the building is not.</summary>
        static bool BoxIsClose(Source src)
        {
            if (src.BoxView == null) return false;
            var bb = src.BoxView.GetSectionBox(); var d = bb.Max - bb.Min;
            return U.Mm(Math.Max(d.X, Math.Max(d.Y, d.Z))) <= 5000;
        }

        /// <summary>null when the name can be used, else the reason.</summary>
        public static Func<string, string> NameCheck(Document doc, Source src)
        {
            var own = new HashSet<ElementId>(MadeFor(doc, src).Select(m => m.View.Id)); var names = ViewNames(doc);
            var suffixes = Enumerable.Range(0, 26).Select(i => ((char)('A' + i)).ToString()).Concat(new[] { Id3D }).ToList();
            return name =>
            {
                if (string.IsNullOrWhiteSpace(name)) return "Type the name of the node.";
                if (!NamingUtils.IsValidName(name)) return "These characters are not allowed in view names: \\ : { } [ ] | ; < > ? ` ~";
                return suffixes.Any(s => names[name.Trim() + " " + s].Any(id => !own.Contains(id))) ? "Views with this name already exist and belong to something else. Choose another name." : null;
            };
        }

        public class Outcome { public bool NoBoltAxes; public List<ElementId> Created = new List<ElementId>(), Updated = new List<ElementId>(); public List<string> Remade = new List<string>(); public Dictionary<string, ElementId> BySide = new Dictionary<string, ElementId>(); }

        /// <summary>Creates or updates the views inside an open transaction.</summary>
        public static Outcome Build(Document doc, Source src, NodeViewOptions o)
        {
            var res = new Outcome();
            string name = o.Name.Trim();
            var problem = NameCheck(doc, src)(name); if (problem != null) throw new OokException(problem);
            var box = BoxOf(doc, src, o.Rotate ? Angle(doc, src, o.UseBox) : 0, o.UseBox);
            // views made under another name stay as they are; this name gets its own set
            var stored = MadeFor(doc, src).Where(m => string.Equals(m.Name, name, StringComparison.CurrentCultureIgnoreCase)).ToList();
            var letters = new HashSet<string>(stored.Select(m => m.Letter)); // a letter once given never moves to another side
            string Free() { var l = Enumerable.Range(0, 26).Select(i => ((char)('A' + i)).ToString()).First(x => !letters.Contains(x)); letters.Add(l); return l; }
            var now = new List<Made>();
            void Remember(View v, string side, string letter)
            {
                var was = stored.FirstOrDefault(m => m.Side == side);
                now.Add(new Made { View = v, Name = name, Side = side, Letter = letter, Scale = o.Scale, Rotate = o.Rotate, UseBox = o.UseBox, Dims = o.Dims || was?.Dims == true,
                    DimType = o.DimType == null ? was?.DimType ?? "" : doc.GetElement(o.DimType)?.UniqueId ?? "", Auto = was?.Auto ?? new HashSet<string>(),
                    Conns = new HashSet<string>(src.Conns.Select(c => c.Id)), Els = new HashSet<string>(src.Elements.Select(e => e.UniqueId)) });
                now[now.Count - 1].Save();
                res.BySide[side] = v.Id;
            }
            var type = doc.GetDefaultElementTypeId(ElementTypeGroup.ViewTypeSection);
            if (!(doc.GetElement(type) is ViewFamilyType vt) || vt.ViewFamily != ViewFamily.Section)
                type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(t => t.ViewFamily == ViewFamily.Section)?.Id
                    ?? throw new OokException("The project has no section view type.");

            foreach (var side in AllSides.Where(o.Sides.Contains))
            {
                var old = stored.FirstOrDefault(s => s.Side == side);
                var v = old?.View as ViewSection;
                string letter = old?.Letter ?? Free();
                if (v != null && Refit(v, box, side)) res.Updated.Add(v.Id);
                else
                {
                    if (v != null) { doc.Delete(v.Id); res.Remade.Add(name + " " + letter); }
                    v = NewSection(doc, type, box, side, o.Scale);
                    v.ViewTemplateId = ElementId.InvalidElementId; // before the display style: a template would lock it
                    v.Name = name + " " + letter;
                    v.DisplayStyle = DisplayStyle.HLR;
                    res.Created.Add(v.Id);
                }
                if (res.Created.Contains(v.Id) || ShowsHidden(v) != o.Hidden) HiddenLines(v, o.Hidden);
                Dress(v, o.Scale);
                v.CropBoxActive = true; v.CropBoxVisible = false;
                Remember(v, side, letter);
            }
            if (o.View3D)
            {
                var v = stored.FirstOrDefault(s => s.Side == Id3D)?.View as View3D;
                bool isNew = v == null;
                if (isNew) { v = New3D(doc); v.ViewTemplateId = ElementId.InvalidElementId; v.Name = name + " " + Id3D; res.Created.Add(v.Id); } else res.Updated.Add(v.Id);
                Dress(v, o.Scale);
                Fit3D(v, box, isNew);
                Remember(v, Id3D, Id3D);
            }
            doc.Regenerate();
            foreach (var side in AllSides)
                if (res.BySide.TryGetValue(side, out var id)) WeldSymbols.Update(doc, (View)doc.GetElement(id));
            // sides made earlier under this name and not ticked now stay in the project as they are
            res.NoBoltAxes = Annotate(doc, now, src);
            return res;
        }

        /// <summary>What to show: the selection; with nothing selected the section box of the open 3D view; else the user picks an object
        /// (a part of an Ook connection stands for its node, a member with one connection too).</summary>
        static Source Pick(UIDocument uidoc)
        {
            var doc = uidoc.Document; var bv = BoxView(Views.Open(doc));
            var sel = Physical(doc, uidoc.Selection.GetElementIds().Select(doc.GetElement));
            if (sel.Count == 0 && bv != null && BoxIsClose(new Source { BoxView = bv }))
            {
                // nothing selected in a cropped 3D view: the box itself, with the Ook connections in it (for weld symbols and updates)
                var ids = new FilteredElementCollector(doc, bv.Id).WhereElementIsNotElementType().Select(ConnectionStore.IdOf).Where(x => x != null).Distinct().ToList();
                return new Source { BoxView = bv, FromBox = true, Conns = ids.Select(i => ConnectionStore.Load(doc, i)).Where(r => r != null && r.Members.All(m => doc.GetElement(m) != null)).ToList() };
            }
            if (sel.Count == 0)
            {
                var e = doc.GetElement(uidoc.Selection.PickObject(ObjectType.Element, Lang.T("Click a part of the node or any object. To take several objects, select them before pressing the button.")));
                var conns = ConnectionStore.IdOf(e) == null ? ConnectionStore.ConnectionsOfMember(doc, e.Id) : new List<string>();
                sel = conns.Count == 1 ? ConnectionStore.Load(doc, conns[0]).Parts.Select(doc.GetElement).Where(x => x != null).ToList() : Physical(doc, new[] { e });
                if (sel.Count == 0) throw new OokException("The selected objects have no geometry to show.");
            }
            return SourceOf(doc, sel, bv);
        }

        public static Result Command(UIApplication uiapp)
        {
            var uidoc = uiapp.ActiveUIDocument; var doc = uidoc.Document;
            try
            {
                using (var mark = new Highlight(uidoc))
                {
                    if (doc.IsFamilyDocument) throw new OokException("Open a project: this tool does not work in the family editor.");
                    var src = Pick(uidoc);
                    mark.Show(src.Conns.SelectMany(r => r.Members.Concat(r.Parts)).Select(doc.GetElement).Concat(src.Elements));
                    var before = MadeFor(doc, src).Select(m => m.Name).Distinct().ToList();
                    var w = new NodeViewsWindow(Initial(doc, src), b => Angle(doc, src, b), HasColumn(doc, src), NameCheck(doc, src),
                        n => before.Contains(n, StringComparer.CurrentCultureIgnoreCase), src.BoxView != null, src.FromBox);
                    if (w.ShowDialog() != true) return Result.Cancelled;
                    LastNodeViews.Set(w.Options);
                    Outcome res;
                    Families.WeldLineFamily.Ensure(doc, w.Options.Scale); NodeAnnotations.Ensure(doc);
                    using (var t = new Transaction(doc, "Ook: node views " + w.Options.Name))
                    {
                        t.Start(); res = Build(doc, src, w.Options);
                        if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit did not accept the views.");
                    }
                    string List(IEnumerable<ElementId> ids) => string.Join("\n", ids.Select(i => "• " + doc.GetElement(i).Name));
                    var msg = "";
                    if (res.Created.Count > 0) msg += Lang.T("Views created") + ":\n" + List(res.Created);
                    if (res.Updated.Count > 0) msg += (msg == "" ? "" : "\n\n") + Lang.T("Views updated") + ":\n" + List(res.Updated);
                    if (res.Remade.Count > 0) msg += "\n\n" + Lang.T("Made anew because the node or its direction changed (dimensions in them are lost)") + ": " + string.Join(", ", res.Remade);
                    if (res.NoBoltAxes) msg += "\n\n" + Lang.T(OldBolts);
                    else if (res.Created.Any(i => doc.GetElement(i) is ViewSection)) msg += "\n\n" + Lang.T("Dimensions: open a view, then press Dimensions on the ribbon.");
                    Log.Write("Node views 1:" + w.Options.Scale + ": " + msg.Replace("\n", " "));
                    Msg.Info(msg);
                    return Result.Succeeded;
                }
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (OokException ex) { Msg.Info(Lang.T(ex.Message)); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); Msg.Error(Lang.T("Error") + ": " + Lang.T(ex.Message) + "\n\n" + Lang.T("Details are in") + " " + Log.PathName); return Result.Failed; }
        }
    }
}
