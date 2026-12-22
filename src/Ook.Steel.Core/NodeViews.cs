using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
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
        public bool Rotate;                               // sides turned to the nearest column face
    }

    /// <summary>
    /// "Node Views": sections of one node from the sides of Revit's ViewCube (Pavel 2026-12-22: by the cube, not by the beam, because a
    /// node can have 2–4 beams) and a separate 3D view cropped to it. Views are named "&lt;node name&gt; A, B, C…" and "&lt;node name&gt; 3D".
    /// The views are remembered in the connection record, so running the tool again updates them (dimensions and sheets are kept).
    /// </summary>
    public static class NodeViews
    {
        public static readonly string[] AllSides = { "Front", "Right", "Back", "Left", "Top", "Bottom" };
        const string KName = "views.name", KScale = "views.scale", KRot = "views.rot", KIds = "views.ids";
        const string Id3D = "3D";
        /// <summary>Beam and column shown beyond the parts of the node on every side, mm.</summary>
        const double MarginMm = 200;

        // ---------- node ----------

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

        /// <summary>Angle in plan (degrees, −45…45) from the project axes to the nearest column face; for a round column to the first beam.</summary>
        public static double ColumnAngle(Document doc, ConnectionRecord rec)
        {
            XYZ dir = null; double best = 0;
            foreach (var f in GeoUtil.PlanarFaces(doc.GetElement(rec.Members[0])))
            {
                if (Math.Abs(f.Normal.Z) > 0.5 || f.Area <= best) continue;
                best = f.Area; dir = f.Normal;
            }
            if (dir == null && rec.Members.Count > 1 && doc.GetElement(rec.Members[1])?.Location is LocationCurve lc)
                dir = lc.Curve.GetEndPoint(1) - lc.Curve.GetEndPoint(0);
            if (dir == null || Math.Sqrt(dir.X * dir.X + dir.Y * dir.Y) < 1e-6) return 0;
            double a = Math.Atan2(dir.Y, dir.X) * 180 / Math.PI;
            a -= 90 * Math.Round(a / 90);
            return Math.Abs(a) < 0.1 ? 0 : a;
        }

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
                return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisZ, hi[2] - lo[2]);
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
                    var x = BooleanOperationsUtils.ExecuteBooleanOperation(s, cut, BooleanOperationsType.Intersect);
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

        public static Box BoxOf(Document doc, List<ConnectionRecord> node, double angleDeg)
        {
            var b = new Box(angleDeg);
            foreach (var id in node.SelectMany(r => r.Parts).Distinct())
            {
                var e = doc.GetElement(id); if (e == null) continue;
                foreach (var s in GeoUtil.Solids(e)) foreach (var p in Points(s)) b.Add(p, 0, 1, 2);
            }
            if (b.Lo[0] > b.Hi[0]) throw new OokException("The parts of this connection were deleted.");
            double m = U.Ft(MarginMm), far = U.Ft(5000);
            var lo = (double[])b.Lo.Clone(); var hi = (double[])b.Hi.Clone();
            // column: its whole section at the height of the node
            foreach (var c in node.Select(r => r.Members[0]).Distinct())
                foreach (var p in Slice(doc.GetElement(c), b, new[] { lo[0] - far, lo[1] - far, lo[2] }, new[] { hi[0] + far, hi[1] + far, hi[2] })) b.Add(p, 0, 1);
            // beams: their whole depth beside the node
            foreach (var id in node.SelectMany(r => r.Members.Skip(1)).Distinct())
                foreach (var p in Slice(doc.GetElement(id), b, new[] { lo[0] - m, lo[1] - m, lo[2] - far }, new[] { hi[0] + m, hi[1] + m, hi[2] + far })) b.Add(p, 2);
            for (int i = 0; i < 3; i++) { b.Lo[i] -= m; b.Hi[i] += m; }
            return b;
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

        static ViewSection NewSection(Document doc, ElementId type, Box b, string side)
        {
            var (look, up) = Sight(b, side);
            // Revit: BasisZ = direction of sight, BasisY = up; the right hand of the screen is look × up
            var t = Transform.Identity; t.Origin = b.Center; t.BasisZ = look; t.BasisY = up; t.BasisX = up.CrossProduct(look);
            double[] lo = { double.MaxValue, double.MaxValue, double.MaxValue }, hi = { double.MinValue, double.MinValue, double.MinValue };
            foreach (var c in b.Corners())
            {
                var d = c - t.Origin; var v = new[] { d.DotProduct(t.BasisX), d.DotProduct(t.BasisY), d.DotProduct(t.BasisZ) };
                for (int i = 0; i < 3; i++) { lo[i] = Math.Min(lo[i], v[i]); hi[i] = Math.Max(hi[i], v[i]); }
            }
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
            var cb = v.CropBox; var inv = cb.Transform.Inverse;
            var pts = b.Corners().Select(inv.OfPoint).ToList();
            cb.Min = new XYZ(pts.Min(p => p.X), pts.Min(p => p.Y), cb.Min.Z); cb.Max = new XYZ(pts.Max(p => p.X), pts.Max(p => p.Y), cb.Max.Z);
            v.CropBox = cb;
            return true;
        }

        static void Dress(View v, int scale)
        {
            v.ViewTemplateId = ElementId.InvalidElementId; // a template of the view type would fix scale and detail level
            v.Scale = scale;
            v.DetailLevel = ViewDetailLevel.Fine;
        }

        static View3D New3D(Document doc)
        {
            // a copy of the open 3D view keeps the user's colours and filters; without one, a new isometric view
            if (doc.ActiveView is View3D a && !a.IsTemplate && !a.IsPerspective && a.CanViewBeDuplicated(ViewDuplicateOption.Duplicate))
                return (View3D)doc.GetElement(a.Duplicate(ViewDuplicateOption.Duplicate));
            var type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(t => t.ViewFamily == ViewFamily.ThreeDimensional)
                ?? throw new OokException("The project has no 3D view type.");
            var v = View3D.CreateIsometric(doc, type.Id);
            v.ViewTemplateId = ElementId.InvalidElementId;
            v.DisplayStyle = DisplayStyle.ShadingWithEdges;
            return v;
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

        // ---------- stored views ----------

        class Stored { public string Side, Letter; public ElementId Id; }

        static List<Stored> Views(ConnectionRecord r)
        {
            var res = new List<Stored>();
            foreach (var s in r.State.S(KIds).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var p = s.Split(':');
                if (p.Length == 3 && long.TryParse(p[1], out var n)) res.Add(new Stored { Side = p[0], Id = Ids.Make(n), Letter = p[2] });
            }
            return res;
        }

        static List<Stored> Alive(Document doc, IEnumerable<ConnectionRecord> node) =>
            node.SelectMany(Views).GroupBy(s => Ids.Value(s.Id)).Select(g => g.First()).Where(s => doc.GetElement(s.Id) is View).ToList();

        /// <summary>Moves the remembered views to a connection that replaces the old one.</summary>
        public static void CopyState(ConnectionRecord from, ConnectionRecord to)
        {
            foreach (var k in new[] { KName, KScale, KRot, KIds }) if (from.State.ContainsKey(k)) to.State[k] = from.State[k];
        }
        public static bool HasViews(ConnectionRecord r) => r.State.S(KIds) != "";

        /// <summary>After a rebuild: weld symbols in the views of the node (own transaction).</summary>
        public static void RefreshWelds(Document doc, ConnectionRecord r)
        {
            var views = Alive(doc, new[] { r }).Select(s => doc.GetElement(s.Id)).OfType<ViewSection>().ToList();
            if (views.Count == 0) return;
            using (var t = new Transaction(doc, "Ook: weld symbols")) { t.Start(); foreach (var v in views) WeldSymbols.Update(doc, v); t.Commit(); }
        }

        /// <summary>Names of all views of the model, with the view that has each.</summary>
        static ILookup<string, ElementId> ViewNames(Document doc) =>
            new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate).ToLookup(v => v.Name, v => v.Id, StringComparer.CurrentCultureIgnoreCase);

        /// <summary>The stored options of the node, or the defaults with the next free name ("Node 1", "Node 2"…).</summary>
        public static NodeViewOptions Initial(Document doc, List<ConnectionRecord> node)
        {
            var o = new NodeViewOptions { Sides = new List<string> { "Front", "Right", "Top" }, Rotate = true };
            var alive = Alive(doc, node);
            var rec = node.FirstOrDefault(r => Views(r).Any(s => alive.Any(a => a.Id == s.Id)));
            if (rec != null)
            {
                o.Name = rec.State.S(KName); o.Scale = rec.State.I(KScale, 10); o.Rotate = rec.State.B(KRot);
                o.Sides = AllSides.Where(s => alive.Any(a => a.Side == s)).ToList(); o.View3D = alive.Any(a => a.Side == Id3D);
                return o;
            }
            var names = ViewNames(doc).Select(g => g.Key).ToList(); int n = 1; string stem = Lang.T("Node");
            while (names.Any(x => x.StartsWith(stem + " " + n + " ", StringComparison.CurrentCultureIgnoreCase))) n++;
            o.Name = stem + " " + n;
            return o;
        }

        /// <summary>null when the name can be used, else the reason.</summary>
        public static string NameProblem(Document doc, List<ConnectionRecord> node, string name, ILookup<string, ElementId> names = null)
        {
            if (string.IsNullOrWhiteSpace(name)) return "Type the name of the node.";
            if (!NamingUtils.IsValidName(name)) return "These characters are not allowed in view names: \\ : { } [ ] | ; < > ? ` ~";
            var own = new HashSet<ElementId>(Alive(doc, node).Select(s => s.Id));
            names = names ?? ViewNames(doc);
            var suffixes = Enumerable.Range(0, 26).Select(i => ((char)('A' + i)).ToString()).Concat(new[] { Id3D });
            return suffixes.Any(s => names[name.Trim() + " " + s].Any(id => !own.Contains(id))) ? "Views with this name already exist and belong to something else. Choose another name." : null;
        }

        public class Outcome { public List<ElementId> Created = new List<ElementId>(), Updated = new List<ElementId>(); public List<string> Remade = new List<string>(); public Dictionary<string, ElementId> BySide = new Dictionary<string, ElementId>(); }

        /// <summary>Creates or updates the views inside an open transaction and remembers them in every connection of the node.</summary>
        public static Outcome Build(Document doc, List<ConnectionRecord> node, NodeViewOptions o)
        {
            var res = new Outcome();
            double angle = o.Rotate ? ColumnAngle(doc, node[0]) : 0;
            var box = BoxOf(doc, node, angle);
            string name = o.Name.Trim();
            var problem = NameProblem(doc, node, name); if (problem != null) throw new OokException(problem);
            // views made under another name stay as they are; this name gets its own set
            var stored = Alive(doc, node).Where(s => string.Equals(doc.GetElement(s.Id).Name, name + " " + s.Letter, StringComparison.CurrentCultureIgnoreCase)).ToList();
            var keep = stored.Where(s => s.Side == Id3D ? !o.View3D : !o.Sides.Contains(s.Side)).ToList(); // unticked: left alone
            var now = new List<Stored>(keep);
            var type = doc.GetDefaultElementTypeId(ElementTypeGroup.ViewTypeSection);
            if (!(doc.GetElement(type) is ViewFamilyType vt) || vt.ViewFamily != ViewFamily.Section)
                type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(t => t.ViewFamily == ViewFamily.Section)?.Id
                    ?? throw new OokException("The project has no section view type.");
            string Free() => Enumerable.Range(0, 26).Select(i => ((char)('A' + i)).ToString()).First(l => stored.All(s => s.Letter != l) && now.All(s => s.Letter != l));

            foreach (var side in AllSides.Where(o.Sides.Contains))
            {
                var old = stored.FirstOrDefault(s => s.Side == side);
                var v = old == null ? null : doc.GetElement(old.Id) as ViewSection;
                string letter = old?.Letter ?? Free();
                if (v != null && Refit(v, box, side)) res.Updated.Add(v.Id);
                else
                {
                    if (v != null) { doc.Delete(v.Id); res.Remade.Add(name + " " + letter); }
                    v = NewSection(doc, type, box, side);
                    v.ViewTemplateId = ElementId.InvalidElementId; // before the display style: a template would lock it
                    v.Name = name + " " + letter;
                    v.DisplayStyle = DisplayStyle.HLR;
                    res.Created.Add(v.Id);
                }
                Dress(v, o.Scale);
                v.CropBoxActive = true; v.CropBoxVisible = false;
                now.Add(new Stored { Side = side, Id = v.Id, Letter = letter });
                res.BySide[side] = v.Id;
            }
            if (o.View3D)
            {
                var old = stored.FirstOrDefault(s => s.Side == Id3D);
                var v = old == null ? null : doc.GetElement(old.Id) as View3D;
                bool isNew = v == null;
                if (isNew) { v = New3D(doc); v.ViewTemplateId = ElementId.InvalidElementId; v.Name = name + " " + Id3D; res.Created.Add(v.Id); } else res.Updated.Add(v.Id);
                Dress(v, o.Scale);
                Fit3D(v, box, isNew);
                now.Add(new Stored { Side = Id3D, Id = v.Id, Letter = Id3D });
                res.BySide[Id3D] = v.Id;
            }
            doc.Regenerate();
            foreach (var side in AllSides)
                if (res.BySide.TryGetValue(side, out var id)) WeldSymbols.Update(doc, (View)doc.GetElement(id));
            foreach (var r in node)
            {
                r.State[KName] = name; r.State.Set(KScale, o.Scale); r.State.Set(KRot, o.Rotate);
                r.State[KIds] = string.Join(",", now.Select(s => s.Side + ":" + Ids.Value(s.Id) + ":" + s.Letter));
                ConnectionStore.UpdateState(doc, r);
            }
            return res;
        }

        public static Result Command(UIApplication uiapp)
        {
            var uidoc = uiapp.ActiveUIDocument; var doc = uidoc.Document;
            try
            {
                using (var mark = new Highlight(uidoc))
                {
                    var rec = Flow.PickConnection(uidoc);
                    if (rec.Members.Any(m => doc.GetElement(m) == null)) throw new OokException("A member of this connection was deleted.");
                    var node = Node(doc, rec);
                    mark.Show(node.SelectMany(r => r.Members.Concat(r.Parts)).Select(doc.GetElement));
                    var names = ViewNames(doc);
                    var w = new NodeViewsWindow(Initial(doc, node), ColumnAngle(doc, rec), n => NameProblem(doc, node, n, names),
                        Alive(doc, node).Count > 0);
                    if (w.ShowDialog() != true) return Result.Cancelled;
                    Outcome res;
                    using (var t = new Transaction(doc, "Ook: node views " + w.Options.Name))
                    {
                        t.Start(); res = Build(doc, node, w.Options);
                        if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit did not accept the views.");
                    }
                    string List(IEnumerable<ElementId> ids) => string.Join("\n", ids.Select(i => "• " + doc.GetElement(i).Name));
                    var msg = "";
                    if (res.Created.Count > 0) msg += Lang.T("Views created") + ":\n" + List(res.Created);
                    if (res.Updated.Count > 0) msg += (msg == "" ? "" : "\n\n") + Lang.T("Views updated") + ":\n" + List(res.Updated);
                    if (res.Remade.Count > 0) msg += "\n\n" + Lang.T("Made anew because the node or its direction changed (dimensions in them are lost)") + ": " + string.Join(", ", res.Remade);
                    Log.Write("Node views 1:" + w.Options.Scale + ": " + msg.Replace("\n", " "));
                    TaskDialog.Show("Ook", msg);
                    return Result.Succeeded;
                }
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (OokException ex) { TaskDialog.Show("Ook", Lang.T(ex.Message)); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); TaskDialog.Show("Ook", Lang.T("Error") + ": " + Lang.T(ex.Message) + "\n\n" + Lang.T("Details are in") + " " + Log.PathName); return Result.Failed; }
        }
    }
}
