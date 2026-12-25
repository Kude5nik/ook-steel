using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>The top end of a column under a cap plate: shortened (or lengthened along its axis, at most Pairs.ReachMm, Pavel
    /// 2026-12-22) and cut to the slope of the plate. The column never moves. The original state is kept in the record.</summary>
    internal static class ColumnTop
    {
        const string Mode = "col.mode";

        // The checks ask for the column ends on every change in the window: kept per analysed joint until the plugin moves a column end.
        class Ends { public bool? Plate; public int Stamp; public readonly Dictionary<string, double> H = new Dictionary<string, double>(); }
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BeamColumnCtx, Ends> _ends = new System.Runtime.CompilerServices.ConditionalWeakTable<BeamColumnCtx, Ends>();
        static int _stamp;
        /// <summary>Height for an analysed joint, read from the geometry once. A column drawn as a beam that Revit has cut back at its top (end
        /// join with the beam of this joint) counts with the length it was drawn with: Free brings it back before the build.</summary>
        public static double Height(BeamColumnCtx c, XYZ up, XYZ origin)
        {
            var e = _ends.GetOrCreateValue(c);
            if (e.Stamp != _stamp) { e.H.Clear(); e.Stamp = _stamp; }
            string k = $"{up.X:F6} {up.Y:F6} {up.Z:F6} {origin.DotProduct(up):F6}";
            if (!e.H.TryGetValue(k, out var h)) 
            {
                double cut = !c.Over && up.DotProduct(c.Up) > 0 ? CutBack(c) : 0;
                e.H[k] = h = cut > 0 ? EndLow(c.Column, up, origin) + cut : Height(c.Column, up, origin);
            }
            return h;
        }

        static int TopEnd(Line ln, XYZ up) => (ln.GetEndPoint(1) - ln.GetEndPoint(0)).DotProduct(up) > 0 ? 1 : 0;

        /// <summary>How much Revit has cut off the column top (mm): the column is a framing member, its upper end is joined, the steel ends below
        /// the end it was drawn to, and the beam of this joint stands there. A beam lower down does not matter: 0.</summary>
        public static double CutBack(BeamColumnCtx c)
        {
            if (!(c.Column is FamilyInstance col) || !Pairs.IsVerticalFraming(col) || !(col.Location is LocationCurve lc) || !(lc.Curve is Line ln) || c.Oh == null || c.V == null) return 0;
            int end = TopEnd(ln, c.Up); var ext = Ext(col, end);
            if (ext == null || !StructuralFramingUtils.IsJoinAllowedAtEnd(col, end)) return 0;
            double real = EndLow(col, c.Up, c.ColAxisPt), drawn = U.Mm((ln.GetEndPoint(end) - c.ColAxisPt).DotProduct(c.Up) + ext.AsDouble());
            if (drawn - real < 1) return 0;
            double k = c.O.DotProduct(c.Oh);
            var over = c.EndPt + c.O * ((c.ColAxisPt - c.EndPt).DotProduct(c.Oh) / k); // the beam line at the column axis
            return U.Mm((over - c.ColAxisPt).DotProduct(c.Up)) + c.yTop / k > real + 1 ? drawn - real : 0;
        }

        /// <summary>Revit has cut the column (drawn as a beam) back so far that its steel ends below the underside of this beam.</summary>
        public static bool EndsUnder(BeamColumnCtx c) =>
            CutBack(c) > 0 && EndLow(c.Column, c.Up, c.ColAxisPt) < U.Mm((c.Pc - c.ColAxisPt).DotProduct(c.Up)) + c.yBot / Math.Cos(c.SlopeDeg * Math.PI / 180) + 1;

        const string Freed = "colfree.end";
        /// <summary>The upper column end is held free by another connection.</summary>
        static bool HeldFree(Document doc, ElementId col, string but) =>
            ConnectionStore.All(doc).Any(r => r.Id != but && r.Members.Count > 0 && r.Members[0] == col && (r.State.ContainsKey(Freed) || r.State.B("col.join")));

        /// <summary>Before a joint is built: the join at the upper column end is switched off, so that the column gets back the length it was drawn
        /// with (Pavel 2026-12-23: Revit trims columns drawn as beams, the user decides whether the beam lies on top or frames in from the side).
        /// Cap plate joints set the column end themselves (SetTop). True: the column changed, the joint has to be analysed again.</summary>
        public static bool Free(Document doc, BeamColumnCtx c, ConnectionRecord rec)
        {
            if (!(c.Column is FamilyInstance col) || !Pairs.IsVerticalFraming(col) || rec.State.ContainsKey(Freed)) return false;
            int end = TopEnd((Line)((LocationCurve)col.Location).Curve, c.Up);
            if (!StructuralFramingUtils.IsJoinAllowedAtEnd(col, end))
            {
                if (HeldFree(doc, col.Id, rec.Id)) rec.State[Freed] = end.ToString(); // the last of them gives the join back
                return false;
            }
            double cut = CutBack(c); if (cut <= 0) return Hold(c, col, end, rec);
            double was = EndLow(col, c.Up, c.ColAxisPt);
            StructuralFramingUtils.DisallowJoinAtEnd(col, end); doc.Regenerate();
            rec.State[Freed] = end.ToString(); _stamp++;
            double back = EndLow(col, c.Up, c.ColAxisPt) - was;
            Log.Write($"Column {Ids.Value(col.Id)}: Revit had cut {U.F(cut)} mm off its top, {U.F(back)} mm came back");
            if (back < cut - 5) throw new OokException($"Revit did not bring the column top back to where it was drawn ({U.F(cut - back)} mm short).");
            Flow.Warnings.Add($"Column {Ids.Value(col.Id)}: Revit had cut its top back by {U.F(Math.Round(cut))} mm, now it has the length it was drawn with. Connect the other beams at this top too");
            return true;
        }

        /// <summary>Not cut now, but the column ends at this beam: Revit may cut it as soon as the beam gets shorter (seen 2026-12-24 at a rebuilt R1 and R5,
        /// beam sloped by 4.8°: 503 mm came off and the welds hung in the air). The join is switched off before that. True: the column end moved.</summary>
        static bool Hold(BeamColumnCtx c, FamilyInstance col, int end, ConnectionRecord rec)
        {
            if (c.Over || c.Oh == null || c.V == null || Ext(col, end) == null || !(col.Location is LocationCurve lc) || !(lc.Curve is Line ln)) return false;
            double drawn = U.Mm((ln.GetEndPoint(end) - c.ColAxisPt).DotProduct(c.Up)) + U.Mm(Ext(col, end).AsDouble()), beam = U.Mm((c.EndPt - c.ColAxisPt).DotProduct(c.Up)) + c.yTop;
            if (Math.Abs(drawn - beam) > 2 * c.hb) return false;
            double was = EndLow(col, c.Up, c.ColAxisPt); StructuralFramingUtils.DisallowJoinAtEnd(col, end); col.Document.Regenerate();
            rec.State[Freed] = end.ToString(); _stamp++;
            return Math.Abs(EndLow(col, c.Up, c.ColAxisPt) - was) > 0.1;
        }

        // ---------------- a column that ends too low for a side joint ----------------
        /// <summary>State: this connection has lengthened the column so that its parts have steel behind them; value: the top before, mm.</summary>
        const string Reach = "col.reach";

        /// <summary>Another column stands on the point 'top' of this one.</summary>
        public static bool Stands(Document doc, Element col, XYZ up, XYZ top, double r)
        {
            var d = new XYZ(r, r, U.Ft(100)); var box = new BoundingBoxIntersectsFilter(new Outline(top - d, top + d));
            return new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming }.Any(cat => new FilteredElementCollector(doc).OfCategory(cat)
                .WhereElementIsNotElementType().WherePasses(box).Any(e => e.Id != col.Id && (cat == BuiltInCategory.OST_StructuralColumns || Pairs.IsVerticalFraming(e)) && Height(e, up, top) > 100));
        }

        /// <summary>The column's top and the highest point of the given parts that stand at the column (plates, angles, welds; not bolts), mm along
        /// the column axis from the model origin.</summary>
        static (double top, double need, XYZ up) Tops(Document doc, Element col, IEnumerable<ElementId> parts)
        {
            var fi = (FamilyInstance)col; var tr = fi.GetTransform();
            var up = fi.Location is LocationCurve lc && lc.Curve is Line ln ? ln.Direction : XYZ.BasisZ; if (up.Z < 0) up = -up;
            var x = new[] { tr.BasisX, tr.BasisY, tr.BasisZ }.OrderBy(b => Math.Abs(b.Normalize().DotProduct(up))).First(); x = (x - up * x.DotProduct(up)).Normalize(); var y = up.CrossProduct(x);
            double[] lo = { double.MaxValue, double.MaxValue }, hi = { double.MinValue, double.MinValue }; double top = double.MinValue, need = double.MinValue, near = U.Ft(45);
            IEnumerable<XYZ> Points(Element e) => GeoUtil.Solids(e).SelectMany(s => s.Edges.Cast<Edge>()).SelectMany(e2 => e2.Tessellate());
            foreach (var q in Points(col))
            {
                double a = q.DotProduct(x), b = q.DotProduct(y); top = Math.Max(top, q.DotProduct(up));
                lo[0] = Math.Min(lo[0], a); hi[0] = Math.Max(hi[0], a); lo[1] = Math.Min(lo[1], b); hi[1] = Math.Max(hi[1], b);
            }
            foreach (var e in parts.Select(doc.GetElement).Where(e => e != null && !(e is FamilyInstance b && Core.Families.FamilyService.BoltNames.Contains(b.Symbol.FamilyName)) && !Core.Families.CutterFamily.Is(e)))
                foreach (var q in Points(e))
                {
                    double a = q.DotProduct(x), w = q.DotProduct(y);
                    if (a > lo[0] - near && a < hi[0] + near && w > lo[1] - near && w < hi[1] + near) need = Math.Max(need, q.DotProduct(up));
                }
            return (U.Mm(top), need == double.MinValue ? double.MinValue : U.Mm(need), up);
        }

        /// <summary>After a side joint is built: stiffeners, end plates or angles stand above the column top (the column was drawn to the top of the
        /// beam). By how much the column has to be lengthened along its axis (mm, at most Pairs.ReachMm); 0: nothing to do, or a warning.</summary>
        public static double Short(Document doc, BeamColumnCtx c, ConnectionRecord rec)
        {
            if (c.Over || rec.State.ContainsKey(Mode)) return 0;           // cap plates set the column top themselves
            var (top, need, up) = Tops(doc, c.Column, rec.Parts);
            if (need < top + 0.5) return 0;
            double more = U.Ceil5(need - top + 5);
            var at = c.ColAxisPt + up * (U.Ft(top) - c.ColAxisPt.DotProduct(up));
            string why = Fixed(c.Column) ?? (more > Pairs.ReachMm ? $"more than {U.F(Pairs.ReachMm)} mm"
                : Stands(doc, c.Column, up, at, U.Ft(100)) ? "another column stands on it: put the joint of the two columns above the beam"
                : Holder(doc, rec, c.Column.Id) is ConnectionRecord h && !h.State.ContainsKey(Reach) ? "another connection already has a cap plate on it" : null);
            if (why == null) return more;
            Flow.Warnings.Add($"Parts of this connection stand up to {U.F(Math.Round(need - top))} mm above the column top. The column was not lengthened: {why}");
            return 0;
        }

        /// <summary>The other connection that has set the top of this column.</summary>
        static ConnectionRecord Holder(Document doc, ConnectionRecord rec, ElementId col) =>
            ConnectionStore.All(doc).FirstOrDefault(r => r.Id != rec.Id && r.State.ContainsKey(Mode) && r.Members.Count > 0 && r.Members[0] == col);

        static void Hand(ConnectionRecord from, ConnectionRecord to)
        {
            foreach (var k in from.State.Keys.Where(k => k.StartsWith("col.", StringComparison.Ordinal)).ToList()) { to.State[k] = from.State[k]; from.State.Remove(k); }
        }

        /// <summary>This connection has only lengthened the column for its parts: Release gives the length back.</summary>
        public static bool Lengthened(ConnectionRecord rec) => rec.State.ContainsKey(Reach);

        public static void Lengthen(Document doc, BeamColumnCtx c, ConnectionRecord rec, double more)
        {
            // a neighbour has lengthened it already, not enough for this one: the original state moves here
            if (Holder(doc, rec, c.Column.Id) is ConnectionRecord h) { Hand(h, rec); ConnectionStore.UpdateState(doc, h); }
            if (!rec.State.ContainsKey(Reach)) rec.State.Set(Reach, Tops(doc, c.Column, new ElementId[0]).top);
            SetTop(doc, c, Height(c.Column, c.Up, c.ColAxisPt) + more, rec); _stamp++;
            Flow.Warnings.Add($"Column {Ids.Value(c.Column.Id)} lengthened along its axis by {U.F(more)} mm: it ended lower than the parts of this connection");
        }

        /// <summary>The connection goes: the column gets its length back, or a neighbour that needs the length keeps it.</summary>
        static void GiveBack(Document doc, ConnectionRecord rec)
        {
            if (!rec.State.ContainsKey(Reach) || rec.Members.Count < 1 || !(doc.GetElement(rec.Members[0]) is FamilyInstance col)) return;
            double before = rec.State.D(Reach);
            var next = ConnectionStore.All(doc).FirstOrDefault(r => r.Id != rec.Id && r.Members.Count > 0 && r.Members[0] == col.Id && !r.State.ContainsKey(Mode) && Tops(doc, col, r.Parts).need > before + 0.5);
            if (next != null) { Hand(rec, next); ConnectionStore.UpdateState(doc, next); _stamp++; }
            else Restore(doc, rec);
        }

        /// <summary>Gives the join at the upper column end back, unless another connection still needs it off.</summary>
        public static void Release(Document doc, ConnectionRecord rec)
        {
            GiveBack(doc, rec);
            if (!rec.State.TryGetValue(Freed, out _) || rec.Members.Count < 1) return;
            int end = rec.State.I(Freed); rec.State.Remove(Freed); _stamp++;
            if (doc.GetElement(rec.Members[0]) is FamilyInstance col && !StructuralFramingUtils.IsJoinAllowedAtEnd(col, end) && !HeldFree(doc, col.Id, rec.Id))
            { StructuralFramingUtils.AllowJoinAtEnd(col, end); doc.Regenerate(); }
        }

        /// <summary>The column family brings its own plate at the top.</summary>
        public static bool OwnPlate(BeamColumnCtx c)
        {
            var e = _ends.GetOrCreateValue(c);
            if (e.Plate == null)
            {
                double top = Height(c.Column, c.Up, c.ColAxisPt);
                e.Plate = GeoUtil.PlateEdges(c.Column, c.Up).Any(f => U.Mm((f.Origin - c.ColAxisPt).DotProduct(c.Up)) > top - 100);
            }
            return e.Plate.Value;
        }

        /// <summary>Highest point of the column along its axis, mm from the given point.</summary>
        public static double Height(Element col, XYZ up, XYZ origin) => Measure.Of(col, "height " + Measure.Key(up) + " " + Measure.Key(origin), () => HeightNow(col, up, origin));
        static double HeightNow(Element col, XYZ up, XYZ origin)
        {
            double h = double.MinValue;
            foreach (var so in GeoUtil.Solids(col)) foreach (Edge e in so.Edges) foreach (var q in e.Tessellate()) h = Math.Max(h, (q - origin).DotProduct(up));
            if (h == double.MinValue) throw new OokException("Column geometry not found.");
            return U.Mm(h);
        }

        /// <summary>Lowest point of the column's upper end: like Height when it is cut square, lower when Revit has mitred it with the beam.</summary>
        static double EndLow(Element col, XYZ up, XYZ origin)
        {
            double top = Height(col, up, origin), low = top;
            foreach (var so in GeoUtil.Solids(col)) foreach (var f in so.Faces.OfType<PlanarFace>().Where(f => f.FaceNormal.DotProduct(up) > 0.3))
            {
                var h = Native.Keep(f.Triangulate())?.Vertices.Select(q => U.Mm((q - origin).DotProduct(up))).ToList();
                if (h != null && h.Count > 0 && h.Max() > top - 1) low = Math.Min(low, h.Min());
            }
            return low;
        }

        /// <summary>Reason why the column top cannot be set by the plugin, or null.</summary>
        public static string Fixed(Element col) =>
            !(col is FamilyInstance) ? "The column is not a family instance."
            : col.get_Parameter(BuiltInParameter.COLUMN_TOP_ATTACHED_PARAM)?.AsInteger() == 1 ? "The column top is attached to another element (Attach Top/Base): detach it first." : null;

        /// <summary>Another connection has already set the top of this column.</summary>
        public static bool Taken(Document doc, Element col, Element beam) =>
            ConnectionStore.All(doc).Any(r => r.State.ContainsKey(Mode) && r.Members.Count > 0 && r.Members[0] == col.Id && !r.Members.Contains(beam.Id));

        static Parameter Ext(FamilyInstance fi, int end) => fi.get_Parameter(end == 0 ? BuiltInParameter.START_EXTENSION : BuiltInParameter.END_EXTENSION);

        /// <summary>Puts the column top at 'target' (mm from origin along the axis) and measures the result.</summary>
        public static void SetTop(Document doc, BeamColumnCtx c, double target, ConnectionRecord rec)
        {
            _stamp++;
            var col = (FamilyInstance)c.Column;
            var why = Fixed(col); if (why != null) throw new OokException(why);
            foreach (var r in ConnectionStore.All(doc))
                if (r.Id != rec.Id && r.State.ContainsKey(Mode) && r.Members.Count > 0 && r.Members[0] == col.Id)
                    throw new OokException("Another connection already has a cap plate on this column.");
            double delta = U.Ft(target - Height(col, c.Up, c.ColAxisPt));
            if (col.Location is LocationCurve lc && lc.Curve is Line ln)
            {
                // slanted column or a vertical beam used as a column: the upper end moves along the axis
                int end = TopEnd(ln, c.Up);
                bool framing = col.StructuralType != StructuralType.Column && Ext(col, end) != null;
                if (!rec.State.ContainsKey(Mode))
                {
                    var q = ln.GetEndPoint(end);
                    rec.State["col.end"] = end.ToString(); rec.State.Set("col.x", q.X); rec.State.Set("col.y", q.Y); rec.State.Set("col.z", q.Z);
                    if (framing) { rec.State.Set("col.join", StructuralFramingUtils.IsJoinAllowedAtEnd(col, end) || HeldFree(doc, col.Id, rec.Id)); rec.State.Set("col.ext", Ext(col, end).AsDouble()); }
                }
                if (framing && StructuralFramingUtils.IsJoinAllowedAtEnd(col, end))
                {
                    StructuralFramingUtils.DisallowJoinAtEnd(col, end); doc.Regenerate();
                    delta = U.Ft(target - Height(col, c.Up, c.ColAxisPt));
                }
                var ext = framing ? Ext(col, end) : null;
                if (ext != null && !ext.IsReadOnly) { ext.Set(ext.AsDouble() + delta); rec.State[Mode] = "ext"; }
                else
                {
                    var a = ln.GetEndPoint(0); var b = ln.GetEndPoint(1);
                    lc.Curve = end == 0 ? Line.CreateBound(a + c.Up * delta, b) : Line.CreateBound(a, b + c.Up * delta);
                    rec.State[Mode] = "curve";
                }
            }
            else
            {
                var off = col.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM);
                if (off == null || off.IsReadOnly) throw new OokException("The top offset of the column cannot be changed.");
                if (!rec.State.ContainsKey(Mode)) rec.State.Set("col.off", off.AsDouble());
                rec.State[Mode] = "offset";
                off.Set(off.AsDouble() + delta);
            }
            doc.Regenerate();
            double got = Height(col, c.Up, c.ColAxisPt);
            Log.Write($"Column {Ids.Value(col.Id)} top moved {U.F(U.Mm(delta))} mm ({rec.State[Mode]}), now {U.F(got)}, wanted {U.F(target)}");
            if (Math.Abs(got - target) > 0.5) throw new OokException($"Revit did not set the column top ({U.F(got - target)} mm off).");
        }

        public static void Restore(Document doc, ConnectionRecord rec)
        {
            if (!rec.State.TryGetValue(Mode, out var mode) || rec.Members.Count < 1 || !(doc.GetElement(rec.Members[0]) is FamilyInstance col)) return;
            _stamp++;
            int end = rec.State.I("col.end");
            if (mode == "offset") col.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM)?.Set(rec.State.D("col.off"));
            else if (mode == "ext") { var p = Ext(col, end); if (p != null && !p.IsReadOnly) p.Set(rec.State.D("col.ext")); }
            else if (col.Location is LocationCurve lc)
            {
                var q = new XYZ(rec.State.D("col.x"), rec.State.D("col.y"), rec.State.D("col.z"));
                lc.Curve = end == 0 ? Line.CreateBound(q, lc.Curve.GetEndPoint(1)) : Line.CreateBound(lc.Curve.GetEndPoint(0), q);
            }
            if (rec.State.B("col.join") && !StructuralFramingUtils.IsJoinAllowedAtEnd(col, end) && !HeldFree(doc, col.Id, rec.Id)) StructuralFramingUtils.AllowJoinAtEnd(col, end);
            foreach (var k in rec.State.Keys.Where(k => k.StartsWith("col.", StringComparison.Ordinal)).ToList()) rec.State.Remove(k); // the next build stores it again
            doc.Regenerate();
        }

        /// <summary>Column top to the underside of the cap plates. lo / hi: lowest and highest point of the undersides over the column (mm from
        /// the axis point); planes: the undersides (point, up normal, direction from the column axis out, only on that side). One level: only the
        /// top is set. Sloped: the column is first run past the plates, then cut by the planes; if Revit refuses, it stops square at lo.</summary>
        public static void Fit(Document doc, BeamColumnCtx c, double lo, double hi, IList<(XYZ p, XYZ n, XYZ dir, bool half)> planes, ConnectionRecord rec)
        {
            double was = Height(c.Column, c.Up, c.ColAxisPt);
            if (hi - was > 5) Flow.Warnings.Add($"Column {Ids.Value(c.Column.Id)} lengthened along its axis to reach the cap plate: {U.F(hi - was)} mm");
            if (hi - lo < 0.02) { SetTop(doc, c, hi, rec); return; }
            // Revit refuses a cut whose sharp end falls in the fillet of a flange (seen at 5° with tapered flanges); another length moves that end
            foreach (double past in new[] { 20.0, 45, 10 })
            {
                int cutters = Place.WorkPlanes.Count;
                SetTop(doc, c, hi + past, rec);
                _stamp++;
                if (planes.All(x => Place.CutByPlane(doc, c.Column, x.p, x.n, x.dir, x.half))) return;
                Place.DropCutters(doc, cutters);   // those that did work must go too
            }
            SetTop(doc, c, lo, rec);
            Flow.Warnings.Add("Revit could not cut the column top to the slope: it is cut square below the cap plate, cut it by hand.");
        }
    }
}
