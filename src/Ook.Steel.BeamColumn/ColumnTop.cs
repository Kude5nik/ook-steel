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
            if (!e.H.TryGetValue(k, out var h)) e.H[k] = h = Height(c.Column, up, origin) + (!c.Over && up.DotProduct(c.Up) > 0 ? CutBack(c) : 0);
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
            double real = Height(col, c.Up, c.ColAxisPt), drawn = U.Mm((ln.GetEndPoint(end) - c.ColAxisPt).DotProduct(c.Up) + ext.AsDouble());
            if (drawn - real < 1) return 0;
            double k = c.O.DotProduct(c.Oh);
            var over = c.EndPt + c.O * ((c.ColAxisPt - c.EndPt).DotProduct(c.Oh) / k); // the beam line at the column axis
            return U.Mm((over - c.ColAxisPt).DotProduct(c.Up)) + c.yTop / k > real + 1 ? drawn - real : 0;
        }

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
            double cut = CutBack(c); if (cut <= 0) return false;
            double was = Height(col, c.Up, c.ColAxisPt);
            StructuralFramingUtils.DisallowJoinAtEnd(col, end); doc.Regenerate();
            rec.State[Freed] = end.ToString(); _stamp++;
            double back = Height(col, c.Up, c.ColAxisPt) - was;
            Log.Write($"Column {Ids.Value(col.Id)}: Revit had cut {U.F(cut)} mm off its top, {U.F(back)} mm came back");
            if (back < cut - 5) throw new OokException($"Revit did not bring the column top back to where it was drawn ({U.F(cut - back)} mm short).");
            Flow.Warnings.Add($"Column {Ids.Value(col.Id)}: Revit had cut its top back by {U.F(Math.Round(cut))} mm, now it has the length it was drawn with. Connect the other beams at this top too");
            return true;
        }

        /// <summary>Gives the join at the upper column end back, unless another connection still needs it off.</summary>
        public static void Release(Document doc, ConnectionRecord rec)
        {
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
        public static double Height(Element col, XYZ up, XYZ origin)
        {
            double h = double.MinValue;
            foreach (var so in GeoUtil.Solids(col)) foreach (Edge e in so.Edges) foreach (var q in e.Tessellate()) h = Math.Max(h, (q - origin).DotProduct(up));
            if (h == double.MinValue) throw new OokException("Column geometry not found.");
            return U.Mm(h);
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
            foreach (var k in rec.State.Keys.Where(k => k.StartsWith("col.")).ToList()) rec.State.Remove(k); // the next build stores it again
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
            SetTop(doc, c, hi + 20, rec);
            _stamp++;
            if (planes.All(x => Place.CutByPlane(doc, c.Column, x.p, x.n, x.dir, x.half))) return;
            // the cutters that did work must go too before the square cut
            SetTop(doc, c, lo, rec);
            Flow.Warnings.Add("Revit could not cut the column top to the slope: it is cut square below the cap plate, cut it by hand.");
        }
    }
}
