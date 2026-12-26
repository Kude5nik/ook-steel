using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.UI;

namespace Ook.Steel.Core
{
    /// <summary>Developer command "Gallery" (Pavel 2026-12-24): every node type once with the beam at the middle of the column and once at its top, level, at an
    /// angle in plan, rising and falling from the column (Pavel 2026-12-25), as far as the type allows it. Built beside the model on members of their own, one strip with a 3D view
    /// of its own per position, the code of the node on the ground (∠ in plan, / rising, \ falling). One undo step takes everything away.</summary>
    public static class Gallery
    {
        const string ViewName = "Ook node types";
        const double Length = 1800, StepX = 5500, StepY = 6000, Slope = 10;   // mm
        const int PerLine = 14, Lines = 6;   // six lines of nodes in a strip
        static readonly string[] Ways = { "level", "angle in plan", "rising", "falling" }; static readonly string[] Signs = { "", "<", "/", "\\" };

        static double _lean; static readonly HashSet<string> _why = new HashSet<string>(); static bool _line, _deep, _cope, _near, _ribs, _notch, _before;

        /// <summary>Tilts a column along d by _lean degrees about its foot.</summary>
        static void Lean(Document doc, Element col, XYZ d, bool flange = true)
        {
            var (mn, mx) = GeoUtil.Extents(col, XYZ.Zero, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ); var foot = new XYZ((mn[0] + mx[0]) / 2, (mn[1] + mx[1]) / 2, mn[2]); double h = mx[2] - mn[2];
            var p = col.get_Parameter(BuiltInParameter.SLANTED_COLUMN_TYPE_PARAM); if (p == null || p.IsReadOnly) throw new OokException("this column cannot lean");
            p.Set((int)SlantedOrVerticalColumnType.CT_EndPoint); doc.Regenerate();
            if (!(col.Location is LocationCurve lc)) throw new OokException("the column has no location line");
            lc.Curve = Line.CreateBound(foot, foot + new XYZ(d.X, d.Y, 0).Normalize() * h * Math.Tan(_lean * Math.PI / 180) + XYZ.BasisZ * h); doc.Regenerate();
            // Revit may turn the section when a column becomes a slanted one: back to the flange toward d
            try
            {
                var s = Section.Read(col); var q = col.get_Parameter(BuiltInParameter.STRUCTURAL_BEND_DIR_ANGLE); var was = (flange ? s.D : s.W).DotProduct(d); Log.Write($"GALLERY leaning column {Ids.Value(col.Id)}: flange side to the lean {was:0.00}");
                if (Math.Abs(was) < 0.7 && q != null && !q.IsReadOnly) { q.Set(q.AsDouble() + Math.PI / 2); doc.Regenerate(); Log.Write($"GALLERY turned: {(flange ? Section.Read(col).D : Section.Read(col).W).DotProduct(d):0.00}"); }
            }
            catch (OokException) { }
        }

        sealed class Spot { public string Place, Code; public int Way; public List<Element> M; public IConnectionType Type; public bool Common; }
        sealed class Config { public string Place; public int Way; public List<Element> M; public List<Dictionary<IConnectionType, object>> Ctx; }

        public static void Run(UIApplication ui, string arg)
        {
            if (arg?.Trim() == "views") { Views(ui); return; }
            if (arg?.Trim() == "notice") { Notices(ui); return; }
            if (arg?.Trim() == "closed") { AfterClosing(ui); return; }
            var uidoc = ui.ActiveUIDocument; var doc = uidoc.Document; Log.Write("GALLERY in " + doc.Title); if (doc.Title.IndexOf("test", StringComparison.OrdinalIgnoreCase) < 0) { Log.Write("GALLERY only in a test model"); return; }   // never into a real project
            bool quiet = Flow.Quiet, batch = Flow.Batch; int done = 0; var failed = new List<string>(); ElementId view = null; var views = new List<ElementId>();
            // "Gallery ways=1,3": only these positions; "Gallery round": only this kind of column
            var ways = new[] { 0, 1, 2, 3 }; string only = arg?.Trim() ?? "";
            // "types=R1,T6": only these nodes; "lean=8": the column leans 8° along the beam; "name=v127": before the names of the views
            HashSet<string> codes = null; string head = "Ook nodes"; _lean = 0; var words = only.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
            string Word(string key) { var w = words.FirstOrDefault(x => x.StartsWith(key + "=", StringComparison.Ordinal)); if (w != null) words.Remove(w); return w?.Substring(key.Length + 1); }
            if (Word("ways") is string ws) ways = ws.Split(',').Select(x => int.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            _deep = words.Remove("deep");   // "deep": the beams at the column web are about 500 deep, the main ones 300
            _near = words.Remove("near"); _cope = words.Remove("cope"); _notch = words.Remove("colcope"); _before = words.Remove("before"); _ribs = words.Remove("ribs"); _line = words.Remove("line"); bool fresh = words.Remove("fresh");   // "ribs": two beams at the two flanges, the top of one close under the bottom of the other, each with its own connection
            // "line": two sloped beams go through in one line instead of a ridge or valley
            if (Word("types") is string ts) codes = new HashSet<string>(ts.Split(','));
            if (Word("lean") is string ln) _lean = double.Parse(ln, System.Globalization.CultureInfo.InvariantCulture);
            if (Word("name") is string nm) head = nm + " " + head;
            only = string.Join(" ", words);
            // "fresh": in a new empty model that is closed unsaved afterwards. The open one stays as it is, and Revit has far less to regenerate after every step.
            Document own = null; if (fresh) try { using (new Unattended(ui)) doc = own = Fresh(ui, doc, only); } catch (Exception ex) { Log.Write("GALLERY BAD fresh: " + ex); return; }
            try {
            _why.Clear(); var parts = Pairs.Parts(doc); var busy = new HashSet<ElementId>(Core.Storage.ConnectionStore.All(doc).SelectMany(r => r.Members));
            var beam = Symbol(doc, parts); var columns = Columns(doc, busy).Where(c => c.kind.StartsWith(only, StringComparison.OrdinalIgnoreCase)).ToList(); Log.Write($"GALLERY model: {new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().GetElementCount()} columns, {new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().GetElementCount()} framing"); Log.Write("GALLERY columns: " + string.Join(", ", columns.Select(c => c.kind + " " + Ids.Value(c.col.Id)))); if (beam == null || columns.Count == 0) { Log.Write("GALLERY no I-beam or no column in the model"); return; }
            using (new Unattended(ui))
            using (var tg = new TransactionGroup(doc, "Ook: all node types"))
            {
                tg.Start(); Flow.Quiet = true;
                try
                {
                    double x0 = 0, y0 = 0;
                    foreach (var e in new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming })).WhereElementIsNotElementType())
                        if (e.get_BoundingBox(null) is BoundingBoxXYZ bb) { x0 = Math.Max(x0, bb.Max.X); y0 = Math.Min(y0, bb.Min.Y); }
                    var at = new XYZ(x0 + U.Ft(20000), y0, 0); var made = new Dictionary<int, List<ElementId>>(); var used = new int[8];
                    using (var win = new ProgressWindow(100, "Ook node types"))
                        foreach (var (kind, col) in columns)
                        {
                            var configs = Configs(doc, col, beam, at + new XYZ(0, U.Ft(-300000), 0), ways, codes); List<Spot> found; using (Core.Geometry.Measure.Scope(doc)) found = Choose(doc, configs, codes); var spots = found.Where(s => codes == null || codes.Contains(s.Code)).ToList(); Log.Write($"GALLERY column {kind}: {spots.Count} nodes: " + string.Join(" ", spots.Select(s => s.Code + Signs[s.Way] + "." + s.Place)));
                            int n = 0; Log.Write($"GALLERY count {kind}: " + string.Join(", ", spots.GroupBy(s => s.Place + " " + Ways[s.Way]).Select(g => g.Key + " " + g.Count())));
                            foreach (var s in spots)
                            {
                                if (win.StopRequested) break;
                                win.Report(Math.Min(99, 100 * n++ / spots.Count), kind + ": " + s.Code + " " + s.Place + " " + Ways[s.Way] + "   ✔ " + done + "   ✖ " + failed.Count);
                                int strip = (s.Place == "top" ? 4 : 0) + s.Way, i = used[strip]++; var to = at + new XYZ(U.Ft(StepX * (i % PerLine)), -U.Ft(StepY * (Lines * strip + i / PerLine)), 0);
                                try { var ids = One(doc, s, to); if (!made.TryGetValue(strip, out var l)) made[strip] = l = new List<ElementId>(); l.AddRange(ids); done++; }
                                catch (Exception ex) { failed.Add(kind + " " + s.Code + " " + s.Place + " " + Ways[s.Way] + ": " + ex.Message); Log.Write("GALLERY " + failed.Last() + (ex is OokException ? "" : "\n" + ex)); }
                            }
                            using (var t = new Transaction(doc, "samples")) { SelfTest.Quiet(t); t.Start(); foreach (var id in configs.SelectMany(c => c.M).Select(e => e.Id).ToList()) if (doc.GetElement(id) != null) doc.Delete(id); t.Commit(); }
                        }
                    foreach (var kv in made.OrderByDescending(k => k.Key)) { view = Look(doc, kv.Value, $"{head} {(kv.Key > 3 ? "TOP" : "MIDDLE")}, {Ways[kv.Key % 4]}"); views.Add(view); }
                    if (done > 0) tg.Assimilate(); else tg.RollBack();
                }
                catch (Exception ex) { Log.Write("GALLERY BAD " + ex); if (tg.HasStarted() && !tg.HasEnded()) { if (done > 0) tg.Assimilate(); else tg.RollBack(); } }   // what is built stays
                finally { Flow.Quiet = quiet; Flow.Batch = batch; Flow.Warnings.Clear(); Flow.BatchNotes.Clear(); }
            }
            Log.Write($"GALLERY done: {done} nodes, {failed.Count} not built");
            try { if (view != null && !fresh) uidoc.ActiveView = (View)doc.GetElement(view); } catch (Exception ex) { Log.Write("GALLERY view: " + ex.Message); }
            if (!_near) foreach (var id in views) Shoot(doc, id);
            Log.Write("GALLERY pictures done");
            }
            finally { try { own?.Close(false); } catch (Exception ex) { Log.Write("GALLERY fresh, closing: " + ex.Message); } }
        }

        /// <summary>"Gallery closed": another model is read and closed, then the open one is read again (Pavel's friend 2026-12-25: every button failed after a file was closed).</summary>
        static void AfterClosing(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; int first = Core.Storage.ConnectionStore.All(doc).Count;
            var other = ui.Application.NewProjectDocument(UnitSystem.Metric); int there = Core.Storage.ConnectionStore.All(other).Count; other.Close(false);
            string old; try { old = doc.Equals(other).ToString(); } catch (Exception ex) { old = ex.GetType().Name + ": " + ex.Message; }
            Log.Write($"GALLERY closed: comparing with a closed model gives: {old}");
            try { Log.Write($"GALLERY closed: connections before {first}, in the other model {there}, after closing it {Core.Storage.ConnectionStore.All(doc).Count}"); } catch (Exception ex) { Log.Write("GALLERY BAD closed: " + ex); }
        }

        /// <summary>"Gallery notice": members no type is made for, and what the user is told then. Everything is rolled back.</summary>
        static void Notices(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; if (doc.Title.IndexOf("test", StringComparison.OrdinalIgnoreCase) < 0) { Log.Write("GALLERY only in a test model"); return; }
            var types = Registry.Types.Values.Where(t => t.Kind.StartsWith("BeamColumn.", StringComparison.Ordinal)).ToList(); var parts = Pairs.Parts(doc); var ibeam = Symbol(doc, parts);
            var tube = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).OfCategory(BuiltInCategory.OST_StructuralFraming).Cast<FamilySymbol>().ToList();
            using (new Unattended(ui))
            using (var tg = new TransactionGroup(doc, "Ook: notices"))
            {
                tg.Start(); _lean = 0;
                foreach (var (kind, from) in Columns(doc, new HashSet<ElementId>(), true))
                    foreach (var what in new[] { "level", "tube beam", "beside", "short", "steep", "angle", "leans along", "leans sideways" })
                        using (var t = new Transaction(doc, "case"))
                        {
                            SelfTest.Quiet(t); t.Start(); string told = "fits: ";
                            try
                            {
                                var zero = Middle(from, out _, out _); var col = doc.GetElement(ElementTransformUtils.CopyElement(doc, from.Id, new XYZ(U.Ft(-200000), U.Ft(-200000), 0)).First()); doc.Regenerate();
                                XYZ d = XYZ.BasisX, w = XYZ.BasisY; try { var s = Section.Read(col); d = s.D; w = s.W; } catch (OokException) { }
                                if (what.StartsWith("leans", StringComparison.Ordinal)) { _lean = 8; Lean(doc, col, what == "leans along" ? d : w, what == "leans along"); _lean = 0; }
                                var bb = col.get_BoundingBox(null); var o = (bb.Min + bb.Max) / 2; var dir = d; double near = 0;
                                if (what == "beside") o += w * U.Ft(400); else if (what == "short") near = U.Ft(700); else if (what == "steep") dir = (d + XYZ.BasisZ * 1.3).Normalize(); else if (what == "angle") dir = Transform.CreateRotation(XYZ.BasisZ, 40 * Math.PI / 180).OfVector(d);
                                var sym = ibeam; if (what == "tube beam") sym = tube.FirstOrDefault(x => { try { return IsTube(doc, x, o); } catch (Exception) { return false; } }) ?? throw new OokException("no tube beam in the model");
                                if (!sym.IsActive) sym.Activate();
                                var b = doc.Create.NewFamilyInstance(Line.CreateBound(o + dir * near, o + dir * U.Ft(Length)), sym, Core.Geometry.Place.LevelFor(doc, from, o), StructuralType.Beam); doc.Regenerate();
                                var m = new List<Element> { col, b }; var refused = new List<OokException>(); var why = new Dictionary<IConnectionType, string>(); int fit = 0;
                                foreach (var x in types) try { x.Analyze(doc, m); fit++; if (fit < 15) told += Registry.Code(x.Kind) + " "; } catch (OokException ex) { refused.Add(ex); why[x] = ex.Message; }
                                if (fit == 0) told = Flow.NoFit(refused, why).Message.Replace("\n", " | ");
                                told += $"; found by a box selection: {Pairs.ColumnBeam(doc, m).Count}, close: {Pairs.Close(doc, m)}";
                            }
                            catch (Exception ex) { told = "error " + ex.Message; }
                            finally { _lean = 0; t.RollBack(); }
                            Log.Write($"GALLERY notice, {kind}, {what}: {told}");
                        }
                tg.RollBack();
            }
            Log.Write("GALLERY notices done");
        }

        static bool IsTube(Document doc, FamilySymbol s, XYZ at)
        {
            using (var t = new SubTransaction(doc))
            {
                t.Start();
                try { if (!s.IsActive) s.Activate(); var e = doc.Create.NewFamilyInstance(Line.CreateBound(at, at + XYZ.BasisX * U.Ft(1000)), s, Core.Geometry.Place.LevelFor(doc, null, at), StructuralType.Beam); doc.Regenerate(); return Section.Read(e).Box; }
                finally { t.RollBack(); }
            }
        }

        // ---- members ----
        static FamilySymbol Symbol(Document doc, ICollection<long> parts, double h = 300, double b = 150)
        {
            (double h, double b)? Size(Element e) { try { var s = Section.Read(e); return s.Box || s.Channel || s.Pair != null ? ((double, double)?)null : (U.Mm(s.H), U.Mm(s.B)); } catch (Exception) { return null; } }
            return new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().OfType<FamilyInstance>()
                .Where(f => f.Location is LocationCurve lc && lc.Curve is Line l && Math.Abs(l.Direction.Z) < 0.5 && !parts.Contains(Ids.Value(f.Id))).GroupBy(f => Ids.Value(f.Symbol.Id)).Select(g => (g.First().Symbol, s: Size(g.First())))
                .Where(x => x.s != null).OrderBy(x => Math.Abs(x.s.Value.h - h) + Math.Abs(x.s.Value.b - b)).FirstOrDefault().Symbol;
        }

        static List<(string kind, Element col)> Columns(Document doc, ICollection<ElementId> busy, bool real = false)
        {
            var found = new Dictionary<string, (double off, Element col)>();
            foreach (var e in new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming })).WhereElementIsNotElementType().Where(e => Pairs.IsColumn(e) && e.get_Parameter(BuiltInParameter.COLUMN_TOP_ATTACHED_PARAM)?.AsInteger() != 1 && (e.Location is not LocationCurve lc || Math.Abs((lc.Curve.GetEndPoint(1) - lc.Curve.GetEndPoint(0)).Normalize().Z) > 0.99996)))
            {
                string kind; double size;
                try { var s = Section.Read(e); if (s.Channel || s.Pair != null) continue; kind = s.Box ? "square tube" : "I-column"; size = Math.Abs(U.Mm(s.H) - (s.Box ? 300 : 400)) + Math.Abs(U.Mm(s.B) - (s.Box ? 300 : 400)); }
                catch (Exception) { try { var c = GeoUtil.Cylinders(e, XYZ.BasisZ); if (c.Count == 0) continue; kind = "round tube"; size = Math.Abs(U.Mm(2 * c.Max(x => x.r)) - 350); } catch (Exception) { continue; } }
                size += (busy.Contains(e.Id) ? 5000 : 0) + (Pairs.IsVerticalFraming(e) ? _lean != 0 || real ? 20000 : 2000 : 0); if (!found.TryGetValue(kind, out var was) || size < was.off) found[kind] = (size, e);
            }
            return new[] { "I-column", "square tube", "round tube" }.Where(found.ContainsKey).Select(k => (k, found[k].col)).ToList();
        }

        /// <summary>The arrangements of beams that some type may want, far from each other.</summary>
        static List<Config> Configs(Document doc, Element from, FamilySymbol sym, XYZ at, int[] ways, HashSet<string> codes)
        {
            var res = new List<Config>(); int n = 0; var zero = Middle(from, out _, out _);
            using (var t = new Transaction(doc, "samples"))
            {
                SelfTest.Quiet(t); t.Start(); if (!sym.IsActive) sym.Activate(); var deep = _deep ? Symbol(doc, Pairs.Parts(doc), 500, 200) : sym; if (!deep.IsActive) deep.Activate();
                void Make(string place, int way, Func<XYZ, XYZ, IEnumerable<(XYZ dir, double drop, int on, double slope)>> beams)
                {
                    if (!ways.Contains(way)) return;
                    var goal = at + new XYZ(U.Ft(12000 * n++), 0, 0); var col = doc.GetElement(ElementTransformUtils.CopyElement(doc, from.Id, new XYZ(goal.X - zero.X, goal.Y - zero.Y, 0)).First()); doc.Regenerate();
                    var mid = Middle(col, out double lo, out double hi); XYZ d = XYZ.BasisX, w = XYZ.BasisY; try { var s = Section.Read(col); d = s.D; w = s.W; } catch (OokException) { }
                    XYZ d0 = XYZ.Zero; if (_lean != 0) { Lean(doc, col, d); d0 = new XYZ(d.X, d.Y, 0).Normalize() * Math.Tan(_lean * Math.PI / 180); Middle(col, out lo, out hi); }
                    var list = new List<Element> { col };
                    foreach (var (kd, drop, on, slope) in beams(d, w))
                    {
                        // on: 0 frames into the side, 1 ends on the column, 2 runs over it
                        double z = place == "middle" ? (lo + hi) / 2 : hi, tan = Math.Tan(slope * Math.PI / 180); var o = new XYZ(mid.X, mid.Y, z) + d0 * (z - lo); var dir = (kd + XYZ.BasisZ * tan).Normalize();
                        var b = doc.Create.NewFamilyInstance(Line.CreateBound(on == 2 ? o - dir * U.Ft(Length) : o, o + dir * U.Ft(Length)), Math.Abs(kd.DotProduct(w)) > 0.7 ? deep : sym, Core.Geometry.Place.LevelFor(doc, from, o), StructuralType.Beam);
                        foreach (int end in new[] { 0, 1 }) StructuralFramingUtils.DisallowJoinAtEnd(b, end);
                        doc.Regenerate(); var r = XYZ.BasisZ.CrossProduct(kd).Normalize(); var (mn, mx) = GeoUtil.Extents(b, o, kd, r, XYZ.BasisZ); double run = U.Ft(Length) * dir.Z; double low = _ribs && drop != 0 ? U.Mm(mx[2] - mn[2] - Math.Abs(run)) - drop : drop;   // "ribs": counted from the underside of the first beam
                        double up = on == 0 ? -(mx[2] - Math.Max(0, run)) - U.Ft(low) : -(mn[2] - (on == 2 ? -Math.Abs(run) : Math.Min(0, run))) + U.Ft(10);
                        ElementTransformUtils.MoveElement(doc, b.Id, r * -((mn[1] + mx[1]) / 2) + XYZ.BasisZ * up); list.Add(b);
                    }
                    doc.Regenerate(); res.Add(new Config { Place = place, Way = way, M = list });
                }
                bool round = false; try { Section.Read(from); } catch (Exception) { round = true; }
                XYZ Turned(XYZ a, double deg) => Transform.CreateRotation(XYZ.BasisZ, deg * Math.PI / 180).OfVector(a);
                double half = 0; try { half = U.Mm(Section.Read(from).H) * Math.Tan(Slope * Math.PI / 180); } catch (Exception) { }
                if (_ribs) { Make("middle", 0, (d, w) => new[] { (d, 0.0, 0, 0.0), (-d, -20.0, 0, 0.0) }); Make("middle", 2, (d, w) => new[] { (d, 0.0, 0, Slope), (-d, half - 20, 0, -Slope) }); }   // the flanges in one slope, near each other in the column
                if (_line) foreach (int way in new[] { 2, 3 }) { double q = way == 2 ? Slope : -Slope; Make("top", way, (d, w) => new[] { (d, 0.0, 1, q), (-d, 0.0, 1, -q) }); }
                foreach (var place in _line || _ribs ? new string[0] : new[] { "middle", "top" })
                {
                    Make(place, 0, (d, w) => new[] { (d, 0.0, 0, 0.0) }); Make(place, 0, (d, w) => new[] { (w, 0.0, 0, 0.0) });
                    Make(place, 0, (d, w) => new[] { (d, 0.0, 0, 0.0), (-d, 0.0, 0, 0.0) }); Make(place, 0, (d, w) => new[] { (w, 0.0, 0, 0.0), (-w, 0.0, 0, 0.0) });
                    Make(place, 0, (d, w) => new[] { (d, 0.0, 0, 0.0), (-d, 0.0, 0, 0.0), (w, 0.0, 0, 0.0), (-w, 0.0, 0, 0.0) });
                    // at an angle in plan: every direction is the same at a round tube, there the beams stand at unequal angles
                    if (round) Make(place, 1, (d, w) => new[] { (d, 0.0, 0, 0.0), (Turned(d, 75), 0.0, 0, 0.0), (Turned(d, 170), 0.0, 0, 0.0), (Turned(d, 260), 0.0, 0, 0.0) });
                    else
                    {
                        Make(place, 1, (d, w) => new[] { (Turned(d, 30), 0.0, 0, 0.0) }); Make(place, 1, (d, w) => new[] { (Turned(w, 30), 0.0, 0, 0.0) });
                        Make(place, 1, (d, w) => new[] { (d, 0.0, 0, 0.0), (-d, 0.0, 0, 0.0), (Turned(w, 20), 0.0, 0, 0.0) });
                        Make(place, 1, (d, w) => new[] { (d, 0.0, 0, 0.0), (-d, 0.0, 0, 0.0), (Turned(w, 20), 0.0, 0, 0.0), (Turned(-w, 20), 0.0, 0, 0.0) });
                    }
                    foreach (int way in new[] { 2, 3 })
                    {
                        double q = way == 2 ? Slope : -Slope;
                        Make(place, way, (d, w) => new[] { (d, 0.0, 0, q) }); Make(place, way, (d, w) => new[] { (w, 0.0, 0, q) });
                        Make(place, way, (d, w) => new[] { (d, 0.0, 0, q), (-d, 0.0, 0, q) }); Make(place, way, (d, w) => new[] { (w, 0.0, 0, q), (-w, 0.0, 0, q) });
                        Make(place, way, (d, w) => new[] { (d, 0.0, 0, q), (-d, 0.0, 0, q), (w, 0.0, 0, q), (-w, 0.0, 0, q) });
                        // the usual roof: the main beams slope, the secondary ones are level and a little lower
                        Make(place, way, (d, w) => new[] { (d, 0.0, 0, q), (-d, 0.0, 0, q), (w, 60.0, 0, 0.0), (-w, 60.0, 0, 0.0) });
                    }
                }
                if (!_line && !_ribs)
                {
                Make("top", 0, (d, w) => new[] { (d, 0.0, 2, 0.0) }); Make("top", 0, (d, w) => new[] { (d, 0.0, 1, 0.0) }); Make("top", 0, (d, w) => new[] { (d, 0.0, 1, 0.0), (-d, 0.0, 1, 0.0) });
                Make("top", 0, (d, w) => new[] { (d, 0.0, 2, 0.0), (w, 60.0, 0, 0.0), (-w, 60.0, 0, 0.0) }); Make("top", 0, (d, w) => new[] { (d, 0.0, 1, 0.0), (-d, 0.0, 1, 0.0), (w, 60.0, 0, 0.0), (-w, 60.0, 0, 0.0) });
                foreach (int way in new[] { 2, 3 })
                {
                    double q = way == 2 ? Slope : -Slope;
                    Make("top", way, (d, w) => new[] { (d, 0.0, 2, q) }); Make("top", way, (d, w) => new[] { (d, 0.0, 1, q) }); Make("top", way, (d, w) => new[] { (d, 0.0, 1, q), (-d, 0.0, 1, q) });
                    Make("top", way, (d, w) => new[] { (d, 0.0, 1, q), (-d, 0.0, 1, q), (w, 60.0, 0, 0.0), (-w, 60.0, 0, 0.0) });
                }
                }
                if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit refused the sample members");
            }
            Func<string, bool> wanted = null; if (codes != null && !Common(codes)) wanted = codes.Contains;   // the common nodes choose among all types
            foreach (var c in res) c.Ctx = ComboTest.Analyse(doc, Sets(c.M), wanted);
            return res;
        }

        static bool Common(HashSet<string> codes) => codes.Any(k => k.StartsWith("K", StringComparison.Ordinal));

        /// <summary>A new empty model with one column of every kind and one beam of the open one.</summary>
        static Document Fresh(UIApplication ui, Document from, string only)
        {
            var ids = Columns(from, new HashSet<ElementId>()).Where(c => c.kind.StartsWith(only, StringComparison.OrdinalIgnoreCase)).Select(c => c.col.Id).ToList(); var beam = Symbol(from, Pairs.Parts(from));
            FamilyInstance Of(FamilySymbol y) => y == null ? null : new FilteredElementCollector(from).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().OfType<FamilyInstance>().FirstOrDefault(f => f.Symbol.Id == y.Id && f.Location is LocationCurve lc && lc.Curve is Line l && Math.Abs(l.Direction.Z) < 0.5);
            var one = Of(beam);
            if (ids.Count == 0 || one == null) throw new OokException("no I-beam or no column in the model"); ids.Add(one.Id);
            if (_deep && Of(Symbol(from, Pairs.Parts(from), 500, 200)) is FamilyInstance big && big.Id != one.Id) ids.Add(big.Id);
            var options = new CopyPasteOptions(); options.SetDuplicateTypeNamesHandler(new ScheduleBase.Types());
            var doc = ui.Application.NewProjectDocument(UnitSystem.Metric);
            try
            {
                using (var t = new Transaction(doc, "members"))
                {
                    SelfTest.Quiet(t); t.Start(); ElementTransformUtils.CopyElements(from, ids, doc, Transform.Identity, options);
                    View3D.CreateIsometric(doc, new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(v => v.ViewFamily == ViewFamily.ThreeDimensional).Id);
                    if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit refused the members");
                }
                return doc;
            }
            catch { doc.Close(false); throw; }
        }

        static List<IList<Element>> Sets(List<Element> m) => m.Skip(1).Select(b => (IList<Element>)new List<Element> { m[0], b }).ToList();

        static XYZ Middle(Element col, out double lo, out double hi)
        {
            var (mn, mx) = GeoUtil.Extents(col, XYZ.Zero, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ); lo = mn[2]; hi = mx[2]; return new XYZ((mn[0] + mx[0]) / 2, (mn[1] + mx[1]) / 2, 0);
        }

        // ---- which type where ----
        static List<Spot> Choose(Document doc, List<Config> configs, HashSet<string> codes)
        {
            var res = new List<Spot>();
            foreach (var type in Registry.Types.Values.Where(t => t.Kind.StartsWith("BeamColumn.", StringComparison.Ordinal) && codes?.Contains(Registry.Code(t.Kind) ?? "") != false))
                foreach (var place in new[] { "middle", "top" }) foreach (int way in new[] { 0, 1, 2, 3 })
                {
                    // as few beams as the type needs; the nodes for several beams get all of them
                    bool many = type.Kind.EndsWith("Multi", StringComparison.Ordinal); var order = configs.Where(c => c.Place == place && c.Way == way); order = many ? order.OrderByDescending(c => c.M.Count) : order.OrderBy(c => c.M.Count);
                    foreach (var c in order.ToList())
                    {
                        if (!c.Ctx[0].TryGetValue(type, out var ctx)) continue;
                        int takes = type is IAllMembers a ? a.AllMembers(ctx).Count() : 2; if (takes != c.M.Count && !_ribs) continue;
                        try { var p = AutoSize.Defaults(type, doc, ctx); if (Check.Blocking(type.Evaluate(ctx, p), p) != null) continue; } catch (OokException) { continue; } catch (Exception ex) { Log.Write($"GALLERY BAD {Registry.Code(type.Kind)} {place} {Ways[way]}: {ex}"); continue; }
                        res.Add(new Spot { Place = place, Way = way, Code = Registry.Code(type.Kind) ?? type.Kind, M = c.M, Type = type }); break;
                    }
                }
            foreach (var c in configs.Where(c => c.M.Count > 3 && (codes == null || Common(codes))))
                foreach (var (plan, _, _, _) in Plans(doc, c.M, c.Ctx))
                {
                    string code = Registry.Code(plan.Node.Kind) ?? plan.Node.Kind;
                    if (!res.Any(s => s.Code == code && s.Place == c.Place && s.Way == c.Way)) res.Add(new Spot { Place = c.Place, Way = c.Way, Code = code, M = c.M, Common = true });
                }
            return res;
        }

        /// <summary>The common nodes that can be composed here, beams in the order of CreateEach.</summary>
        static List<(CommonPlan plan, List<IList<Element>> sets, Flow.Pick[] picks, string code)> Plans(Document doc, List<Element> m, List<Dictionary<IConnectionType, object>> ctxs)
        {
            var res = new List<(CommonPlan, List<IList<Element>>, Flow.Pick[], string)>(); if (Registry.Common == null) return res;
            var sets = Sets(m); var o = Enumerable.Range(0, sets.Count).OrderBy(i => Registry.Turn?.Invoke(ctxs[i].Values) ?? 0).ToList(); var ks = o.Select(i => sets[i]).ToList(); var cs = o.Select(i => ctxs[i]).ToList();
            foreach (var plan in Registry.Common(doc, ks, cs))
            {
                var (picks, no) = Flow.Compose(doc, plan, ks, cs, new List<(IConnectionType, object, Core.Storage.ParamSet)>());
                if (picks == null && _why.Add(plan.Node.Kind + no)) Log.Write($"GALLERY {m.Count - 1} beams, {plan.Node.Kind} not possible: {no}");
                if (picks != null) res.Add((plan, ks, picks, Registry.Code(plan.Node.Kind) ?? plan.Node.Kind));
            }
            return res;
        }

        // ---- building ----
        static List<ElementId> One(Document doc, Spot s, XYZ to)
        {
            var from = Middle(s.M[0], out double lo, out _); List<Element> m = null; var ids = new List<ElementId>();
            using (var one = new TransactionGroup(doc, "Ook: node " + s.Code))
            {
                one.Start();
                using (var t = new Transaction(doc, "members"))
                {
                    SelfTest.Quiet(t); t.Start(); var shift = new XYZ(to.X - from.X, to.Y - from.Y, 0);
                    m = s.M.Select(e => doc.GetElement(ElementTransformUtils.CopyElement(doc, e.Id, shift).First())).ToList();
                    foreach (var b in m.Skip(1).OfType<FamilyInstance>()) foreach (int end in new[] { 0, 1 }) StructuralFramingUtils.DisallowJoinAtEnd(b, end);
                    if (_cope)   // "cope": the beams are coped by the column and by each other with Revit's own tool first, as people leave them
                    {
                        doc.Regenerate(); foreach (var b in m.Skip(1).OfType<FamilyInstance>()) foreach (var by in m.OfType<FamilyInstance>().Where(x => x.Id != b.Id && !x.GetCopingIds().Contains(b.Id)))
                            try { b.AddCoping(by); doc.Regenerate(); Log.Write($"GALLERY coped {Ids.Value(b.Id)} by {Ids.Value(by.Id)}"); } catch (Exception ex) { Log.Write("GALLERY not coped: " + ex.Message); }
                    }
                    if (_notch)   // "colcope": the column is coped by the beams
                    {
                        doc.Regenerate(); foreach (var b in m.Skip(1).OfType<FamilyInstance>())
                            try { ((FamilyInstance)m[0]).AddCoping(b); doc.Regenerate(); Log.Write($"GALLERY column {Ids.Value(m[0].Id)} coped by {Ids.Value(b.Id)}"); } catch (Exception ex) { Log.Write("GALLERY column not coped: " + ex.Message); }
                    }
                    if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit refused the members");
                }
                if (_before) Before(doc, m);
                ids.AddRange(m.Select(e => e.Id)); Flow.Warnings.Clear();
                if (s.Common)
                {
                    var (_, sets, picks, _) = Plans(doc, m, ComboTest.Analyse(doc, Sets(m))).FirstOrDefault(p => p.code == s.Code); if (picks == null) throw new OokException("the common node does not fit here");
                    Dictionary<int, List<string>> bad; int no;
                    using (Core.Storage.NodeTypes.Hold(doc)) (bad, _, no) = Flow.BuildEach(doc, Enumerable.Range(0, sets.Count).Where(i => picks[i] != null).Select(i => (sets[i], picks[i])).ToList(), s.Code);
                    if (no > 0) throw new OokException(string.Join("; ", bad.Values.SelectMany(b => b)));
                    foreach (var b in bad.Values.SelectMany(b => b)) Log.Write($"GALLERY note {s.Code} {s.Place} {Ways[s.Way]}: {b}");
                }
                else
                {
                    foreach (var beam in _ribs && !(s.Type is IAllMembers) ? m.Skip(1) : m.Skip(1).Take(1))
                    {
                    var pair = new List<Element> { m[0], beam }; var ctx = s.Type.Analyze(doc, pair); var p = AutoSize.Defaults(s.Type, doc, ctx); foreach (var k in s.Type.Evaluate(ctx, p).Where(k => k.Level >= Severity.Warning)) Log.Write($"GALLERY check {s.Code} {s.Place} {Ways[s.Way]}: {k.Text}");
                    Flow.Run(doc, s.Type, pair, p, null, s.Type.Title);
                    foreach (var w in Flow.Warnings.Distinct()) Log.Write($"GALLERY note {s.Code} {s.Place} {Ways[s.Way]}: {w}");
                    }
                    if (_notch && Core.Storage.ConnectionStore.All(doc).FirstOrDefault(r => r.Members.Contains(m[0].Id)) is Core.Storage.ConnectionRecord was)   // rebuilt as by Edit Node: the copings stay away
                    { Flow.Warnings.Clear(); Flow.Run(doc, s.Type, was.Members.Take(2).Select(doc.GetElement).ToList(), was.Params, was, s.Type.Title); Log.Write($"GALLERY rebuilt {s.Code}, column copings: {((FamilyInstance)m[0]).GetCopingIds().Count}, notes: {string.Join("; ", Flow.Warnings)}"); }
                    if (_ribs) Log.Write($"GALLERY ribs {s.Code} {Ways[s.Way]}: " + string.Join(" + ", Core.Storage.ConnectionStore.All(doc).Where(r => r.Members.Contains(m[0].Id)).Select(r => r.Parts.Count(id => doc.GetElement(id)?.get_Parameter(ShopParams.RoleGuid)?.AsString() == PartRole.Rib))));
                }
                // clashes, holes, welds in the air: the same look at the finished parts as in the self test
                foreach (var rec in Core.Storage.ConnectionStore.All(doc).Where(r => r.Members.Contains(m[0].Id)).ToList())
                {
                    foreach (var e in SelfTest.Verify(doc, rec, "gallery")) Log.Write($"GALLERY BAD {Registry.Code(rec.Kind)} in {s.Code} {s.Place} {Ways[s.Way]}, column {Ids.Value(m[0].Id)}: {e}");
                    foreach (var o in JointTest.Open(doc, rec, out _)) Log.Write($"GALLERY open {Registry.Code(rec.Kind)} in {s.Code} {s.Place} {Ways[s.Way]}: {o.key}, {o.what}");
                }
                if (_before) Log.Write($"GALLERY after building {s.Code}, not to be told: " + string.Join("; ", Obstacles.Find(doc, Sets(m))));
                if (_near) Near(doc, m, $"near {s.Code} {s.Place} {Ways[s.Way]} {(s.M[0] is FamilyInstance fc ? Ids.Value(fc.GetTypeId()).ToString() : "")}");
                if (_cope || _notch)   // what the beams get back when the connection is deleted
                    using (var t = new Transaction(doc, "copings back"))
                    {
                        string Copes() => string.Join("; ", m.OfType<FamilyInstance>().Select(b => Ids.Value(b.Id) + " by " + string.Join(",", b.GetCopingIds().Select(Ids.Value)))); SelfTest.Quiet(t); t.Start(); string built = Copes();
                        foreach (var rec in Core.Storage.ConnectionStore.All(doc).Where(r => r.Members.Contains(m[0].Id)).ToList()) Registry.Types[rec.Kind].Restore(doc, rec);
                        Log.Write($"GALLERY copings {s.Code}: built {built} | deleted {Copes()}"); t.RollBack();
                    }
                using (var t = new Transaction(doc, "label")) { SelfTest.Quiet(t); t.Start(); ids.Add(Letters(doc, s.Code + Signs[s.Way], new XYZ(to.X, to.Y - U.Ft(2300), lo))); t.Commit(); }
                one.Assimilate();
            }
            return ids;
        }

        /// <summary>"before": the things people do to members, one after another, and what Obstacles says; every case is rolled back.</summary>
        static void Before(Document doc, List<Element> m)
        {
            var set = new List<IList<Element>> { m }; var col = (FamilyInstance)m[0]; var beam = (FamilyInstance)m[1]; var ln = (Line)((LocationCurve)beam.Location).Curve; var o = ln.GetEndPoint(0); var u = ln.Direction;
            Log.Write("GALLERY before, clean: " + string.Join("; ", Obstacles.Find(doc, set)));
            void Case(string what, Action make, bool build = false)
            {
                using (var g = new TransactionGroup(doc, "before"))
                {
                    g.Start();
                    try
                    {
                        using (var t = new Transaction(doc, "case")) { SelfTest.Quiet(t); t.Start(); make(); if (t.Commit() != TransactionStatus.Committed) throw new OokException("refused"); }
                        Log.Write($"GALLERY before, {what}: " + string.Join("; ", Obstacles.Find(doc, set)) + (Obstacles.Stop(doc, m[1]) is string s ? " | STOP " + s : ""));
                        if (build) { var type = Registry.Types["BeamColumn.EndPlate"]; var ctx = type.Analyze(doc, m); Flow.Run(doc, type, m, AutoSize.Defaults(type, doc, ctx), null, type.Title); Log.Write($"GALLERY before, {what}: built"); }
                    }
                    catch (Exception ex) { Log.Write($"GALLERY before, {what}: failed, {ex.Message}"); }
                    g.RollBack();
                }
            }
            Case("pinned", () => { foreach (var e in m) e.Pinned = true; }, true);
            Case("demolished", () => beam.DemolishedPhaseId = beam.CreatedPhaseId);
            foreach (double at in new[] { 400.0, 1650 })
            {
                Case($"Cut Geometry at {at}", () => { var by = doc.GetElement(ElementTransformUtils.CopyElement(doc, col.Id, u * U.Ft(at)).First()); doc.Regenerate(); SolidSolidCutUtils.AddCutBetweenSolids(doc, beam, by); });
                Case($"Join Geometry at {at}", () =>
                {
                    var c = o + u * U.Ft(at) - XYZ.BasisZ * U.Ft(500); var side = u.CrossProduct(XYZ.BasisZ) * U.Ft(500); var w = Wall.Create(doc, Line.CreateBound(new XYZ(c.X, c.Y, 0) - side, new XYZ(c.X, c.Y, 0) + side), new FilteredElementCollector(doc).OfClass(typeof(Level)).FirstElementId(), true); w.get_Parameter(BuiltInParameter.WALL_USER_HEIGHT_PARAM).Set(U.Ft(8000)); doc.Regenerate();
                    JoinGeometryUtils.JoinGeometry(doc, beam, w); bool first = JoinGeometryUtils.IsCuttingElementInJoin(doc, beam, w); Log.Write($"GALLERY wall joined, the beam cuts it: {first}, then: " + string.Join("; ", Obstacles.Find(doc, set))); if (first) JoinGeometryUtils.SwitchJoinOrder(doc, beam, w);
                });
                Case($"void family at {at}", () =>
                {
                    int n = Core.Geometry.Place.WorkPlanes.Count; if (!Core.Geometry.Place.CutByPlane(doc, beam, o + u * U.Ft(at), u, XYZ.BasisZ, false)) throw new OokException("not cut");
                    Log.Write("GALLERY own cutter, not to be told: " + string.Join("; ", Obstacles.Find(doc, set)));
                    foreach (var f in InstanceVoidCutUtils.GetCuttingVoidInstances(beam).Select(doc.GetElement).OfType<FamilyInstance>().ToList()) if (f.Symbol.Family.Name.StartsWith("OOK_", StringComparison.Ordinal)) f.Symbol.Family.Name = "Someone's void";
                });
                Case($"opening at {at}", () =>
                {
                    var c = o + u * U.Ft(at); var v = u.CrossProduct(XYZ.BasisZ).CrossProduct(u).Normalize(); double r = U.Ft(40); var profile = new CurveArray(); var q = new[] { c - u * r - v * r, c + u * r - v * r, c + u * r + v * r, c - u * r + v * r };
                    for (int i = 0; i < 4; i++) profile.Append(Line.CreateBound(q[i], q[(i + 1) % 4])); doc.Create.NewOpening(beam, profile, Autodesk.Revit.Creation.eRefFace.CenterY);
                });
            }
            Case("joined beam and column", () => JoinGeometryUtils.JoinGeometry(doc, col, beam));
            Case("Revit steel connection", () => StructuralConnectionHandler.CreateGenericConnection(doc, m.Take(2).Select(e => e.Id).ToList()));
        }

        // ---- letters on the ground: strokes on a grid of 2 x 4 ----
        static readonly Dictionary<char, string> Strokes = new Dictionary<char, string>
        {
            ['P'] = "0004 0424 2422 2202", ['H'] = "0004 2024 0222", ['R'] = "0004 0424 2422 2202 0220", ['S'] = "0020 2022 2202 0204 0424", ['C'] = "2000 0004 0424", ['D'] = "0004 0414 1423 2321 2110 1000",
            ['T'] = "1014 0424", ['K'] = "0004 0224 0220", ['0'] = "0004 0424 2420 2000", ['1'] = "1014 0314", ['2'] = "0424 2422 2202 0200 0020", ['3'] = "0424 2420 2000 0222", ['4'] = "2024 0402 0222",
            ['5'] = "2404 0402 0222 2220 2000", ['6'] = "2404 0400 0020 2022 2202", ['7'] = "0424 2410", ['8'] = "0004 0424 2420 2000 0222", ['9'] = "0020 2024 2404 0402 0222",
            ['m'] = "0002 0222 1012 2022", ['w'] = "0200 0011 1120 2022", ['s'] = "0020 2021 2101 0102 0222", ['<'] = "0020 0023", ['/'] = "0024", ['\\'] = "0420"
        };

        static ElementId Letters(Document doc, string text, XYZ at)
        {
            double k = U.Ft(150), wide = U.Ft(35), high = U.Ft(20), step = 3.2 * k; var L = new List<GeometryObject>(); double x = at.X - text.Length * step / 2;
            foreach (var ch in text)
            {
                if (Strokes.TryGetValue(ch, out var all))
                    foreach (var q in all.Split(' '))
                    {
                        XYZ a = new XYZ(x + (q[0] - '0') * k, at.Y + (q[1] - '0') * k, at.Z), b = new XYZ(x + (q[2] - '0') * k, at.Y + (q[3] - '0') * k, at.Z);
                        var d = (b - a).Normalize(); var n = XYZ.BasisZ.CrossProduct(d) * wide; a -= d * wide; b += d * wide; var c = new[] { a - n, b - n, b + n, a + n };
                        L.Add(Native.Keep(GeometryCreationUtilities.CreateExtrusionGeometry(new[] { CurveLoop.Create(Enumerable.Range(0, 4).Select(i => (Curve)Line.CreateBound(c[i], c[(i + 1) % 4])).ToList()) }, XYZ.BasisZ, high)));
                    }
                x += step;
            }
            var ds = DirectShape.CreateElement(doc, new ElementId(BuiltInCategory.OST_GenericModel)); ds.SetShape(L); ds.Name = "Ook " + text.Replace("<", " angle").Replace("/", " rising").Replace("\\", " falling");   /* Revit refuses < and \ in a name */ return ds.Id;
        }

        /// <summary>"Gallery views": one 3D view with the nodes at the middle of a column only, one with the nodes at its top only.</summary>
        static void Views(UIApplication ui)
        {
            var uidoc = ui.ActiveUIDocument; var doc = uidoc.Document; var recs = Storage.ConnectionStore.All(doc); var made = new List<(string name, ElementId id)>();
            var cols = recs.Where(r => r.Members.Count > 1).GroupBy(r => r.Members[0]).Where(g => doc.GetElement(g.Key) != null).ToDictionary(g => g.Key, g => (at: Middle(doc.GetElement(g.Key), out _, out double hi), hi, beams: g.SelectMany(r => r.Members.Skip(1)).Distinct().ToList()));
            var all = new FilteredElementCollector(doc).WhereElementIsNotElementType().Where(e => e.Category != null && e.ViewSpecific == false).Select(e => (e, bb: e.get_BoundingBox(null))).ToList();
            var sets = new Dictionary<bool, List<Element>> { [false] = new List<Element>(), [true] = new List<Element>() }; var codes = new Dictionary<bool, List<string>> { [false] = new List<string>(), [true] = new List<string>() };
            foreach (var (ds, bb) in all.Where(x => x.e is DirectShape && x.e.Name.StartsWith("Ook ", StringComparison.Ordinal) && x.bb != null).ToList())
            {
                var at = new XYZ((bb.Min.X + bb.Max.X) / 2, bb.Min.Y + U.Ft(2300), 0); var near = cols.OrderBy(c => c.Value.at.DistanceTo(at)).FirstOrDefault(); if (near.Key == null || near.Value.at.DistanceTo(at) > U.Ft(1000)) { Log.Write("GALLERY no column at " + ds.Name); continue; }
                double z = near.Value.beams.Select(b => doc.GetElement(b)?.get_BoundingBox(null)?.Max.Z ?? double.MinValue).Max(); bool top = z > near.Value.hi - U.Ft(700); codes[top].Add(ds.Name.Substring(4));
                var o = near.Value.at; double dx = U.Ft(StepX / 2), dy = U.Ft(StepY / 2);
                sets[top].AddRange(all.Where(x => x.bb != null).Where(x => { var m = (x.bb.Min + x.bb.Max) / 2; return Math.Abs(m.X - o.X) < dx && Math.Abs(m.Y - o.Y) < dy && x.bb.Max.X - x.bb.Min.X < U.Ft(StepX) && x.bb.Max.Y - x.bb.Min.Y < U.Ft(StepY); }).Select(x => x.e));
            }
            Log.Write($"GALLERY {cols.Count} columns with nodes, {all.Count(x => x.e is DirectShape)} codes in the model"); if (sets.All(x => x.Value.Count == 0)) { Log.Write("GALLERY no nodes of the gallery found"); return; }
            using (new Unattended(ui))
            using (var tg = new TransactionGroup(doc, "Ook: views of the node types"))
            {
                tg.Start();
                foreach (bool top in new[] { true, false })
                {
                    if (sets[top].Count == 0) continue;
                    var id = Look(doc, sets[top].Select(e => e.Id).ToList(), top ? "Ook nodes TOP" : "Ook nodes MIDDLE"); made.Add((doc.GetElement(id).Name, id)); var keep = new HashSet<ElementId>(sets[top].Select(e => e.Id));
                    using (var t = new Transaction(doc, "hide")) { SelfTest.Quiet(t); t.Start(); var v = (View)doc.GetElement(id); var on = sets[top].Where(e => e.IsHidden(v)).Select(e => e.Id).ToList(); if (on.Count > 0) v.UnhideElements(on); var off = all.Where(x => !keep.Contains(x.e.Id) && !(x.e is View) && x.bb != null && x.e.CanBeHidden(v) && !x.e.IsHidden(v)).Select(x => x.e.Id).ToList(); if (off.Count > 0) v.HideElements(off); t.Commit(); }
                    Log.Write($"GALLERY view {(top ? "top" : "middle")}: {codes[top].Count} nodes, {keep.Count} elements: " + string.Join(" ", codes[top]));
                }
                tg.Assimilate();
            }
            foreach (var m in made)
                try { uidoc.ActiveView = (View)doc.GetElement(m.id); uidoc.GetOpenUIViews().FirstOrDefault(u => u.ViewId == m.id)?.ZoomToFit(); } catch (Exception ex) { Log.Write("GALLERY view: " + ex.Message); }
            foreach (var m in made) Shoot(doc, m.id);
            Log.Write("GALLERY views done");
        }

        static void Shoot(Document doc, ElementId view)
        {
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Log.PathName), "ui-shots"); System.IO.Directory.CreateDirectory(dir);
                var o = new ImageExportOptions { ExportRange = ExportRange.SetOfViews, FilePath = System.IO.Path.Combine(dir, "gallery"), HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ZoomType = ZoomFitType.FitToPage, PixelSize = 6000, ImageResolution = ImageResolution.DPI_150 };
                o.SetViewsAndSheets(new List<ElementId> { view }); doc.ExportImage(o);
            }
            catch (Exception ex) { Log.Write("GALLERY picture: " + ex.Message); }
        }

        /// <summary>"near": a picture of every node straight from the side of its first beam.</summary>
        static void Near(Document doc, List<Element> m, string name)
        {
            using (var tg = new TransactionGroup(doc, "near"))
            {
                tg.Start(); View3D v = null;
                using (var t = new Transaction(doc, "near"))
                {
                    SelfTest.Quiet(t); t.Start(); XYZ lo = null, hi = null;
                    foreach (var b in Core.Storage.ConnectionStore.All(doc).Where(r => r.Members.Contains(m[0].Id)).SelectMany(r => r.Parts).Select(id => doc.GetElement(id)?.get_BoundingBox(null)).Where(b => b != null))
                    {
                        lo = lo == null ? b.Min : new XYZ(Math.Min(lo.X, b.Min.X), Math.Min(lo.Y, b.Min.Y), Math.Min(lo.Z, b.Min.Z)); hi = hi == null ? b.Max : new XYZ(Math.Max(hi.X, b.Max.X), Math.Max(hi.Y, b.Max.Y), Math.Max(hi.Z, b.Max.Z));
                    }
                    v = View3D.CreateIsometric(doc, new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.ThreeDimensional).Id);
                    v.ViewTemplateId = ElementId.InvalidElementId; v.Name = name; v.DetailLevel = ViewDetailLevel.Fine; v.DisplayStyle = DisplayStyle.HLR; v.Scale = 5;
                    var e = new XYZ(1, 1, 1) * U.Ft(150); v.SetSectionBox(new BoundingBoxXYZ { Min = lo - e, Max = hi + e });
                    var d = ((Line)((LocationCurve)m[1].Location).Curve).Direction; var look = XYZ.BasisZ.CrossProduct(new XYZ(d.X, d.Y, 0)).Normalize();
                    if (_deep)
                    {
                        // along the main beams, cut open 30 mm before the middle of the column: the plate on its web
                        look = new XYZ(d.X, d.Y, 0).Normalize(); var mid = Middle(m[0], out _, out _) - look * U.Ft(30); bool x = Math.Abs(look.X) > 0.5; double at = x ? mid.X : mid.Y; bool up = (x ? look.X : look.Y) > 0;
                        XYZ Put(XYZ q) => x ? new XYZ(at, q.Y, q.Z) : new XYZ(q.X, at, q.Z);
                        v.SetSectionBox(new BoundingBoxXYZ { Min = up ? Put(lo - e) : lo - e, Max = up ? hi + e : Put(hi + e) });
                    }
                    v.SetOrientation(new ViewOrientation3D((lo + hi) / 2 - look * 20, XYZ.BasisZ, look)); SelfTest.Paint?.Invoke(doc, v); t.Commit();
                }
                Shoot(doc, v.Id); tg.RollBack();
            }
        }

        static ElementId Look(Document doc, List<ElementId> made, string title = ViewName)
        {
            using (var t = new Transaction(doc, "view"))
            {
                SelfTest.Quiet(t); t.Start();
                var old = new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().Select(v => v.Name).ToList(); string name = title; var again = title == ViewName ? null : new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View3D>().FirstOrDefault(v => !v.IsTemplate && v.Name == title); for (int i = 2; old.Contains(name); i++) name = title + " " + i;
                var type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(v => v.ViewFamily == ViewFamily.ThreeDimensional);
                var view = again ?? View3D.CreateIsometric(doc, type.Id); view.ViewTemplateId = ElementId.InvalidElementId; if (again == null) view.Name = name; view.DetailLevel = ViewDetailLevel.Fine; view.DisplayStyle = DisplayStyle.ShadingWithEdges;
                XYZ min = null, max = null;
                foreach (var bb in made.Select(doc.GetElement).Where(e => e != null).Select(e => e.get_BoundingBox(null)).Where(b => b != null))
                {
                    min = min == null ? bb.Min : new XYZ(Math.Min(min.X, bb.Min.X), Math.Min(min.Y, bb.Min.Y), Math.Min(min.Z, bb.Min.Z)); max = max == null ? bb.Max : new XYZ(Math.Max(max.X, bb.Max.X), Math.Max(max.Y, bb.Max.Y), Math.Max(max.Z, bb.Max.Z));
                }
                var m = new XYZ(1, 1, 1) * U.Ft(500); view.SetSectionBox(new BoundingBoxXYZ { Min = min - m, Max = max + m }); t.Commit(); return view.Id;
            }
        }
    }
}
