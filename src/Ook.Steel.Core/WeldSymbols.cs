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
    /// Weld symbols in plans, sections and elevations: ticks for shop welds, crosses for site welds, along every weld that lies in the view
    /// plane, starting on the joint line. Spacing and size are fixed on paper, so they follow the view scale. One weld = one element: the line
    /// based family WeldLineFamily, for round and very short welds (or without the family) a detail group. The body of a fillet weld that got
    /// a symbol is hidden in the view; end-on triangles and butt welds stay; welds covered by other parts get no symbol (Pavel 2026-12-23).
    /// The button "Welds" switches them on and off; a connection build redraws them.
    /// </summary>
    public static class WeldSymbols
    {
        public const string StyleName = "OOK Weld Symbols", GroupPrefix = "OOK Weld ";
        const double StepPaper = WeldLineFamily.Step, TickPaper = WeldLineFamily.Tick, CrossPaper = WeldLineFamily.Cross; // mm on paper

        public static bool Supports(View v) =>
            v != null && !v.IsTemplate && (v.ViewType == ViewType.FloorPlan || v.ViewType == ViewType.CeilingPlan || v.ViewType == ViewType.EngineeringPlan
            || v.ViewType == ViewType.Section || v.ViewType == ViewType.Elevation || v.ViewType == ViewType.Detail);

        /// <summary>Redraws one view in a transaction of its own; a failure is only logged. OUTSIDE a transaction.</summary>
        public static int Refresh(Document doc, View v)
        {
            if (!Supports(v)) return 0;
            try
            {
                if (IsOff(doc, v))
                {
                    // switched off with the button: welds built since then are hidden too
                    var fresh = AllWelds(doc, e => !e.IsHidden(v) && e.CanBeHidden(v));
                    if (fresh.Count > 0) using (var t = new Transaction(doc, "Ook: welds")) { SelfTest.Quiet(t); t.Start(); v.HideElements(fresh); t.Commit(); }
                    return 0;
                }
                WeldLineFamily.Ensure(doc, v.Scale);
                using (var t = new Transaction(doc, "Ook: weld symbols")) { SelfTest.Quiet(t); t.Start(); int n = Update(doc, v); return t.Commit() == TransactionStatus.Committed ? n : 0; }
            }
            catch (Exception ex) { Log.Write("Weld symbols: " + ex); return 0; }
        }

        static bool IsWeld(Element e) => e is FamilyInstance fi && fi.Symbol?.Family?.Name is string n && (n == FamilyService.WeldName || WeldRingFamily.IsRing(n) || WeldButtFamily.IsButt(n));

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

        /// <summary>Removes the symbols of the view, old and new kinds.</summary>
        static void Clear(Document doc, View v, GraphicsStyle style)
        {
            var groups = new FilteredElementCollector(doc, v.Id).OfClass(typeof(Group)).Cast<Group>().Where(g => g.GroupType != null && g.GroupType.Name.StartsWith(GroupPrefix, StringComparison.Ordinal)).ToList();
            foreach (var gt in groups.Select(g => g.GroupType.Id).Distinct().ToList())
            {
                var type = doc.GetElement(gt) as GroupType; if (type == null) continue;
                bool only = type.Groups.Cast<Group>().All(g => g.OwnerViewId == v.Id);      // a copy of the view may share the type
                doc.Delete(only ? new List<ElementId> { gt } : groups.Where(g => g.IsValidObject && g.GroupType.Id == gt).Select(g => g.Id).ToList());
            }
            var old = new FilteredElementCollector(doc, v.Id).OfClass(typeof(CurveElement)).Cast<CurveElement>()
                .Where(ce => ce.LineStyle != null && ce.LineStyle.Id == style.Id && ce.GroupId == ElementId.InvalidElementId).Select(ce => ce.Id)
                .Concat(new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_DetailComponents).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                    .Where(fi => WeldLineFamily.Is(fi.Symbol?.Family?.Name)).Select(fi => fi.Id)).ToList();
            if (old.Count > 0) doc.Delete(old);
        }

        /// <summary>Removes and redraws the symbols in one view. Must run inside a transaction (WeldLineFamily.Ensure before it).
        /// Returns the number of welds drawn.</summary>
        public static int Update(Document doc, View v, List<string> errors = null)
        {
            if (!Supports(v)) return 0;
            var style = Style(doc);
            Clear(doc, v, style);
            // bodies hidden last time are shown again first: the view collector does not return hidden elements
            var hidden = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).OfCategory(BuiltInCategory.OST_StructConnections)
                .Where(e => IsWeld(e) && e.IsHidden(v)).Select(e => e.Id).ToList();
            if (hidden.Count > 0) { v.UnhideElements(hidden); doc.Regenerate(); }

            var welds = new FilteredElementCollector(doc, v.Id).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(IsWeld).ToList();
            var vd = v.ViewDirection.Normalize();
            var org = v.Origin;
            if (v is ViewPlan vp && vp.GenLevel != null) org = new XYZ(0, 0, vp.GenLevel.Elevation);
            var plane = Plane.CreateByNormalAndOrigin(vd, org);
            var cover = welds.Count > 0 ? new Cover(doc, v, vd) : null;
            var hide = new List<ElementId>();
            int drawn = 0;
            foreach (var w in welds)
            {
                try
                {
                    if (!Draw(doc, v, w, vd, plane, v.Scale, style, cover)) continue;
                    drawn++;
                    if (!WeldButtFamily.IsButt(w.Symbol.Family.Name) && w.CanBeHidden(v)) hide.Add(w.Id);
                }
                catch (Exception ex) { Log.Write($"Weld symbols: weld {Ids.Value(w.Id)}: {ex.Message}"); errors?.Add($"weld {Ids.Value(w.Id)} in view '{v.Name}': {ex.Message}"); }
            }
            if (hide.Count > 0) v.HideElements(hide);
            return drawn;
        }

        /// <summary>What stands between a point and the viewer: solids of members, plates and angles shown in the view (bolts and welds are too
        /// small to matter), up to the cutting plane.</summary>
        class Cover
        {
            readonly XYZ _vd; readonly double _near; readonly Dictionary<ElementId, List<Solid>> _solids = new Dictionary<ElementId, List<Solid>>();
            readonly List<(Element e, XYZ min, XYZ max)> _boxes = new List<(Element, XYZ, XYZ)>();

            public Cover(Document doc, View v, XYZ vd)
            {
                _vd = vd; _near = double.MaxValue;
                if (v is ViewSection) _near = v.Origin.DotProduct(vd);
                else if (v is ViewPlan p)
                    try
                    {
                        var r = p.GetViewRange(); var lv = doc.GetElement(r.GetLevelId(PlanViewPlane.CutPlane)) as Level ?? p.GenLevel;
                        if (lv != null) _near = (lv.Elevation + r.GetOffset(PlanViewPlane.CutPlane)) * vd.Z;
                    }
                    catch (Exception ex) { Log.Write("Weld symbols: cut plane: " + ex.Message); }
                foreach (var bic in new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructConnections })
                    foreach (var e in new FilteredElementCollector(doc, v.Id).OfCategory(bic).WhereElementIsNotElementType())
                    {
                        if (IsWeld(e) || e is FamilyInstance fi && FamilyService.BoltNames.Contains(fi.Symbol?.FamilyName)) continue;
                        var bb = e.get_BoundingBox(null); if (bb != null) _boxes.Add((e, bb.Min, bb.Max));
                    }
            }

            public bool Covered(XYZ p)
            {
                double free = Math.Min(_near - p.DotProduct(_vd), 200);        // feet: far more than any member
                if (free < U.Ft(1)) return false;
                var q = p + _vd * free; var ray = Line.CreateBound(p, q);
                foreach (var (e, a, b) in _boxes)
                {
                    if (Math.Min(p.X, q.X) > b.X || Math.Max(p.X, q.X) < a.X || Math.Min(p.Y, q.Y) > b.Y || Math.Max(p.Y, q.Y) < a.Y || Math.Min(p.Z, q.Z) > b.Z || Math.Max(p.Z, q.Z) < a.Z) continue;
                    if (!_solids.TryGetValue(e.Id, out var ss)) _solids[e.Id] = ss = Geometry.GeoUtil.Solids(e);
                    foreach (var s in ss)
                        try { if (s.IntersectWithCurve(ray, new SolidCurveIntersectionOptions()).Any(c => c.Length > U.Ft(0.5))) return true; } catch { }
                }
                return false;
            }

            /// <summary>The part of a weld that is seen: first and last visible point as fractions of its length; null when less than a third is seen.</summary>
            public (double a, double b)? Seen(Func<double, XYZ> at)
            {
                const int N = 12; var vis = Enumerable.Range(0, N).Select(i => !Covered(at((i + 0.5) / N))).ToList();
                if (vis.Count(x => x) * 3 < N) return null;
                // the longest stretch, small gaps (a rib across the view) do not break it
                int bestA = -1, bestB = -1;
                for (int i = 0; i < N; i++)
                {
                    if (!vis[i]) continue;
                    int j = i; for (int k = i; k < N && k - j <= 2; k++) if (vis[k]) j = k;
                    if (bestA < 0 || j - i > bestB - bestA) { bestA = i; bestB = j; }
                }
                return ((double)bestA / N, (double)(bestB + 1) / N);
            }
        }

        /// <summary>Marks of one weld as one detail group; a single line is one element already. The lines are finished (Regenerate) before they
        /// are grouped: Revit otherwise finishes them afterwards and warns "A group has been changed outside group edit mode".</summary>
        static void AsGroup(Document doc, View v, List<Curve> curves, GraphicsStyle style, ElementId weld)
        {
            var ids = new List<ElementId>();
            foreach (var c in curves) { var dc = doc.Create.NewDetailCurve(v, c); dc.LineStyle = style; ids.Add(dc.Id); }
            if (ids.Count == 1) return;
            doc.Regenerate();
            var g = doc.Create.NewGroup(ids);
            try { g.GroupType.Name = $"{GroupPrefix}{Ids.Value(weld)} v{Ids.Value(v.Id)}"; }
            catch (Exception ex) { Log.Write("Weld symbols: group name: " + ex.Message); g.GroupType.Name = GroupPrefix + Guid.NewGuid().ToString("N"); }
        }

        static XYZ Project(Plane pl, XYZ p) => p - pl.Normal * (p - pl.Origin).DotProduct(pl.Normal);

        static bool Draw(Document doc, View v, FamilyInstance w, XYZ vd, Plane pl, double scale, GraphicsStyle style, Cover cover)
        {
            if (WeldRingFamily.IsRing(w.Symbol?.Family?.Name)) return DrawRing(doc, v, w, vd, pl, scale, style, cover);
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
            // the marks start on the joint line and go over the weld
            var edge = root; var inBody = (t.BasisY.Normalize() + t.BasisZ.Normalize()) * U.Ft(leg / 3.0);
            if (WeldButtFamily.IsButt(w.Symbol?.Family?.Name))
            {
                // flat seam: the symbols are centred on it
                inBody = t.BasisY * ((w.Symbol.LookupParameter("Thickness")?.AsDouble() ?? 0) / 2) + t.BasisZ * ((w.Symbol.LookupParameter("Gap")?.AsDouble() ?? 0) / 2);
                edge = Project(pl, t.Origin + inBody) - across * (site ? cr : tick / 2);
                // seen from its flat side the ray starts on the surface of the seam, not inside it
                double dy = Math.Abs(t.BasisY.DotProduct(vd)) * (w.Symbol.LookupParameter("Thickness")?.AsDouble() ?? 0) / 2;
                inBody += vd * (dy + U.Ft(0.5));
            }
            if (!(cover.Seen(f => t.Origin + x * (len * f) + inBody) is (double fa, double fb))) return false;
            edge += dir * (len * fa); len *= fb - fa;
            int n = Math.Max(1, (int)Math.Floor(len / step + 0.01));
            var fam = n >= WeldLineFamily.MinMarks ? WeldLineFamily.Type(doc, (int)scale, site) : null;
            if (fam != null)
            {
                // the family draws to the left of its line
                double rest = (len - n * step) / 2; var a = edge + dir * rest; var b = edge + dir * (len - rest);
                bool left = vd.CrossProduct(dir).DotProduct(across) > 0;
                doc.Create.NewFamilyInstance(left ? Line.CreateBound(a, b) : Line.CreateBound(b, a), fam, v);
                return true;
            }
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
            AsGroup(doc, v, curves, style, w.Id);
            return true;
        }

        /// <summary>Round weld (OOK_WeldRing): symbols along the arc at its outer edge, only where the ring lies in the view plane
        /// (plans); seen edge-on (sections) it is skipped like a straight weld seen end-on.</summary>
        static bool DrawRing(Document doc, View v, FamilyInstance w, XYZ vd, Plane pl, double scale, GraphicsStyle style, Cover cover)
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
            double ro = r;                                                 // the joint line: outside of the tube
            double step = U.Ft(StepPaper * scale), tick = U.Ft(TickPaper * scale), cr = U.Ft(CrossPaper * scale / 2);
            double len = ro * ang;
            int n = Math.Max(1, (int)Math.Floor(len / step));
            double start = (len - (n - 1) * step) / 2;
            var axis = t.Origin - x * (r + U.Ft(WeldRingFamily.OriginOut)); double rs = r + U.Ft(leg / 3.0);
            var curves = new List<Curve>();
            foreach (var i in Enumerable.Range(0, n))
            {
                double f = (start + i * step) / ro;
                if (cover.Covered(axis + (x * Math.Cos(f) + y * Math.Sin(f)) * rs + z * U.Ft(leg / 3.0))) continue;
                var rad = (x * Math.Cos(f) + y * Math.Sin(f)).Normalize();
                var tan = (y * Math.Cos(f) - x * Math.Sin(f)).Normalize();
                var p = c + rad * ro;
                if (site)
                {
                    var c0 = p + rad * cr;
                    curves.Add(Line.CreateBound(c0 - tan * cr - rad * cr, c0 + tan * cr + rad * cr));
                    curves.Add(Line.CreateBound(c0 - tan * cr + rad * cr, c0 + tan * cr - rad * cr));
                }
                else curves.Add(Line.CreateBound(p, p + rad * tick));
            }
            if (curves.Count < n / 3.0 || curves.Count == 0) return false;
            AsGroup(doc, v, curves, style, w.Id);
            return true;
        }

        // ---------- the button "Welds" ----------

        /// <summary>Symbols drawn in the view, old and new kinds.</summary>
        static bool HasSymbols(Document doc, View v)
        {
            if (new FilteredElementCollector(doc, v.Id).OfClass(typeof(Group)).Cast<Group>().Any(g => g.GroupType != null && g.GroupType.Name.StartsWith(GroupPrefix, StringComparison.Ordinal))) return true;
            if (new FilteredElementCollector(doc, v.Id).OfCategory(BuiltInCategory.OST_DetailComponents).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Any(fi => WeldLineFamily.Is(fi.Symbol?.Family?.Name))) return true;
            return new FilteredElementCollector(doc, v.Id).OfClass(typeof(CurveElement)).Cast<CurveElement>().Any(c => c.LineStyle?.Name == StyleName);
        }

        static List<ElementId> AllWelds(Document doc, Func<Element, bool> which) =>
            new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).OfCategory(BuiltInCategory.OST_StructConnections).Where(e => IsWeld(e) && which(e)).Select(e => e.Id).ToList();

        /// <summary>The welds of a plan or section were switched off: bodies hidden and no symbols (with symbols the bodies are hidden too).</summary>
        static bool IsOff(Document doc, View v) => AllWelds(doc, e => e.IsHidden(v)).Count > 0 && !HasSymbols(doc, v);

        const string FilterName = "OOK Welds off";
        /// <summary>View filter for all weld families: in a 3D view it hides also the welds that are built later.</summary>
        static ParameterFilterElement Filter(Document doc, bool make)
        {
            var f = new FilteredElementCollector(doc).OfClass(typeof(ParameterFilterElement)).Cast<ParameterFilterElement>().FirstOrDefault(x => x.Name == FilterName);
            if (f != null || !make) return f;
            var cats = new List<ElementId> { new ElementId(BuiltInCategory.OST_StructConnections) };
            foreach (var p in new[] { BuiltInParameter.ALL_MODEL_FAMILY_NAME, BuiltInParameter.SYMBOL_FAMILY_NAME_PARAM })
            {
#if REVIT2022
                var rule = ParameterFilterRuleFactory.CreateBeginsWithRule(new ElementId(p), FamilyService.WeldName, true);
#else
                var rule = ParameterFilterRuleFactory.CreateBeginsWithRule(new ElementId(p), FamilyService.WeldName);
#endif
                var ef = new ElementParameterFilter(rule);
                if (ParameterFilterElement.ElementFilterIsAcceptableForParameterFilterElement(doc, new HashSet<ElementId>(cats), ef)) return ParameterFilterElement.Create(doc, FilterName, cats, ef);
            }
            return null;
        }

        /// <summary>3D view: shows or hides the bodies of all welds. The filter is used when the view itself owns its filters; under a view
        /// template the welds are hidden one by one, the template stays as it is. Returns whether they are shown now.</summary>
        static bool Toggle3D(Document doc, View v)
        {
            var f = Filter(doc, false); var hidden = AllWelds(doc, e => e.IsHidden(v));
            bool filtered = f != null && v.GetFilters().Contains(f.Id) && !v.GetFilterVisibility(f.Id);
            if (filtered || hidden.Count > 0)
            {
                if (filtered) try { v.RemoveFilter(f.Id); } catch (Exception ex) { Log.Write("Welds: " + ex.Message); throw new OokException("The view template of this view controls the filters: switch the welds on in the template."); }
                if (hidden.Count > 0) v.UnhideElements(hidden);
                return true;
            }
            bool own = v.ViewTemplateId == ElementId.InvalidElementId
                || doc.GetElement(v.ViewTemplateId) is View tpl && tpl.GetNonControlledTemplateParameterIds().Contains(new ElementId(BuiltInParameter.VIS_GRAPHICS_FILTERS));
            f = own ? Filter(doc, true) : null;
            if (f != null) { if (!v.GetFilters().Contains(f.Id)) v.AddFilter(f.Id); v.SetFilterVisibility(f.Id, false); }
            else { var all = AllWelds(doc, e => e.CanBeHidden(v)); if (all.Count > 0) v.HideElements(all); }
            return false;
        }

        /// <summary>Button "Welds" (Pavel 2026-12-23): in a 3D view shows or hides the weld bodies; in a plan or section draws the symbols for the
        /// scale of the view, pressed again removes them together with the welds.</summary>
        public static Result Command(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; var v = Views.Open(doc); bool in3d = v is View3D && !v.IsTemplate;
            if (!in3d && !Supports(v)) { Msg.Info(Lang.T("Welds are switched on and off in 3D views, plans, sections, elevations and detail views. Open one of them and press the button again.")); return Result.Cancelled; }
            if (AllWelds(doc, e => true).Count == 0) { Msg.Info(Lang.T("There are no welds of Ook connections in the model.")); return Result.Cancelled; }
            string note = Toggle(doc, v);
            Log.Write("Welds button: " + note);
            if (!Flow.Quiet) Msg.Toast(Lang.T(note));
            return Result.Succeeded;
        }

        /// <summary>The switch itself for one view; returns what the view shows now.</summary>
        internal static string Toggle(Document doc, View v)
        {
            string note; bool in3d = v is View3D;
            if (!in3d) WeldLineFamily.Ensure(doc, v.Scale);
            using (var t = new Transaction(doc, "Ook: welds"))
            {
                SelfTest.Quiet(t); t.Start();
                if (in3d) note = Toggle3D(doc, v) ? "Welds are shown in this view" : "Welds are hidden in this view";
                else if (HasSymbols(doc, v)) { Off(doc, v); note = "Welds and weld symbols are switched off in this view"; }
                else
                {
                    bool off = IsOff(doc, v); int n = Update(doc, v);
                    note = n > 0 ? "Weld symbols drawn for the scale 1:" + v.Scale : off ? "Welds are shown in this view" : "Welds are hidden in this view";
                    if (n == 0 && !off) Off(doc, v);        // only welds seen end-on: nothing to draw, so the button hides them
                    Log.Write($"Weld symbols: {n} weld(s) drawn in view '{v.Name}' 1:{v.Scale}");
                }
                if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit did not accept the weld symbols, the view was not changed.");
            }
            return note;
        }

        static void Off(Document doc, View v)
        {
            Clear(doc, v, Style(doc));
            var all = AllWelds(doc, e => !e.IsHidden(v) && e.CanBeHidden(v)); if (all.Count > 0) v.HideElements(all);
        }
    }
}
