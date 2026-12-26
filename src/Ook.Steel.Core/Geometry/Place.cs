using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Families;

namespace Ook.Steel.Core.Geometry
{
    /// <summary>Local right-handed frame: U, V, N unit vectors and origin O.</summary>
    public class LocalFrame
    {
        public XYZ O, U, V, N;
        public XYZ P(double xMm, double yMm, double zMm) => O + U * Core.U.Ft(xMm) + V * Core.U.Ft(yMm) + N * Core.U.Ft(zMm);
    }

    /// <summary>Places plates, bolts and welds on faces and corrects their position by measuring the result,
    /// so the plugin does not depend on where a family has its origin.</summary>
    public static class Place
    {
        static bool _boltLogged;
        static Parameter FindLengthParam(Element e, params string[] names)
        {
            foreach (var n in names) { var p = e.LookupParameter(n); if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double) return p; }
            return null;
        }

        static List<Parameter> FreeLengthParams(FamilyInstance fi)
        {
            var res = new List<Parameter>();
            foreach (Parameter p in fi.Parameters)
            {
                if (p.IsReadOnly || p.StorageType != StorageType.Double || p.Definition == null) continue;
                if (p.Definition is InternalDefinition idf && idf.BuiltInParameter != BuiltInParameter.INVALID) continue;
                try { if (p.Definition.GetDataType() != SpecTypeId.Length) continue; } catch { continue; }
                res.Add(p);
            }
            return res;
        }

        /// <summary>Chamfers one corner of a plate (family switches "Corner Cut A..D", legs X1 along family X, X2 along family Y;
        /// A=(-X,+Y), B=(+X,+Y), C=(+X,-Y), D=(-X,-Y), verified in Revit 2022). corner: a model point at (or near) that corner;
        /// dir1: model direction of leg1 along a plate edge from the corner. Legs are kept 0.3 mm short of a full edge.</summary>
        public static void Chamfer(Document doc, FamilyInstance fi, XYZ corner, XYZ dir1, double leg1Mm, double leg2Mm)
        {
            var T = fi.GetTransform();
            var loc = T.Inverse.OfPoint(corner);
            var bb = GeoUtil.Solids(fi).SelectMany(so => so.Edges.Cast<Edge>().SelectMany(e => e.Tessellate())).Select(q => T.Inverse.OfPoint(q)).ToList();
            double cx = (bb.Min(q => q.X) + bb.Max(q => q.X)) / 2, cy = (bb.Min(q => q.Y) + bb.Max(q => q.Y)) / 2;
            double w = Core.U.Mm(bb.Max(q => q.X) - bb.Min(q => q.X)), h = Core.U.Mm(bb.Max(q => q.Y) - bb.Min(q => q.Y));
            bool px = loc.X > cx, py = loc.Y > cy;
            string k = !px && py ? "A" : px && py ? "B" : px && !py ? "C" : "D";
            bool leg1AlongX = Math.Abs(dir1.Normalize().DotProduct(T.BasisX)) > 0.5;
            double lx = leg1AlongX ? leg1Mm : leg2Mm, ly = leg1AlongX ? leg2Mm : leg1Mm;
            lx = Math.Min(lx, w - 0.3); ly = Math.Min(ly, h - 0.3);
            var sw = ParamNames.CornerCut(fi, k); var p1 = ParamNames.CornerCut(fi, k, 1); var p2 = ParamNames.CornerCut(fi, k, 2);
            if (sw == null || p1 == null || p2 == null) throw new OokException("Plate family: corner cut parameters not found (" + k + ").");
            sw.Set(1); p1.Set(Core.U.Ft(lx)); p2.Set(Core.U.Ft(ly));
            doc.Regenerate();
        }

        /// <summary>One-off diagnostic: which corner each "Corner Cut A..D" switch cuts and which leg (X1/X2) runs along which
        /// family axis, in the family's own coordinates (independent of how the plate was placed). Logged as PLATECUT.</summary>
        static void ProbeCuts(Document doc, FamilyInstance fi)
        {
            var T = fi.GetTransform();
            var sol = GeoUtil.Solids(fi);
            var pts = new List<XYZ>();
            foreach (var so in sol) foreach (Edge e in so.Edges) pts.AddRange(e.Tessellate());
            var loc = pts.Select(q => T.Inverse.OfPoint(q)).ToList();
            double x0 = loc.Min(q => q.X), x1 = loc.Max(q => q.X), y0 = loc.Min(q => q.Y), y1 = loc.Max(q => q.Y), z0 = loc.Min(q => q.Z), z1 = loc.Max(q => q.Z);
            Log.Write($"PLATECUT local box x[{Core.U.F(Core.U.Mm(x0))};{Core.U.F(Core.U.Mm(x1))}] y[{Core.U.F(Core.U.Mm(y0))};{Core.U.F(Core.U.Mm(y1))}] z[{Core.U.F(Core.U.Mm(z0))};{Core.U.F(Core.U.Mm(z1))}] mirrored={fi.Mirrored}");
            bool Solid(double lx, double ly)
            {
                var a = T.OfPoint(new XYZ(lx, ly, z0 - Core.U.Ft(5))); var b = T.OfPoint(new XYZ(lx, ly, z1 + Core.U.Ft(5)));
                var ln = Line.CreateBound(a, b);
                foreach (var so in GeoUtil.Solids(fi)) { var r = so.IntersectWithCurve(ln, new SolidCurveIntersectionOptions()); if (r != null && r.SegmentCount > 0) return true; }
                return false;
            }
            double e4 = Core.U.Ft(4), e50 = Core.U.Ft(50);
            foreach (var k in new[] { "A", "B", "C", "D" })
            {
                var sw = ParamNames.CornerCut(fi, k);
                var l1 = ParamNames.CornerCut(fi, k, 1); var l2 = ParamNames.CornerCut(fi, k, 2);
                if (sw == null || l1 == null || l2 == null) { Log.Write($"PLATECUT {k}: parameters missing"); continue; }
                int o = sw.AsInteger(); double o1 = l1.AsDouble(), o2 = l2.AsDouble();
                sw.Set(1); l1.Set(Core.U.Ft(80)); l2.Set(Core.U.Ft(20)); doc.Regenerate();
                var corners = new[] { ("x0y0", x0, y0, 1, 1), ("x1y0", x1, y0, -1, 1), ("x0y1", x0, y1, 1, -1), ("x1y1", x1, y1, -1, -1) };
                var cut = corners.Where(c => !Solid(c.Item2 + c.Item4 * e4, c.Item3 + c.Item5 * e4)).ToList();
                var sb = new System.Text.StringBuilder($"PLATECUT {k}: cut corners [{string.Join(",", cut.Select(c => c.Item1))}]");
                foreach (var c in cut)
                {
                    bool alongX = !Solid(c.Item2 + c.Item4 * e50, c.Item3 + c.Item5 * e4);
                    bool alongY = !Solid(c.Item2 + c.Item4 * e4, c.Item3 + c.Item5 * e50);
                    sb.Append($" {c.Item1}: 80mm leg (X1) along {(alongX ? "X" : alongY ? "Y" : "?")}");
                }
                Log.Write(sb.ToString());
                sw.Set(o); l1.Set(o1); l2.Set(o2); doc.Regenerate();
            }
        }

        /// <summary>Box plate: size along f.U = lenMm (from 0), along f.V = widMm (from 0), thickness along +f.N from the plane
        /// through f.O (plus nOffsetMm). Hosted on a face of hostElem with normal f.N, at any distance (the host offset moves it).</summary>
        /// <summary>Reference planes made to carry plates with no host element (Flow stores them with the connection and deletes them with it).</summary>
        public static readonly List<ElementId> WorkPlanes = new List<ElementId>();
        static View WorkPlaneView(Document doc)
        {
            bool Ok(View v) => v != null && !v.IsTemplate && (v.ViewType == ViewType.ThreeD || v.ViewType == ViewType.FloorPlan || v.ViewType == ViewType.CeilingPlan || v.ViewType == ViewType.EngineeringPlan || v.ViewType == ViewType.Section || v.ViewType == ViewType.Elevation);
            // a 3D view takes a reference plane of any direction; plans and sections only as a fallback
            if (Ok(Views.Open(doc)) && Views.Open(doc).ViewType == ViewType.ThreeD) return Views.Open(doc);
            var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(Ok).ToList();
            return views.FirstOrDefault(v => v.ViewType == ViewType.ThreeD) ?? (Ok(Views.Open(doc)) ? Views.Open(doc) : views.FirstOrDefault()) ?? Views.Open(doc);
        }
        /// <summary>Reference plane through p, containing the directions u and v; deleted with the connection.</summary>
        static ReferencePlane NewWorkPlane(Document doc, XYZ p, XYZ u, XYZ v)
        {
            var rp = doc.Create.NewReferencePlane(p, p + u, v, WorkPlaneView(doc));
            try { rp.Name = "Ook " + Ids.Value(rp.Id); } catch { }
            WorkPlanes.Add(rp.Id);
            return rp;
        }

        /// <summary>Cuts a member by a plane: everything on the side n of the plane through p goes (family OOK_Cutter, a box void on its
        /// own reference plane). dir: a direction in the plane; half: only the part from p on toward dir is cut (two planes that meet on
        /// a column axis). The void is little larger than the part it takes away; when that leaves something behind, the largest one is tried.
        /// The result is measured; false (nothing left behind) if Revit did not cut this member. The cutter is deleted with the connection,
        /// the member is whole again then.</summary>
        public static bool CutByPlane(Document doc, Element member, XYZ p, XYZ n, XYZ dir, bool half)
        {
            var across = n.CrossProduct(dir).Normalize(); var part = Beyond(member, p, n, dir, across, half);
            if (CutterFamily.HasSized(doc) && CutBy(doc, member, p, n, dir, half, null, part, true)) return true;
            CutterFamily.Box box = null;
            try { box = CutterFamily.Pick(part.a1 - (half ? 0 : part.a0), part.b1 - part.b0, part.h); }
            catch (Exception ex) { Log.Write("Cutter size: " + ex.Message); }
            if (box != null && CutBy(doc, member, p, n, dir, half, box, part)) return true;
            return CutBy(doc, member, p, n, dir, half, null, part);
        }

        /// <summary>The part of a member beyond a plane: its reach along dir (a0–a1) and across (b0–b1) from p, and above the plane (h), mm.</summary>
        static (double a0, double a1, double b0, double b1, double h) Beyond(Element member, XYZ p, XYZ n, XYZ dir, XYZ across, bool half)
        {
            double a0 = 0, a1 = 0, b0 = 0, b1 = 0, h = 0; bool any = false;
            void Take(XYZ q)
            {
                var d = q - p; double a = Core.U.Mm(d.DotProduct(dir)), b = Core.U.Mm(d.DotProduct(across)), z = Core.U.Mm(d.DotProduct(n));
                if (!any) { a0 = a1 = a; b0 = b1 = b; any = true; }
                a0 = Math.Min(a0, a); a1 = Math.Max(a1, a); b0 = Math.Min(b0, b); b1 = Math.Max(b1, b); h = Math.Max(h, z);
            }
            // a polygon without what lies on the lower side of a plane
            List<XYZ> Clip(List<XYZ> poly, XYZ normal)
            {
                var res = new List<XYZ>();
                for (int i = 0; i < poly.Count; i++)
                {
                    XYZ u = poly[i], v = poly[(i + 1) % poly.Count]; double du = (u - p).DotProduct(normal), dv = (v - p).DotProduct(normal);
                    if (du >= 0) res.Add(u);
                    if (du >= 0 != dv >= 0) res.Add(u + (v - u) * (du / (du - dv)));
                }
                return res;
            }
            foreach (var so in GeoUtil.Solids(member)) foreach (Face f in so.Faces)
            {
                var mesh = Native.Keep(f.Triangulate()); if (mesh == null) continue;
                for (int i = 0; i < mesh.NumTriangles; i++)
                {
                    var t = mesh.get_Triangle(i); var poly = Clip(new List<XYZ> { t.get_Vertex(0), t.get_Vertex(1), t.get_Vertex(2) }, n);
                    if (half) poly = Clip(poly, dir);
                    foreach (var q in poly) Take(q);
                }
            }
            return (a0, a1, b0, b1, h);
        }

        static bool CutBy(Document doc, Element member, XYZ p, XYZ n, XYZ dir, bool half, CutterFamily.Box box, (double a0, double a1, double b0, double b1, double h) part, bool sized = false)
        {
            int planes = WorkPlanes.Count; FamilyInstance fi = null; string why;
            try
            {
                var sym = CutterFamily.Type(doc, box, sized); var across = n.CrossProduct(dir).Normalize();
                XYZ o;
                if (sized) o = p + across * Core.U.Ft(part.b0 - CutterFamily.Spare) + (half ? XYZ.Zero : dir * Core.U.Ft(part.a0 - CutterFamily.Spare));
                else if (box == null) o = half ? p : p - dir * Core.U.Ft(CutterFamily.Length / 2);
                else o = p + across * Core.U.Ft((part.b0 + part.b1) / 2) + (half ? XYZ.Zero : dir * Core.U.Ft((part.a0 + part.a1 - box.L) / 2));
                var rp = NewWorkPlane(doc, o, dir, across);
                doc.Regenerate();
                fi = doc.Create.NewFamilyInstance(rp.GetReference(), o, dir, sym);
                if (sized)
                {
                    void Size(string name, double mm) => (fi.LookupParameter(name) ?? throw new OokException("no parameter " + name)).Set(Core.U.Ft(Math.Max(5, mm)));
                    Size(CutterFamily.PL, part.a1 - (half ? 0 : part.a0) + (half ? 1 : 2) * CutterFamily.Spare); Size(CutterFamily.PW, part.b1 - part.b0 + 2 * CutterFamily.Spare); Size(CutterFamily.PH, part.h + CutterFamily.Spare);
                }
                doc.Regenerate();
                if (fi.GetTransform().BasisZ.DotProduct(n) < 0 && fi.CanFlipWorkPlane) { fi.IsWorkPlaneFlipped = !fi.IsWorkPlaneFlipped; doc.Regenerate(); }
                var T = fi.GetTransform();
                if (T.BasisZ.DotProduct(n) < 0.999 || T.BasisX.DotProduct(dir) < 0.999 || T.Origin.DistanceTo(o) > Core.U.Ft(0.5))
                    throw new OokException($"cutter turned wrong: Z={T.BasisZ} X={T.BasisX} off {Core.U.F(Core.U.Mm(T.Origin.DistanceTo(o)))}");
                if (!InstanceVoidCutUtils.CanBeCutWithVoid(member)) throw new OokException("Revit does not cut this element with voids");
                InstanceVoidCutUtils.AddInstanceVoidCut(doc, member, fi);
                doc.Regenerate();
                double left = 0; int pts = 0;
                foreach (var so in GeoUtil.Solids(member)) foreach (Edge e in so.Edges) foreach (var q in e.Tessellate())
                { pts++; if (!half || (q - p).DotProduct(dir) > Core.U.Ft(1)) left = Math.Max(left, Core.U.Mm((q - p).DotProduct(n))); }
                Log.Write($"Plane cut of {Ids.Value(member.Id)} with {sym.FamilyName}: {Core.U.F(left)} mm left beyond the plane" + (sized ? $", void {Core.U.F(part.a1 - part.a0)} x {Core.U.F(part.b1 - part.b0)} x {Core.U.F(part.h)}" : ""));
                if (pts > 0 && left < 0.5) { WorkPlanes.Add(fi.Id); HideFromCursor(doc, fi); return true; }
                why = "the member was not cut";
            }
            catch (Exception ex) { why = ex.Message; }
            Log.Write($"Plane cut of {Ids.Value(member.Id)} failed: {why}");
            try
            {
                if (fi != null && fi.IsValidObject) doc.Delete(fi.Id);
                DropCutters(doc, planes);
            }
            catch (Exception ex) { Log.Write("Plane cut clean-up: " + ex.Message); }
            return false;
        }

        /// <summary>Cuts a slot through a plate from its edge: a box void that starts at p, runs len mm along dir (and a little past the edge) and h mm along n,
        /// through the whole thickness (a leaning slot: a little wider). False (nothing left behind) if Revit did not cut it, or if the void with free sizes is not there.</summary>
        public static bool CutSlot(Document doc, Element plate, XYZ p, XYZ n, XYZ dir, double len, double h)
        {
            if (!CutterFamily.HasSized(doc)) { Log.Write("Slot: no cutter with free sizes"); return false; }
            int planes = WorkPlanes.Count; FamilyInstance fi = null; string why;
            double Volume() => GeoUtil.Solids(plate).Sum(s => s.Volume) * Math.Pow(304.8, 3);
            try
            {
                var across = n.CrossProduct(dir).Normalize(); double b0 = double.MaxValue, b1 = double.MinValue, before = Volume();
                foreach (var so in GeoUtil.Solids(plate)) foreach (Edge e in so.Edges) foreach (var q in e.Tessellate())
                {
                    double t = Core.U.Mm((q - p).DotProduct(across)); b0 = Math.Min(b0, t); b1 = Math.Max(b1, t);
                }
                var o = p + across * Core.U.Ft(b0 - CutterFamily.Spare); var rp = NewWorkPlane(doc, o, dir, across); doc.Regenerate();
                fi = doc.Create.NewFamilyInstance(rp.GetReference(), o, dir, CutterFamily.Type(doc, null, true));
                foreach (var (name, mm) in new[] { (CutterFamily.PL, len + CutterFamily.Spare), (CutterFamily.PW, b1 - b0 + 2 * CutterFamily.Spare), (CutterFamily.PH, h) })
                    (fi.LookupParameter(name) ?? throw new OokException("no parameter " + name)).Set(Core.U.Ft(mm));
                doc.Regenerate();
                if (fi.GetTransform().BasisZ.DotProduct(n) < 0 && fi.CanFlipWorkPlane) { fi.IsWorkPlaneFlipped = !fi.IsWorkPlaneFlipped; doc.Regenerate(); }
                var T = fi.GetTransform();
                if (T.BasisZ.DotProduct(n) < 0.999 || T.BasisX.DotProduct(dir) < 0.999 || T.Origin.DistanceTo(o) > Core.U.Ft(0.5)) throw new OokException($"cutter turned wrong: Z={T.BasisZ} X={T.BasisX}");
                InstanceVoidCutUtils.AddInstanceVoidCut(doc, plate, fi); doc.Regenerate();
                double gone = before - Volume(); Log.Write($"Slot in {Ids.Value(plate.Id)}: {Core.U.F(len)} x {Core.U.F(h)}, {gone:0} mm³ gone");
                if (gone > 0.5 * len * h) { WorkPlanes.Add(fi.Id); HideFromCursor(doc, fi); return true; }
                why = "the plate was not cut";
            }
            catch (Exception ex) { why = ex.Message; }
            Log.Write($"Slot in {Ids.Value(plate.Id)} failed: {why}");
            try { if (fi != null && fi.IsValidObject) doc.Delete(fi.Id); DropCutters(doc, planes); } catch (Exception ex) { Log.Write("Slot clean-up: " + ex.Message); }
            return false;
        }

        /// <summary>Deletes the cutters and reference planes made since the list WorkPlanes held 'keep' elements.</summary>
        public static void DropCutters(Document doc, int keep)
        {
            while (WorkPlanes.Count > keep) { var id = WorkPlanes[WorkPlanes.Count - 1]; WorkPlanes.RemoveAt(WorkPlanes.Count - 1); if (doc.GetElement(id) != null) doc.Delete(id); }
            doc.Regenerate();
        }

        /// <summary>The cursor finds a void also where its detail level does not show it (Pavel 2026-12-24): in the open views it is hidden. It cuts all the same.</summary>
        static void HideFromCursor(Document doc, FamilyInstance fi)
        {
            try
            {
                foreach (var ui in new Autodesk.Revit.UI.UIDocument(doc).GetOpenUIViews())
                    if (doc.GetElement(ui.ViewId) is View v && !v.IsTemplate && fi.CanBeHidden(v)) v.HideElements(new List<ElementId> { fi.Id });
            }
            catch (Exception ex) { Log.Write("Cutter not hidden: " + ex.Message); }
        }

        public static bool DiagPlateCuts = false; // true: log PLATECUT corner map once (diagnostic)
        public static FamilyInstance Plate(Document doc, Element hostElem, LocalFrame f, double lenMm, double widMm, double tMm, XYZ insidePoint, double nOffsetMm = 0)
        {
            var sym = FamilyService.PlateType(doc, tMm);
            // host: a face of hostElem in the plate plane; with no host element, an invisible sketch plane through insidePoint
            Reference hostRef; XYZ faceOrigin;
            if (hostElem != null)
            {
                // any parallel face within 2 m will do: the position across the face is set from the f.O plane with the host offset
                var face = GeoUtil.FaceAt(hostElem, f.N, insidePoint, Core.U.Ft(2000)) ?? GeoUtil.FaceAt(hostElem, -f.N, insidePoint, Core.U.Ft(2000));
                if (face == null)
                {
                    Log.Write($"Plate host faces of {Ids.Value(hostElem.Id)} (wanted n={f.N}): " + string.Join("; ", GeoUtil.PlanarFaces(hostElem).Select(x => $"{x.Normal} ref={(x.Ref != null)} d={Core.U.F(Core.U.Mm((insidePoint - x.Origin).DotProduct(x.Normal)))}")));
                    throw new OokException($"Host face for plate not found on element {Ids.Value(hostElem.Id)}.");
                }
                hostRef = face.Ref; faceOrigin = face.Origin;
            }
            else
            {
                // a sketch plane reference is refused by NewFamilyInstance ("Failed to create family instance on face"):
                // a reference plane through insidePoint (plane of f.U and f.V) carries the plate; the caller's connection deletes it with its parts
                var rp = NewWorkPlane(doc, insidePoint, f.U, f.V);
                hostRef = rp.GetReference(); faceOrigin = insidePoint;
            }
            var loc = insidePoint - f.N * (insidePoint - faceOrigin).DotProduct(f.N);
            var fi = doc.Create.NewFamilyInstance(hostRef, loc, f.U, sym);
            var pl = FindLengthParam(fi, ParamNames.PlateLength, "Рзм.Длина", "Длина", "Length", "L");
            var pw = FindLengthParam(fi, ParamNames.PlateWidth, "Рзм.Ширина", "Ширина", "Width", "B", "b");
            if (pl == null || pw == null)
            {
                var free = FreeLengthParams(fi);
                Log.Write("Plate params: " + string.Join(", ", free.Select(x => x.Definition.Name)));
                if (pl == null) pl = free.FirstOrDefault(x => x.Definition.Name.IndexOf("Длин", StringComparison.OrdinalIgnoreCase) >= 0 || x.Definition.Name.IndexOf("Length", StringComparison.OrdinalIgnoreCase) >= 0);
                if (pw == null) pw = free.FirstOrDefault(x => x.Definition.Name.IndexOf("Шир", StringComparison.OrdinalIgnoreCase) >= 0 || x.Definition.Name.IndexOf("Width", StringComparison.OrdinalIgnoreCase) >= 0);
            }
            if (pl == null || pw == null) throw new OokException("Plate family: length/width parameters not found.");
            pl.Set(Core.U.Ft(lenMm)); pw.Set(Core.U.Ft(widMm));
            doc.Regenerate();
            var (mn, mx) = GeoUtil.Extents(fi, f.O, f.U, f.V, f.N);
            double eu = Core.U.Mm(mx[0] - mn[0]), ev = Core.U.Mm(mx[1] - mn[1]);
            if (Math.Abs(eu - widMm) < 0.5 && Math.Abs(ev - lenMm) < 0.5 && Math.Abs(lenMm - widMm) > 0.5)
            {
                pl.Set(Core.U.Ft(widMm)); pw.Set(Core.U.Ft(lenMm));
                doc.Regenerate();
                (mn, mx) = GeoUtil.Extents(fi, f.O, f.U, f.V, f.N);
                Log.Write("Plate: swapped length/width parameters.");
            }
            // thickness must go away from the host face (+N): shift with the host offset if the plate sits in or across the face
            // thickness starts at the host face, or nOffsetMm from it along +N (e.g. a stiffener centred on a beam web, hosted on the web face)
            // measured from the f.O plane (not from the face found): any parallel face of the host can carry the plate
            double hostN = Core.U.Ft(nOffsetMm);
            if (Math.Abs(mn[2] - hostN) > Core.U.Ft(0.1))
            {
                var off = fi.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM);
                if (off != null && !off.IsReadOnly)
                {
                    double d = hostN - mn[2];
                    off.Set(off.AsDouble() + d);
                    // moved in its plane at the same time: one regeneration for both
                    var side = f.U * (0 - mn[0]) + f.V * (0 - mn[1]); if (side.GetLength() > 1e-6) ElementTransformUtils.MoveElement(doc, fi.Id, side);
                    doc.Regenerate();
                    (mn, mx) = GeoUtil.Extents(fi, f.O, f.U, f.V, f.N);
                    if (Math.Abs(mn[2] - hostN) > Core.U.Ft(0.1)) // offset acts the other way
                    {
                        off.Set(off.AsDouble() - 2 * d);
                        doc.Regenerate();
                        (mn, mx) = GeoUtil.Extents(fi, f.O, f.U, f.V, f.N);
                    }
                    Log.Write($"Plate: host offset {Core.U.F(Core.U.Mm(off.AsDouble()))} mm");
                }
                else Log.Write("Plate: host offset parameter not available.");
                if (Math.Abs(mn[2] - hostN) > Core.U.Ft(0.1)) throw new OokException("Plate could not be placed on the face (thickness side).");
            }
            var move = f.U * (0 - mn[0]) + f.V * (0 - mn[1]);
            if (move.GetLength() > 1e-6)
            {
                ElementTransformUtils.MoveElement(doc, fi.Id, move); doc.Regenerate();
                (mn, mx) = GeoUtil.Extents(fi, f.O, f.U, f.V, f.N);
            }
            Log.Write($"Plate {Ids.Value(fi.Id)} box u[{Core.U.F(Core.U.Mm(mn[0]))};{Core.U.F(Core.U.Mm(mx[0]))}] v[{Core.U.F(Core.U.Mm(mn[1]))};{Core.U.F(Core.U.Mm(mx[1]))}] n[{Core.U.F(Core.U.Mm(mn[2]))};{Core.U.F(Core.U.Mm(mx[2]))}]");
            if (DiagPlateCuts) { DiagPlateCuts = false; try { ProbeCuts(doc, fi); } catch (Exception ex) { Log.Write("PLATECUT failed: " + ex.Message); } }
            _placed.Add((fi, fi.GetTransform().Origin));
            return fi.As(PartRole.Cover);
        }

        /// <summary>Bolt set hosted on a plate face with outward normal n at point p; shank goes into the face.
        /// Family FamilyService.BoltFamily: washer and nut sit on the host face, the second washer and the head at depth "Grip"
        /// (= clamped package thickness); "Bolt Length" is the real bolt length. The holes are cut after the build (BoltHoles).
        /// blind: a bolt type without the nut; the host face is then the inner side of the tube wall, the normal n points into the tube.
        /// The position is checked and corrected for all bolts of the connection together (Settle): one regeneration instead of one per bolt.</summary>
        public static FamilyInstance Bolt(Document doc, Element plate, XYZ p, XYZ n, XYZ refDir, int dMm, double gripMm, double nominalMm, bool blind = false)
        {
            var sym = blind ? BlindBolt.Type(doc, dMm) : FamilyService.BoltType(doc, dMm, nominalMm);
            var face = GeoUtil.FaceAt(plate, n, p, Core.U.Ft(2)) ?? throw new OokException("Plate face for bolts not found.");
            var loc = p - n * (p - face.Origin).DotProduct(n);
            var fi = doc.Create.NewFamilyInstance(face.Ref, loc, refDir, sym);
            var pg = ParamNames.Get(fi, ParamNames.Grip); var pl = ParamNames.Get(fi, ParamNames.BoltLength);
            FamilyService.Name(sym, blind ? "Hollo-Bolt" : "EN ISO 4014", Lang.T(blind ? "Blind bolt" : "Bolt") + " M" + dMm, fi);
            if (pg == null || pl == null) throw new OokException("The bolt family in the project is not the one of the plugin: " + sym.FamilyName);
            pg.Set(Core.U.Ft(gripMm)); pl.Set(Core.U.Ft(nominalMm));
            if (blind) foreach (var off in new[] { ParamNames.WasherNut, ParamNames.LockNut }) { var q = ParamNames.Get(fi, off); if (q != null && !q.IsReadOnly) q.Set(0); }
            double Ty(string s) => Core.U.Mm(FamilyService.TypeLength(sym, s) ?? 0);
            // bolt mass (kg) for schedules
            ParamNames.Get(fi, ParamNames.BoltMass)?.Set(blind ? (0.866 * Ty("s") * Ty("s") * Ty("k") + Math.PI / 4 * dMm * dMm * nominalMm) * 7.85e-6 : ShopParams.BoltKg(sym, dMm, nominalMm));
            _bolts.Add(new Set { Bolt = fi, At = loc, N = n, U = refDir, Want = gripMm + Ty("h") + Ty("k") });   // washer and head beyond the far face
            return fi;
        }

        sealed class Set { public FamilyInstance Bolt; public XYZ At, N, U; public double Want; public XYZ V => N.CrossProduct(U).Normalize(); }
        static readonly List<Set> _bolts = new List<Set>();
        /// <summary>Plates and welds of this build with the place they were put at.</summary>
        static readonly List<(FamilyInstance fi, XYZ at)> _placed = new List<(FamilyInstance, XYZ)>();
        static FamilyInstance Placed(FamilyInstance fi, XYZ at) { _placed.Add((fi, at)); return fi; }
        /// <summary>A plate that its builder has moved on purpose after placing it.</summary>
        public static void Moved(FamilyInstance fi) { _placed.RemoveAll(p => p.fi.IsValidObject && p.fi.Id == fi.Id); _placed.Add((fi, fi.GetTransform().Origin)); }

        /// <summary>Before a build: nothing is left of one that was broken off.</summary>
        public static void ForgetParts() { _bolts.Clear(); _placed.Clear(); }

        /// <summary>After all parts of a connection are placed: bolts are turned and centred, and what has slid on its host is put back.</summary>
        public static void Settle(Document doc) { SettleBolts(doc); PutBack(doc); }

        /// <summary>A part on the face of a member slides along with the end of that face when Revit changes the length of the member later in the same
        /// build (Pavel's friend 2026-12-24, haunch of T6 about 150 mm off after a rebuild). Every part is compared with the place it was put at.</summary>
        static void PutBack(Document doc)
        {
            var all = _placed.Where(p => p.fi.IsValidObject).ToList(); _placed.Clear(); if (all.Count == 0) return;
            doc.Regenerate(); int n = 0; double most = 0;
            foreach (var (fi, at) in all)
            {
                var off = at - fi.GetTransform().Origin; double mm = Core.U.Mm(off.GetLength()); if (mm < 0.3) continue;
                ElementTransformUtils.MoveElement(doc, fi.Id, off); doc.Regenerate(); n++; most = Math.Max(most, mm);
                double left = Core.U.Mm(at.DistanceTo(fi.GetTransform().Origin));
                Log.Write($"Part {Ids.Value(fi.Id)} ({fi.Symbol.FamilyName}) had slid {Core.U.F(mm)} mm, now {Core.U.F(left)} mm off");
                if (left > 1) throw new OokException("A part of the connection does not stay at its place on the member. The connection was not built.");
            }
            if (n > 0) Log.Write($"Slid parts put back: {n} of {all.Count}, up to {Core.U.F(most)} mm");
        }

        /// <summary>After all parts are placed: the bolts placed since the last call are turned to the right side and centred; throws when one does not fit.</summary>
        static void SettleBolts(Document doc)
        {
            var all = _bolts.Where(b => b.Bolt.IsValidObject).ToList(); _bolts.Clear(); if (all.Count == 0) return;
            doc.Regenerate();
            // the shank must go into the plate: the head at grip + k below the face
            var ext = all.ToDictionary(b => b, b => GeoUtil.Extents(b.Bolt, b.At, b.U, b.V, b.N));
            var wrong = all.Where(b => Math.Abs(-Core.U.Mm(ext[b].min[2]) - b.Want) > 1.0 && b.Bolt.CanFlipWorkPlane).ToList();
            if (wrong.Count > 0)
            {
                foreach (var b in wrong) b.Bolt.IsWorkPlaneFlipped = !b.Bolt.IsWorkPlaneFlipped;
                doc.Regenerate();
                foreach (var b in wrong) ext[b] = GeoUtil.Extents(b.Bolt, b.At, b.U, b.V, b.N);
                Log.Write($"Bolts: {wrong.Count} of {all.Count} flipped");
            }
            foreach (var b in all)
            {
                var (mn, mx) = ext[b]; double headEnd = -Core.U.Mm(mn[2]);
                if (Math.Abs(headEnd - b.Want) > 1.0)
                    throw new OokException($"Bolt head is not on the far face: bolt reaches {Core.U.F(headEnd)} mm below the plate face, expected {Core.U.F(b.Want)} (grip + washer + head).");
                var move = b.U * -((mn[0] + mx[0]) / 2) + b.V * -((mn[1] + mx[1]) / 2);
                if (move.GetLength() > Core.U.Ft(0.1)) ElementTransformUtils.MoveElement(doc, b.Bolt.Id, move);
            }
            Describe(all[0]);
        }

        static void Describe(Set b)
        {
            var fi = b.Bolt; var loc = b.At; var n = b.N;
            if (!_boltLogged)
            {
                _boltLogged = true;
                try
                {
                    var ps = new List<string>();
                    foreach (Parameter q in fi.Parameters)
                        if (q.Definition != null && q.StorageType == StorageType.Double) ps.Add(q.Definition.Name + "=" + Core.U.F(Core.U.Mm(q.AsDouble())));
                    Log.Write("Bolt params: " + string.Join("; ", ps));
                    int i = 0;
                    foreach (var so in GeoUtil.Solids(fi))
                    {
                        double lo = double.MaxValue, hi = double.MinValue, rmax = 0;
                        foreach (Edge ed in so.Edges)
                            foreach (var q in ed.Tessellate())
                            {
                                var dq = q - loc; double z = dq.DotProduct(n);
                                lo = Math.Min(lo, z); hi = Math.Max(hi, z);
                                rmax = Math.Max(rmax, (dq - n * z).GetLength());
                            }
                        Log.Write($"Bolt solid {i++}: n[{Core.U.F(Core.U.Mm(lo))};{Core.U.F(Core.U.Mm(hi))}] rmax {Core.U.F(Core.U.Mm(rmax))} vol {Core.U.F(so.Volume * 28316.8)} cm3 (0 = host face, + = outside)");
                    }
                }
                catch (Exception ex) { Log.Write("Bolt diag: " + ex.Message); }
            }
        }

        /// <summary>Level for parts that need one (line-based families): the reference level of the given member, else the
        /// highest level at or below point p, else any level.</summary>
        public static Level LevelFor(Document doc, Element member, XYZ p)
        {
            var id = member?.get_Parameter(BuiltInParameter.INSTANCE_REFERENCE_LEVEL_PARAM)?.AsElementId();
            if (id != null && doc.GetElement(id) is Level lv) return lv;
            if (member != null && doc.GetElement(member.LevelId) is Level lv2) return lv2;
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
            if (levels.Count == 0) throw new OokException("The model has no levels. Create a level (Structure tab → Level) and try again.");
            return levels.LastOrDefault(l => l.Elevation <= p.Z + 1e-6) ?? levels[0];
        }

        static bool Inside(Element e, XYZ p, XYZ axis, double halfFt)
        {
            var ln = Line.CreateBound(p - axis * halfFt, p + axis * halfFt);
            foreach (var so in GeoUtil.Solids(e))
            {
                try { var r = so.IntersectWithCurve(ln, new SolidCurveIntersectionOptions()); if (r != null && r.SegmentCount > 0) return true; }
                catch (Exception ex) { Log.Write("Angle probe: " + ex.Message); }
            }
            return false;
        }

        /// <summary>Rolled angle (line-based framing family, see AngleFamily) along 'axis' from 'heel' for lengthMm. The outer heel
        /// corner is at 'heel'; leg A (a.A long) runs along dirA, leg B (a.B long) along dirB (unit vectors square to the axis and to
        /// each other). The family's origin, justification and section rotation do not matter: the section rotations (0, 90, 180,
        /// 270°) and both directions of the line are tried, the solid is measured (leg lengths, material at the heel and none at
        /// the opposite corner) and the fitting one is moved into place. Joins at both ends are switched off (the angle must
        /// keep its length), extensions are zero. Shared by every connection with angles.</summary>
        public static FamilyInstance Angle(Document doc, AngleSize a, XYZ heel, XYZ axis, XYZ dirA, XYZ dirB, double lengthMm, Level level)
        {
            var sym = AngleFamily.Type(doc, a);
            var p0 = heel; var p1 = heel + axis * Core.U.Ft(lengthMm);
            FamilyInstance fi = null; string why = "";
            foreach (var st in new[] { Autodesk.Revit.DB.Structure.StructuralType.Beam, Autodesk.Revit.DB.Structure.StructuralType.Brace })
            {
                try { fi = doc.Create.NewFamilyInstance(Line.CreateBound(p0, p1), sym, level, st); doc.Regenerate(); if (st != Autodesk.Revit.DB.Structure.StructuralType.Beam) Log.Write("Angle placed as a brace"); break; }
                catch (Exception ex) { why += $"{st}: {ex.Message} "; if (fi != null && fi.IsValidObject) { try { doc.Delete(fi.Id); } catch { } } fi = null; }
            }
            if (fi == null) throw new OokException($"Revit could not place the angle {a.Name} ({why.Trim()}).");
            for (int e = 0; e < 2; e++)
                if (Autodesk.Revit.DB.Structure.StructuralFramingUtils.IsJoinAllowedAtEnd(fi, e)) Autodesk.Revit.DB.Structure.StructuralFramingUtils.DisallowJoinAtEnd(fi, e);
            foreach (var b in new[] { BuiltInParameter.START_EXTENSION, BuiltInParameter.END_EXTENSION })
            { var q = fi.get_Parameter(b); if (q != null && !q.IsReadOnly) q.Set(0.0); }
            if (Enum.TryParse("STRUCTURAL_ANALYTICAL_MODEL", out BuiltInParameter am))
            { try { var q = fi.get_Parameter(am); if (q != null && !q.IsReadOnly) q.Set(0); } catch (Exception ex) { Log.Write("Angle analytical model: " + ex.Message); } }
            doc.Regenerate();
            var rot = fi.get_Parameter(BuiltInParameter.STRUCTURAL_BEND_DIR_ANGLE);
            double half = Core.U.Ft(Math.Max(1, lengthMm / 4)), tp = Core.U.Ft(a.T / 2);
            var tried = new List<string>();
            for (int flip = 0; flip < 2; flip++)
            {
                if (flip == 1) { ((LocationCurve)fi.Location).Curve = Line.CreateBound(p1, p0); doc.Regenerate(); }
                for (int k = 0; k < 4; k++)
                {
                    if (rot != null && !rot.IsReadOnly) { rot.Set(k * Math.PI / 2); doc.Regenerate(); }
                    else if (k > 0) break;
                    var (mn, mx) = GeoUtil.Extents(fi, heel, axis, dirA, dirB);
                    double eu = Core.U.Mm(mx[0] - mn[0]), ea = Core.U.Mm(mx[1] - mn[1]), eb = Core.U.Mm(mx[2] - mn[2]);
                    tried.Add($"{flip}/{k * 90}: {Core.U.F(eu)}×{Core.U.F(ea)}×{Core.U.F(eb)}");
                    if (Math.Abs(ea - a.A) > 1 || Math.Abs(eb - a.B) > 1) continue;
                    var mid = heel + axis * ((mn[0] + mx[0]) / 2);
                    bool heelFull = Inside(fi, mid + dirA * (mn[1] + tp) + dirB * (mn[2] + tp), axis, half);
                    bool farEmpty = !Inside(fi, mid + dirA * (mx[1] - tp) + dirB * (mx[2] - tp), axis, half);
                    if (!heelFull || !farEmpty) { tried[tried.Count - 1] += heelFull ? " (far corner full)" : " (heel empty)"; continue; }
                    var move = axis * -mn[0] + dirA * -mn[1] + dirB * -mn[2];
                    // the result is measured: Revit may put a member elsewhere than asked (seen in 2027 above the top of a column); then the location
                    // line itself is set, by the distance that is still missing
                    for (int go = 0; go < 4 && move.GetLength() > Core.U.Ft(0.05); go++)
                    {
                        var was = mn;
                        if (go == 0) ElementTransformUtils.MoveElement(doc, fi.Id, move);
                        else { var lc = (LocationCurve)fi.Location; lc.Curve = lc.Curve.CreateTransformed(Transform.CreateTranslation(move)); }
                        doc.Regenerate();
                        (mn, mx) = GeoUtil.Extents(fi, heel, axis, dirA, dirB);
                        var left = axis * -mn[0] + dirA * -mn[1] + dirB * -mn[2];
                        if (left.GetLength() > Core.U.Ft(0.05))
                            Log.Write($"Angle {a.Name}: moved by {Log.P(move)}, still {Log.P(left)} off (box A from {Core.U.F(Core.U.Mm(was[1]))} to {Core.U.F(Core.U.Mm(mn[1]))}, line {Log.P(((LocationCurve)fi.Location).Curve.GetEndPoint(0))})");
                        move = left;
                    }
                    Log.Write($"Angle {a.Name} {Ids.Value(fi.Id)}: rotation {k * 90}°, line {(flip == 1 ? "reversed" : "as drawn")}, box axis[{Core.U.F(Core.U.Mm(mn[0]))};{Core.U.F(Core.U.Mm(mx[0]))}] A[{Core.U.F(Core.U.Mm(mn[1]))};{Core.U.F(Core.U.Mm(mx[1]))}] B[{Core.U.F(Core.U.Mm(mn[2]))};{Core.U.F(Core.U.Mm(mx[2]))}]");
                    if (move.GetLength() > Core.U.Ft(0.5)) throw new OokException($"Revit did not put the angle into place: {a.Name} ({Core.U.F(Core.U.Mm(move.GetLength()))} mm off).");
                    if (Math.Abs(Core.U.Mm(mx[0] - mn[0]) - lengthMm) > 1)
                        throw new OokException($"Angle {a.Name}: length {Core.U.F(Core.U.Mm(mx[0] - mn[0]))} instead of {Core.U.F(lengthMm)} (Revit changed the angle end).");
                    Schedules.KeepMetres(doc, fi);
                    return fi.As(PartRole.Angle);
                }
            }
            Log.Write($"Angle {a.Name}: no orientation fits, tried " + string.Join("; ", tried));
            try { doc.Delete(fi.Id); } catch { }
            throw new OokException($"The angle {a.Name} could not be turned into place (family section not recognised).");
        }

        /// <summary>Round fillet weld round a tube (family OOK_WeldRing D..., see WeldRingFamily) on a host face (outward normal n):
        /// tube axis through 'centre', root radius rMm (the tube radius the family was built for), the arc starts at the radial
        /// direction startDir (in the face plane) and runs sweepRad (≤ 2π) toward n × startDir. Returns null when the family for
        /// this tube is not loaded (the caller falls back to straight welds).</summary>
        public static FamilyInstance WeldRing(Document doc, Element host, XYZ centre, XYZ n, XYZ startDir, double sweepRad, double rMm, int legMm, bool site)
        {
            var sym = WeldRingFamily.Type(doc, 2 * rMm, site);
            if (sym == null) return null;
            var x = (startDir - n * startDir.DotProduct(n)).Normalize();
            var p = centre + x * Core.U.Ft(rMm + WeldRingFamily.OriginOut);
            var face = GeoUtil.FaceAt(host, n, p, Core.U.Ft(2)) ?? throw new OokException($"Host face for weld not found on element {Ids.Value(host.Id)}.");
            var loc = p - n * (p - face.Origin).DotProduct(n);
            var fi = doc.Create.NewFamilyInstance(face.Ref, loc, x, sym);
            fi.LookupParameter("Leg")?.Set(legMm);
            WeldName(fi, false, site);
            fi.LookupParameter("Angle")?.Set(Math.Min(2 * Math.PI, sweepRad));
            fi.LookupParameter("Length")?.Set(Core.U.Ft(rMm * Math.Min(2 * Math.PI, sweepRad)));
            return Placed(fi, loc);
        }

        /// <summary>Full penetration butt weld between the edge face of host (outward normal n) and a plate gMm away from it: a flat seam
        /// over the plate thickness tMm, from start (on the edge, at one plate face) along dir for lengthMm; side: from that plate face to
        /// the other one. Null when the family for this size is not loaded (see WeldButtFamily).</summary>
        public static FamilyInstance WeldButt(Document doc, Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double lengthMm, double gMm, double tMm, bool site, bool wedge = false)
        {
            var sym = WeldButtFamily.Type(doc, gMm, tMm, site, wedge);
            if (sym == null) return null;
            var mid = start + dir * Core.U.Ft(lengthMm / 2) + side * Core.U.Ft(tMm / 2);
            var face = GeoUtil.FaceAt(host, n, mid, Core.U.Ft(2)) ?? throw new OokException($"Host face for weld not found on element {Ids.Value(host.Id)}.");
            var x = dir; var s0 = start;
            if (n.CrossProduct(x).DotProduct(side) < 0) { x = -dir; s0 = start + dir * Core.U.Ft(lengthMm); }
            var loc = s0 - n * (s0 - face.Origin).DotProduct(n);
            var fi = doc.Create.NewFamilyInstance(face.Ref, loc, x, sym);
            WeldName(fi, true, site);
            fi.LookupParameter("Length")?.Set(Core.U.Ft(lengthMm));
            return Placed(fi, loc);
        }

        /// <summary>Weld symbols on drawings.</summary>
        internal const string WeldStandard = "EN ISO 2553";
        /// <summary>Names that builds up to v118 wrote in the language of the user. Schedules are in English (Pavel 2026-12-23), so these are replaced; other
        /// texts are the user's own and stay.</summary>
        static readonly Dictionary<string, string> OldWeldNames = new Dictionary<string, string>
        {
            ["Угловой шов, заводской"] = "Fillet weld, shop", ["Угловой шов, монтажный"] = "Fillet weld, site", ["Стыковой шов, заводской"] = "Butt weld, shop", ["Стыковой шов, монтажный"] = "Butt weld, site",
            ["Kehlnaht, Werkstatt"] = "Fillet weld, shop", ["Kehlnaht, Baustelle"] = "Fillet weld, site", ["Stumpfnaht, Werkstatt"] = "Butt weld, shop", ["Stumpfnaht, Baustelle"] = "Butt weld, site",
            ["Soudure d'angle, atelier"] = "Fillet weld, shop", ["Soudure d'angle, chantier"] = "Fillet weld, site", ["Soudure bout à bout, atelier"] = "Butt weld, shop", ["Soudure bout à bout, chantier"] = "Butt weld, site",
            ["Spoina pachwinowa, warsztatowa"] = "Fillet weld, shop", ["Spoina pachwinowa, montażowa"] = "Fillet weld, site", ["Spoina czołowa, warsztatowa"] = "Butt weld, shop", ["Spoina czołowa, montażowa"] = "Butt weld, site",
        };

        /// <summary>Fills the standard and the name of a weld type where they are empty. A new type takes over the standard that the user typed for the others.</summary>
        internal static void WeldName(FamilyInstance fi, bool butt, bool site)
        {
            bool Empty(Guid g, out Parameter p) { p = fi.Symbol.get_Parameter(g) ?? fi.get_Parameter(g); return p != null && !p.IsReadOnly && string.IsNullOrEmpty(p.AsString()); }
            if (Empty(ShopParams.WeldStandardGuid, out var std))
                std.Set(new FilteredElementCollector(fi.Document).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_StructConnections).Cast<FamilySymbol>()
                    .Where(s => s.FamilyName == FamilyService.WeldName || WeldButtFamily.IsButt(s.FamilyName)).Select(s => s.get_Parameter(ShopParams.WeldStandardGuid)?.AsString()).FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? WeldStandard);
            if (Empty(ShopParams.WeldNameGuid, out var name)) name.Set(butt ? (site ? "Butt weld, site" : "Butt weld, shop") : site ? "Fillet weld, site" : "Fillet weld, shop");
            else if (name != null && !name.IsReadOnly && OldWeldNames.TryGetValue(name.AsString(), out var english)) name.Set(english);
        }

        /// <summary>Fillet weld on a host face (outward normal n), running from start along dir for lengthMm,
        /// triangle on the side 'side' (unit vector in the face plane, perpendicular to dir).</summary>
        public static FamilyInstance Weld(Document doc, Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double lengthMm, int legMm, bool site)
        {
            var sym = WeldFamily.Type(doc, site);
            var mid = start + dir * Core.U.Ft(lengthMm / 2);
            var face = GeoUtil.FaceAt(host, n, mid, Core.U.Ft(2)) ?? throw new OokException($"Host face for weld not found on element {Ids.Value(host.Id)}.");
            // family local Y = Z x X = n x dir; choose dir sign so that Y points to 'side'
            var x = dir; var s0 = start;
            if (n.CrossProduct(x).DotProduct(side) < 0) { x = -dir; s0 = start + dir * Core.U.Ft(lengthMm); }
            var loc = s0 - n * (s0 - face.Origin).DotProduct(n);
            var fi = doc.Create.NewFamilyInstance(face.Ref, loc, x, sym);
            WeldName(fi, false, site);
            fi.LookupParameter("Length")?.Set(Core.U.Ft(lengthMm));
            fi.LookupParameter("Leg")?.Set(legMm);
            return Placed(fi, loc);
        }
    }
}
