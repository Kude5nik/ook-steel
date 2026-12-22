using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core.UI;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Families;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Weld symbols in plans, sections and elevations: ticks for shop welds, crosses for site welds, drawn as detail lines
    /// (line style "OOK Weld Symbols") along every OOK_Weld that lies in the view plane. Spacing and size are fixed on paper,
    /// so they follow the view scale like a hatch. "Update Welds" (or any connection build) clears and redraws them in the view.
    /// </summary>
    public static class WeldSymbols
    {
        public const string StyleName = "OOK Weld Symbols";
        const double StepPaper = 2.0, TickPaper = 2.0, CrossPaper = 1.4; // mm on paper

        public static bool Supports(View v) =>
            v != null && !v.IsTemplate && (v.ViewType == ViewType.FloorPlan || v.ViewType == ViewType.CeilingPlan || v.ViewType == ViewType.EngineeringPlan
            || v.ViewType == ViewType.Section || v.ViewType == ViewType.Elevation || v.ViewType == ViewType.Detail);

        static GraphicsStyle Style(Document doc)
        {
            var lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
            Category sub = null;
            foreach (Category c in lines.SubCategories) if (c.Name == StyleName) { sub = c; break; }
            if (sub == null)
            {
                sub = doc.Settings.Categories.NewSubcategory(lines, StyleName);
                sub.LineColor = new Color(0, 0, 0);
                sub.SetLineWeight(1, GraphicsStyleType.Projection);
            }
            return sub.GetGraphicsStyle(GraphicsStyleType.Projection);
        }

        /// <summary>Removes and redraws the symbols in one view. Must run inside a transaction. Returns the number of welds drawn.</summary>
        public static int Update(Document doc, View v, List<string> errors = null)
        {
            if (!Supports(v)) return 0;
            var style = Style(doc);
            var old = new FilteredElementCollector(doc, v.Id).OfClass(typeof(CurveElement)).Cast<CurveElement>()
                .Where(ce => ce.LineStyle != null && ce.LineStyle.Id == style.Id).Select(ce => ce.Id).ToList();
            if (old.Count > 0) doc.Delete(old);

            var welds = new FilteredElementCollector(doc, v.Id).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                .Where(fi => fi.Symbol?.Family?.Name == FamilyService.WeldName || WeldRingFamily.IsRing(fi.Symbol?.Family?.Name) || WeldButtFamily.IsButt(fi.Symbol?.Family?.Name)).ToList();
            var vd = v.ViewDirection.Normalize();
            var org = v.Origin;
            if (v is ViewPlan vp && vp.GenLevel != null) org = new XYZ(0, 0, vp.GenLevel.Elevation);
            var plane = Plane.CreateByNormalAndOrigin(vd, org);
            double s = v.Scale;
            int drawn = 0;
            foreach (var w in welds)
            {
                try { if (Draw(doc, v, w, vd, plane, s, style)) drawn++; }
                catch (Exception ex) { Log.Write($"Weld symbols: weld {Ids.Value(w.Id)}: {ex.Message}"); errors?.Add($"weld {Ids.Value(w.Id)} in view '{v.Name}': {ex.Message}"); }
            }
            return drawn;
        }

        static XYZ Project(Plane pl, XYZ p) => p - pl.Normal * (p - pl.Origin).DotProduct(pl.Normal);

        static bool Draw(Document doc, View v, FamilyInstance w, XYZ vd, Plane pl, double scale, GraphicsStyle style)
        {
            if (WeldRingFamily.IsRing(w.Symbol?.Family?.Name)) return DrawRing(doc, v, w, vd, pl, scale, style);
            var t = w.GetTransform();
            var x = t.BasisX.Normalize();
            if (Math.Abs(x.DotProduct(vd)) > 0.05) return false;        // weld not lying in the view plane: seen end-on
            double len = w.LookupParameter("Length")?.AsDouble() ?? 0;
            if (len < U.Ft(5)) return false;
            int leg = w.LookupParameter("Leg")?.AsInteger() ?? 6;
            bool site = (w.Symbol.LookupParameter("Site Weld")?.AsInteger() ?? 0) == 1 || w.Symbol.Name == "Site";

            // side of the weld body seen in the view: the triangle spans family +Y and +Z from the root line
            var across = vd.CrossProduct(x).Normalize();
            var body = t.BasisY.Normalize() + t.BasisZ.Normalize();
            if (body.DotProduct(across) < 0) across = -across;
            double bodyIn = Math.Abs(body.Normalize().DotProduct(across));
            if (bodyIn < 0.2) across = vd.CrossProduct(x).Normalize(); // weld body seen face-on: symbols on either side, keep one

            double step = U.Ft(StepPaper * scale), tick = U.Ft(TickPaper * scale), cr = U.Ft(CrossPaper * scale / 2);
            var root = Project(pl, t.Origin);
            var dir = Project(pl, t.Origin + x) - root; dir = dir.Normalize();
            var edge = root + across * U.Ft(leg * bodyIn);              // visible outer edge of the weld
            if (WeldButtFamily.IsButt(w.Symbol?.Family?.Name))
            {
                // flat seam: the symbols are centred on it
                var c0 = Project(pl, t.Origin + t.BasisY * ((w.Symbol.LookupParameter("Thickness")?.AsDouble() ?? 0) / 2) + t.BasisZ * ((w.Symbol.LookupParameter("Gap")?.AsDouble() ?? 0) / 2));
                edge = c0 - across * (site ? cr : tick / 2);
            }
            int n = Math.Max(1, (int)Math.Floor(len / step));
            double start = (len - (n - 1) * step) / 2;
            var curves = new List<Curve>();
            for (int i = 0; i < n; i++)
            {
                var p = edge + dir * (start + i * step);
                if (site)
                {
                    var c0 = p + across * cr;
                    curves.Add(Line.CreateBound(c0 - dir * cr - across * cr, c0 + dir * cr + across * cr));
                    curves.Add(Line.CreateBound(c0 - dir * cr + across * cr, c0 + dir * cr - across * cr));
                }
                else curves.Add(Line.CreateBound(p, p + across * tick));
            }
            foreach (var c in curves)
            {
                var dc = doc.Create.NewDetailCurve(v, c);
                dc.LineStyle = style;
            }
            return true;
        }

        /// <summary>Round weld (OOK_WeldRing): symbols along the arc at its outer edge, only where the ring lies in the view plane
        /// (plans); seen edge-on (sections) it is skipped like a straight weld seen end-on.</summary>
        static bool DrawRing(Document doc, View v, FamilyInstance w, XYZ vd, Plane pl, double scale, GraphicsStyle style)
        {
            var t = w.GetTransform();
            var z = t.BasisZ.Normalize(); var x = t.BasisX.Normalize(); var y = z.CrossProduct(x).Normalize();
            if (Math.Abs(z.DotProduct(vd)) < 0.95) return false;
            double ang = w.LookupParameter("Angle")?.AsDouble() ?? 0;
            double r = w.Symbol.LookupParameter("Radius")?.AsDouble() ?? 0;
            if (ang < 1e-3 || r <= 0) return false;
            int leg = w.LookupParameter("Leg")?.AsInteger() ?? 6;
            bool site = (w.Symbol.LookupParameter("Site Weld")?.AsInteger() ?? 0) == 1 || w.Symbol.Name == "Site";
            var c = Project(pl, t.Origin - x * (r + U.Ft(WeldRingFamily.OriginOut)));   // tube axis
            double ro = r + U.Ft(leg);                                     // outer edge of the weld seen in plan
            double step = U.Ft(StepPaper * scale), tick = U.Ft(TickPaper * scale), cr = U.Ft(CrossPaper * scale / 2);
            double len = ro * ang;
            int n = Math.Max(1, (int)Math.Floor(len / step));
            double start = (len - (n - 1) * step) / 2;
            foreach (var i in Enumerable.Range(0, n))
            {
                double f = (start + i * step) / ro;
                var rad = (x * Math.Cos(f) + y * Math.Sin(f)).Normalize();
                var tan = (y * Math.Cos(f) - x * Math.Sin(f)).Normalize();
                var p = c + rad * ro;
                var curves = new List<Curve>();
                if (site)
                {
                    var c0 = p + rad * cr;
                    curves.Add(Line.CreateBound(c0 - tan * cr - rad * cr, c0 + tan * cr + rad * cr));
                    curves.Add(Line.CreateBound(c0 - tan * cr + rad * cr, c0 + tan * cr - rad * cr));
                }
                else curves.Add(Line.CreateBound(p, p + rad * tick));
                foreach (var cv in curves) doc.Create.NewDetailCurve(v, cv).LineStyle = style;
            }
            return true;
        }

        /// <summary>Command: redraw weld symbols in the active view.</summary>
        public static Result Command(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; var v = doc.ActiveView;
            if (!Supports(v)) { Msg.Info(Lang.T("Weld symbols are drawn in plans, sections, elevations and detail views. Open one of them and run Update Welds again.")); return Result.Cancelled; }
            int n;
            using (var t = new Transaction(doc, "Ook: update weld symbols"))
            {
                t.Start(); n = Update(doc, v); t.Commit();
            }
            Log.Write($"Weld symbols: {n} weld(s) drawn in view '{v.Name}' 1:{v.Scale}");
            return Result.Succeeded;
        }
    }
}
