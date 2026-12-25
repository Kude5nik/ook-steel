using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Automatic test: for every column-beam pair in the model (or the selected pair) and every registered connection type,
    /// builds the connection with default parameters, checks the geometry (clashes, expected bolt penetrations),
    /// rebuilds it, deletes it and checks the beam is restored. Everything is rolled back at the end: the model is not changed.
    /// The report is written to OokSteel.log and shown in a dialog.
    /// </summary>
    public static class SelfTest
    {
        /// <summary>Templates: one template on several fin plates, then the template is changed and all of them are rebuilt.</summary>
        /// <summary>Self test transactions never show a Revit dialog: warnings are dropped, errors roll the transaction back
        /// (a modal error dialog blocked the file-triggered test and its "Delete element" choice removed members).</summary>
        public static void Quiet(Transaction t)
        {
            var fo = t.GetFailureHandlingOptions(); fo.SetFailuresPreprocessor(new NoDialogs()); fo.SetClearAfterRollback(true); t.SetFailureHandlingOptions(fo);
        }
        class NoDialogs : IFailuresPreprocessor
        {
            public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
            {
                bool error = false;
                foreach (var f in fa.GetFailureMessages())
                {
                    if (f.GetSeverity() == FailureSeverity.Warning) fa.DeleteWarning(f);
                    else { error = true; Log.Write("Self test: Revit error rolled back: " + f.GetDescriptionText()); }
                }
                return error ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
            }
        }

        static void TemplateTest(Document doc, List<(Element, Element)> pairs, Action<string> Line, ref int pass, ref int fail)
        {
            const string kind = "BeamColumn.FinPlate";
            if (!Registry.Types.TryGetValue(kind, out var type)) return;
            var errs = new List<string>();
            try
            {
                var use = new List<(List<Element> m, object ctx)>();
                foreach (var (col, beam) in pairs)
                {
                    var m = new List<Element> { col, beam };
                    try { var ctx = type.Analyze(doc, m); if (!type.Evaluate(ctx, AutoSize.Defaults(type, doc, ctx)).Any(c => c.Level == Severity.Error)) use.Add((m, ctx)); }
                    catch (OokException) { }
                    if (use.Count == 3) break;
                }
                if (use.Count < 2) { Line("SKIP templates: fewer than 2 pairs fit a fin plate"); return; }
                var fields = type.Fields(doc, use[0].ctx);
                var t = new ConnTemplate { Kind = kind, Name = "TEST-1", Values = new ParamSet() };
                var d0 = AutoSize.Defaults(type, doc, use[0].ctx);
                foreach (var f in fields.Where(f => f.Kind != FieldKind.Info)) t.Values[f.Key] = d0.S(f.Key);
                foreach (var f in fields.Where(f => f.Kind == FieldKind.Number)) t.Auto.Add(f.Key);
                using (var tr = new Transaction(doc, "template")) { tr.Start(); Templates.Save(doc, t); tr.Commit(); }
                if (Templates.Find(doc, kind, "TEST-1") == null) errs.Add("template not found after saving");
                var ids = new List<string>();
                foreach (var (m, ctx) in use) ids.Add(Flow.Run(doc, type, m, AutoSize.Resolve(t, type, doc, ctx), null, type.Title).Id);
                t.Values["weldType"] = "Site";
                using (var tr = new Transaction(doc, "template")) { tr.Start(); Templates.Save(doc, t); tr.Commit(); }
                Flow.RebuildTemplate(doc, t, null);
                foreach (var id in ids)
                {
                    var r = ConnectionStore.Load(doc, id);
                    if (r == null) { errs.Add($"connection {id} lost after the template rebuild"); continue; }
                    if (r.Params.S(Templates.Key) != "TEST-1") errs.Add($"connection {id}: template name lost");
                    if (r.Params.S("weldType") != "Site") errs.Add($"connection {id}: template change not applied (weldType={r.Params.S("weldType")})");
                    errs.AddRange(Verify(doc, r, "template rebuild"));
                }
                if (Templates.Of(doc, kind).Count(x => x.Name == "TEST-1") != 1) errs.Add("template stored more than once");

                // export / import text round trip
                var back = Manager.Parse(Manager.Serialize(new[] { t }));
                if (back.Count != 1 || back[0].Name != t.Name || back[0].Kind != t.Kind || back[0].Values.S("weldType") != "Site" || !back[0].Auto.SetEquals(t.Auto))
                    errs.Add("template export/import round trip changed the template");

                // detach the first connection from the template (parameters only, no rebuild)
                var r0 = ConnectionStore.Load(doc, ids[0]);
                using (var tr = new Transaction(doc, "detach")) { tr.Start(); r0.Params.Remove(Templates.Key); ConnectionStore.UpdateParams(doc, r0); tr.Commit(); }
                if (ConnectionStore.Load(doc, ids[0])?.Params.ContainsKey(Templates.Key) != false) errs.Add("detach did not remove the template name");

                // replace the others with a short end plate (another subtype) on the same members
                if (Registry.Types.TryGetValue("BeamColumn.EndPlate", out var ep))
                {
                    var rest = ids.Skip(1).Select(id => ConnectionStore.Load(doc, id)).Where(r => r != null).ToList();
                    var (done, skipped, _) = Manager.ReplaceRecords(doc, rest, ep, null);
                    foreach (var sk in skipped) Line("   replace skipped: " + sk);
                    if (done + skipped.Count != rest.Count) errs.Add("replace lost connections");
                    foreach (var r in rest)
                    {
                        var still = ConnectionStore.Load(doc, r.Id);
                        var now = ConnectionStore.All(doc).Where(x => x.Members.SequenceEqual(r.Members)).ToList();
                        if (now.Count != 1) errs.Add($"after replace the members of {r.Id} have {now.Count} connections");
                        else if (still == null && now[0].Kind != ep.Kind) errs.Add($"replaced connection has kind {now[0].Kind}");
                        else if (still == null) errs.AddRange(Verify(doc, now[0], "replace"));
                    }
                    if (done == 0) Line("   note: no connection could be replaced with an end plate on these members");
                }
            }
            catch (Exception ex) { errs.Add("exception: " + ex.Message); Log.Write(ex.ToString()); }
            if (errs.Count == 0) { pass++; Line("PASS templates: save, build 2-3 fin plates from a template, change it, rebuild all, export/import, detach, replace"); }
            else { fail++; Line("FAIL templates"); foreach (var e in errs) Line("   - " + e); }
        }

        /// <summary>Node views (all sides + 3D, then an update), "apply to all the same" and "replace with another" on real connections.</summary>
        static void NodeToolsTest(Document doc, List<(Element, Element)> pairs, Action<string> Line, ref int pass, ref int fail)
        {
            if (!Registry.Types.TryGetValue("BeamColumn.FinPlate", out var type) || !Registry.Types.TryGetValue("BeamColumn.EndPlate", out var other)) return;
            // ---- views: the first pair and, if there is one, a pair on a column turned in plan
            var fit = new List<(List<Element> m, ConnectionRecord r)>();
            var errs = new List<string>();
            try
            {
                foreach (var (col, beam) in pairs)
                {
                    var m = new List<Element> { col, beam };
                    if (!col.IsValidObject || !beam.IsValidObject || Pairs.Connected(doc).Contains(Pairs.Key(col.Id, beam.Id))) continue;
                    try
                    {
                        var ctx = type.Analyze(doc, m); var p = AutoSize.Defaults(type, doc, ctx);
                        if (type.Evaluate(ctx, p).Any(c => c.Level == Severity.Error)) continue;
                        fit.Add((m, Flow.Run(doc, type, m, p, null, type.Title)));
                    }
                    catch (OokException) { }
                    if (fit.Count == 6) break;
                }
                if (fit.Count == 0) { Line("SKIP node tools: no pair fits a fin plate"); return; }
                var picks = new List<ConnectionRecord> { fit[0].r };
                var turned = fit.Select(f => f.r).FirstOrDefault(r => Math.Abs(NodeViews.Angle(doc, new NodeViews.Source { Conns = { r } }, false)) > 1); if (turned != null && turned.Id != picks[0].Id) picks.Add(turned);
                int k = 0;
                foreach (var pick in picks)
                {
                    k++;
                    NodeViews.Source Src() => NodeViews.SourceOf(doc, ConnectionStore.Load(doc, pick.Id).Parts.Select(doc.GetElement), null);
                    var src = Src(); var node = src.Conns;
                    if (src.Elements.Count > 0) errs.Add($"{src.Elements.Count} part(s) of the node taken as foreign objects");
                    var o = new NodeViewOptions { Name = "OOK TEST " + k, Scale = 10, Sides = NodeViews.AllSides.ToList(), View3D = true, Rotate = true };
                    double angle = NodeViews.Angle(doc, src, false);
                    NodeViews.Outcome a, b;
                    using (var t = new Transaction(doc, "node views")) { Quiet(t); t.Start(); a = NodeViews.Build(doc, src, o); if (t.Commit() != TransactionStatus.Committed) { errs.Add("views were rolled back by Revit"); continue; } }
                    var box = NodeViews.BoxOf(doc, src, angle, false);
                    int letter = 0;
                    foreach (var side in NodeViews.AllSides)
                    {
                        var v = (View)doc.GetElement(a.BySide[side]); string want = o.Name + " " + (char)('A' + letter++);
                        if (v.Name != want) errs.Add($"{side}: name '{v.Name}' instead of '{want}'");
                        if (v.Scale != 10) errs.Add($"{side}: scale 1:{v.Scale}");
                        if (!NodeViews.LooksFrom(v, box, side)) errs.Add($"{side}: looks along {-v.ViewDirection}, up {v.UpDirection}");
                        var seen = new HashSet<ElementId>(new FilteredElementCollector(doc, v.Id).ToElementIds());
                        int miss = node.SelectMany(r => r.Parts).Count(id => !seen.Contains(id));
                        if (miss > 0) errs.Add($"{side}: {miss} part(s) not in the view");
                        if (node.SelectMany(r => r.Members).Any(id => !seen.Contains(id))) errs.Add($"{side}: a member is not in the view");
                    }
                    var v3 = (View3D)doc.GetElement(a.BySide["3D"]);
                    if (v3.Name != o.Name + " 3D" || !v3.IsSectionBoxActive) errs.Add("3D view: wrong name or no section box");
                    // second run: the same views are updated, at another scale
                    o.Scale = 20; src = Src();
                    using (var t = new Transaction(doc, "node views")) { Quiet(t); t.Start(); b = NodeViews.Build(doc, src, o); t.Commit(); }
                    if (b.Created.Count > 0 || b.Updated.Count != 7) errs.Add($"second run: {b.Created.Count} made, {b.Updated.Count} updated instead of 7");
                    if (((View)doc.GetElement(a.BySide["Front"]))?.Scale != 20) errs.Add("second run: the scale did not change");
                    Line($"  node views {k}: column at {U.F(angle)}°, {node.Count} connection(s) in the node, created {a.Created.Count}, updated {b.Updated.Count}");
                }
                // any objects: the column and the beam of a pair taken as plain elements, then the section box of a 3D view
                var foreign = fit[0].m.Where(e => e.IsValidObject).ToList();
                var fsrc = NodeViews.SourceOf(doc, foreign, null);
                if (fsrc.Conns.Count > 0 || fsrc.Elements.Count != foreign.Count) errs.Add($"objects: {fsrc.Conns.Count} connection(s), {fsrc.Elements.Count} element(s) taken from {foreign.Count} member(s)");
                var fo = new NodeViewOptions { Name = "OOK TEST OBJ", Scale = 50, Sides = new List<string> { "Front", "Top" }, View3D = true, Rotate = true };
                NodeViews.Outcome fa, fb;
                using (var t = new Transaction(doc, "object views")) { Quiet(t); t.Start(); fa = NodeViews.Build(doc, fsrc, fo); t.Commit(); }
                var fbox = NodeViews.BoxOf(doc, fsrc, NodeViews.Angle(doc, fsrc, false), false);
                foreach (var side in fo.Sides)
                {
                    if (!fa.BySide.TryGetValue(side, out var id)) { errs.Add($"objects {side}: no view"); continue; }
                    var v = (View)doc.GetElement(id);
                    if (!NodeViews.LooksFrom(v, fbox, side)) errs.Add($"objects {side}: looks along {-v.ViewDirection}");
                    var seen = new HashSet<ElementId>(new FilteredElementCollector(doc, v.Id).ToElementIds());
                    if (foreign.Any(e => !seen.Contains(e.Id))) errs.Add($"objects {side}: an object is not in the view");
                }
                using (var t = new Transaction(doc, "object views")) { Quiet(t); t.Start(); fb = NodeViews.Build(doc, NodeViews.SourceOf(doc, foreign, null), fo); t.Commit(); }
                if (fb.Created.Count > 0 || fb.Updated.Count != 3) errs.Add($"objects second run: {fb.Created.Count} made, {fb.Updated.Count} updated instead of 3");
                Line($"  object views: {foreign.Count} object(s), created {fa.Created.Count}, updated {fb.Updated.Count}");
                // section box: a 3D view cropped round the first node, nothing selected
                View3D bv;
                using (var t = new Transaction(doc, "box view"))
                {
                    Quiet(t); t.Start();
                    var vt = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.ThreeDimensional);
                    bv = View3D.CreateIsometric(doc, vt.Id);
                    var nb = NodeViews.BoxOf(doc, NodeViews.SourceOf(doc, ConnectionStore.Load(doc, picks[0].Id).Parts.Select(doc.GetElement), null), 0, false);
                    bv.SetSectionBox(new BoundingBoxXYZ { Min = new XYZ(nb.Lo[0], nb.Lo[1], nb.Lo[2]), Max = new XYZ(nb.Hi[0], nb.Hi[1], nb.Hi[2]) });
                    bv.IsSectionBoxActive = true;
                    t.Commit();
                }
                var bsrc = new NodeViews.Source { BoxView = NodeViews.BoxView(bv) };
                if (bsrc.BoxView == null) errs.Add("box: the 3D view has no active section box");
                else
                {
                    var bo = new NodeViewOptions { Name = "OOK TEST BOX", Scale = 10, Sides = new List<string> { "Front", "Right" }, View3D = true, Rotate = true, UseBox = true };
                    NodeViews.Outcome ba;
                    using (var t = new Transaction(doc, "box views")) { Quiet(t); t.Start(); ba = NodeViews.Build(doc, bsrc, bo); t.Commit(); }
                    if (ba.Created.Count != 3) errs.Add($"box: {ba.Created.Count} view(s) made instead of 3");
                    var want = bsrc.BoxView.GetSectionBox(); var got = ((View3D)doc.GetElement(ba.BySide["3D"])).GetSectionBox();
                    if (want.Transform.OfPoint(want.Min).DistanceTo(got.Transform.OfPoint(got.Min)) > 0.01 || want.Transform.OfPoint(want.Max).DistanceTo(got.Transform.OfPoint(got.Max)) > 0.01)
                        errs.Add("box: the 3D view of the node is not cropped like the section box");
                    Line($"  box views: created {ba.Created.Count}");
                }
            }
            catch (Exception ex) { errs.Add("exception: " + ex.Message); Log.Write(ex.ToString()); }
            if (errs.Count == 0) { pass++; Line("PASS node views: 6 sides and 3D, names, directions, parts seen, update; any objects; section box"); }
            else { fail++; Line("FAIL node views"); foreach (var e in errs) Line("   - " + e); }

            // ---- the same connections: found, rebuilt with another value; then replaced by another subtype, the views follow
            errs.Clear();
            try
            {
                var recs = fit.Select(f => ConnectionStore.Load(doc, f.r.Id)).Where(r => r != null).ToList();
                var r0 = recs[0]; var m0 = r0.Members.Select(doc.GetElement).ToList();
                var ctx0 = type.Analyze(doc, m0); var same = Flow.SameAs(doc, r0, type.Fields(doc, ctx0));
                if (same.Any(r => r.Id == r0.Id || r.Kind != r0.Kind)) errs.Add("wrong connections found as the same");
                var p = new ParamSet(r0.Params) { ["weldType"] = r0.Params.S("weldType") == "Site" ? "Shop" : "Site" };
                var all = new List<ConnectionRecord> { r0 }; all.AddRange(same);
                var rep = Flow.RebuildMany(doc, type, all, p);
                Line($"  the same connections: {same.Count} found; " + rep.Replace("\n", " "));
                foreach (var r in all)
                {
                    var now = ConnectionStore.Load(doc, r.Id);
                    if (now == null) errs.Add("a connection was lost"); 
                    else { if (now.Params.S("weldType") != p.S("weldType")) errs.Add("the new value was not applied"); errs.AddRange(Verify(doc, now, "apply to the same")); }
                }
                var ctxs = new Dictionary<IConnectionType, object>(); var reasons = new Dictionary<IConnectionType, string>();
                r0 = ConnectionStore.Load(doc, r0.Id);
                Flow.FitsInstead(doc, r0, m0, Registry.Types.Values.Where(x => x.Kind != r0.Kind).ToList(), ctxs, reasons);
                if (ConnectionStore.Load(doc, r0.Id)?.Parts.Count != r0.Parts.Count) errs.Add("checking the subtypes changed the connection");
                Line($"  replace: {ctxs.Count} subtype(s) fit instead of the fin plate");
                if (ctxs.TryGetValue(other, out var octx))
                {
                    var rule = new ConnTemplate { Kind = other.Kind, Name = "" };
                    var (done, skipped, _) = Manager.ReplaceRecords(doc, new List<ConnectionRecord> { r0 }, other, rule);
                    foreach (var sk in skipped) Line("   replace skipped: " + sk);
                    if (done == 1)
                    {
                        var now = ConnectionStore.All(doc).Where(r => r.Members.SequenceEqual(r0.Members)).ToList();
                        if (now.Count != 1 || now[0].Kind != other.Kind) errs.Add("replace: wrong connection on the members");
                        else
                        {
                            errs.AddRange(Verify(doc, now[0], "replace"));
                            if (NodeViews.HasViews(doc, r0.Id) && !NodeViews.HasViews(doc, now[0].Id)) errs.Add("replace: the views of the node were forgotten");
                            if (now[0].Params.ContainsKey(Templates.Key)) errs.Add("replace: empty template name stored");
                        }
                    }
                    else if (ConnectionStore.Load(doc, r0.Id) == null) errs.Add("replace failed and the old connection is gone");
                }
            }
            catch (Exception ex) { errs.Add("exception: " + ex.Message); Log.Write(ex.ToString()); }
            Flow.BatchNotes.Clear();
            if (errs.Count == 0) { pass++; Line("PASS edit tools: the same connections, replace with another subtype"); }
            else { fail++; Line("FAIL edit tools"); foreach (var e in errs) Line("   - " + e); }
        }

        /// <summary>Colours the parts seen in a test view (set by the Section Colors plugin).</summary>
        public static Action<Document, View> Paint;
        /// <summary>true for a run from the command file: always the whole model, whatever is selected.</summary>
        public static bool IgnoreSelection;
        /// <summary>Start of the kinds to test (with the Extra variants), null: everything.</summary>
        public static string Only;
        /// <summary>Subtypes to test (command "SelfTestNodes Seat,Welded+"): kinds without "BeamColumn."; + adds the Extra variants. Null: by Only.</summary>
        public static HashSet<string> Nodes;
        static bool Wanted(string kind, bool extra)
        {
            if (Nodes == null) return extra || Only == null || kind.StartsWith(Only, StringComparison.Ordinal);
            var k = kind.Substring(kind.IndexOf('.') + 1);
            return Nodes.Contains(k + "+") || !extra && Nodes.Contains(k);
        }
        /// <summary>Counts the runs: subtypes that make their own test members start their list anew in every run.</summary>
        public static int RunNo;
        /// <summary>Variants tested besides the registered subtypes with their defaults (e.g. a side joint with the cap plate ticked).</summary>
        public static readonly List<IConnectionType> Extra = new List<IConnectionType>();
        public static Result Run(UIApplication ui) => Run(ui, true);

        /// <summary>show = false: run from the command file (no dialog; results only in the log).</summary>
        public static Result Run(UIApplication ui, bool show)
        {
            var doc = ui.ActiveUIDocument.Document;
            var rep = new StringBuilder(); int pass = 0, fail = 0, skip = 0; bool stopped = false;
            void Line(string s) { rep.AppendLine(s); Log.Write("TEST " + s); }

            var pairs = FindPairs(ui); RunNo++;
            var types = Registry.Types.Values.Where(x => Wanted(x.Kind, false)).Concat(Extra.Where(x => Wanted(x.Kind, true))).ToList();
            if (Nodes != null) Line("Only: " + string.Join(", ", types.Select(x => x.Kind).Distinct()));
            Line($"Self test: {pairs.Count} column-beam pair(s), {Registry.Types.Count} connection type(s)");
            int step = 0, steps = pairs.Count * types.Count;
            Flow.Quiet = true;
            using (new Unattended(ui))
            using (var progress = new UI.ProgressWindow(steps, "Ook self test"))
            using (var tg = new TransactionGroup(doc, "Ook self test"))
            {
                tg.Start();
                try
                {
                    // the same family preparation as a real build (incl. freeing the bolt length parameter); rolled back with the test
                    try
                    {
                        Families.FamilyService.PrepareStandard(doc, true);
                        if (types.Any(x => x.Kind == "BeamColumn.EndPlateTube")) Families.BlindBolt.Prepare(doc);
                        Line("Families ready");
                    }
                    catch (Exception ex) { fail++; Line("FAIL family preparation: " + ex.Message); }

                    // existing connections on the test beams are removed first (rolled back with the test), so the test builds on bare members
                    foreach (var beamId in pairs.Select(x => x.Item2.Id).Distinct())
                        foreach (var cid in ConnectionStore.ConnectionsOfMember(doc, beamId))
                        {
                            var old = ConnectionStore.Load(doc, cid);
                            if (old == null || !Registry.Types.TryGetValue(old.Kind, out var ot)) continue;
                            using (var t = new Transaction(doc, "remove existing")) { Flow.Begin(t); ot.Restore(doc, old); Flow.DeleteParts(doc, old); Flow.Commit(t); }
                            Line($"Existing connection {old.Kind} on beam {Ids.Value(beamId)} removed for the test (restored afterwards)");
                        }

                    // the Stop button, or "ook-stop.txt" next to the log, stops the test between two connections (Revit takes no commands while it runs)
                    var stopFile = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Log.PathName), "ook-stop.txt");
                    if (System.IO.File.Exists(stopFile)) System.IO.File.Delete(stopFile); // left from an earlier run
                    // columns drawn with the beam tool: vertical framing made for the test, far from the model
                    var standing = StandingBeams(doc, pairs, Line, ref pass, ref fail); steps += standing.Count * types.Count;
                    var made0 = new HashSet<long>(standing.Select(x => Ids.Value(x.Item1.Id)));
                    foreach (var (col, beam) in pairs.Concat(standing).ToList())
                        foreach (var type in types)
                        {
                            if (stopped) break;
                            progress.Report(step, $"{step * 100 / Math.Max(1, steps)} %   ✔ {pass}   ✖ {fail}"); step++;
                            if (progress.StopRequested || System.IO.File.Exists(stopFile)) { stopped = true; System.IO.File.Delete(stopFile); Line("STOPPED on request, the rest is not tested"); break; }
                            if (!col.IsValidObject || !beam.IsValidObject) { skip++; Line("SKIP: a member of the pair is no longer in the model"); break; }
                            var name = $"{type.Kind}{(Extra.Contains(type) ? " (extra)" : "")} col {Ids.Value(col.Id)} beam {Ids.Value(beam.Id)}";
                            IList<Element> members = new List<Element> { col, beam };
                            object ctx; ElementId made = null; var madeAll = new List<ElementId>();
                            try { ctx = type.Analyze(doc, members); }
                            catch (OokException ex)
                            {
                                // two-sided subtypes: a mirrored copy of the beam on the opposite face (rolled back with the test)
                                IList<Element> mm = null;
                                if (type is ISelfTestSetup st)
                                    try
                                    {
                                        using (var t = new Transaction(doc, "test members")) { Quiet(t); t.Start(); mm = st.TestMembers(doc, members); if (mm != null && t.Commit() != TransactionStatus.Committed) { Log.Write("Test members: Revit refused them"); mm = null; } else if (mm == null) t.RollBack(); }
                                    }
                                    catch (Exception ex2) { Log.Write("Test members: " + ex2.Message); mm = null; }
                                ctx = null;
                                if (mm != null)
                                {
                                    made = mm.Last().Id; madeAll = mm.Where(e => members.All(o => o.Id != e.Id)).Select(e => e.Id).ToList(); members = mm;
                                    try { ctx = type.Analyze(doc, members); name += madeAll.Count > 1 ? $" + {madeAll.Count} test beams" : $" + mirrored beam {Ids.Value(made)}"; }
                                    catch (OokException ex3) { ex = ex3; }
                                }
                                if (ctx == null)
                                {
                                    if (made != null) using (var t = new Transaction(doc, "test members")) { Quiet(t); t.Start(); doc.Delete(madeAll.Count > 0 ? madeAll : new List<ElementId> { made }); t.Commit(); }
                                    skip++; Line($"SKIP {name}: {ex.Message}"); continue;
                                }
                            }
                            var errs = new List<string>();
                            try
                            {
                                var p = AutoSize.Defaults(type, doc, ctx); if (Pair != null) Tweak?.Invoke(p);
                                var checks = type.Evaluate(ctx, p);
                                if (made0.Contains(Ids.Value(col.Id)) && checks.Any(c => c.Level == Severity.Error))
                                {   // the test column has whatever section the model offers: too small a one is not a fault
                                    if (made != null) using (var t = new Transaction(doc, "test members")) { Quiet(t); t.Start(); doc.Delete(madeAll.Count > 0 ? madeAll : new List<ElementId> { made }); t.Commit(); }
                                    skip++; Line($"SKIP {name}: test column: {checks.First(c => c.Level == Severity.Error).Text}"); continue;
                                }
                                foreach (var c in checks.Where(c => c.Level == Severity.Error)) errs.Add("default check: " + c.Text);
                                foreach (var c in checks.Where(c => c.Level == Severity.Warning)) Line($"  note {name}: {c.Text}");
                                string State() => string.Join(" / ", members.Select(MemberState)); var beamState = State();
                                Flow.Warnings.Clear();
                                var rec = Flow.Run(doc, type, members, p, null, type.Title);
                                // parts that could not be built are errors; Revit warnings are notes
                                errs.AddRange(Flow.Warnings.Where(w => w.Contains("not created")).Select(w => "create: " + w));
                                foreach (var w in Flow.Warnings.Where(w => !w.Contains("not created")).Distinct()) Line($"  note {name}: {w}");
                                errs.AddRange(Verify(doc, rec, "create"));
                                Line($"  status {name}: {rec.State.S(Status.Key)}; marks {rec.State.S(Status.MarksKey)}");
                                if (string.IsNullOrEmpty(rec.State.S(Status.Key))) errs.Add("create: no status");
                                if (p.B("welds"))
                                {
                                    var symErr = new List<string>(); int drawn = 0, nv = 0;
                                    var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(WeldSymbols.Supports).Take(12).ToList();
                                    foreach (int sc in views.Select(v => v.Scale).Distinct()) Families.WeldLineFamily.Ensure(doc, sc);
                                    using (var t = new Transaction(doc, "weld symbols"))
                                    {
                                        t.Start();
                                        foreach (var v in views) { int k = WeldSymbols.Update(doc, v, symErr); drawn += k; if (k > 0) nv++; }
                                        if (t.Commit() != TransactionStatus.Committed) errs.Add("weld symbols: rolled back by Revit, see the log");
                                    }
                                    Log.Write($"TEST   weld symbols {name}: {drawn} weld(s) drawn in {nv} of {views.Count} views");
                                    errs.AddRange(symErr.Select(x => "weld symbols: " + x));
                                }
                                var rec2 = Flow.Run(doc, type, members, p, ConnectionStore.Load(doc, rec.Id), type.Title);
                                errs.AddRange(Verify(doc, rec2, "rebuild"));
                                if (rec2.Parts.Count != rec.Parts.Count) errs.Add($"rebuild: {rec2.Parts.Count} parts instead of {rec.Parts.Count}");
                                using (var t = new Transaction(doc, "delete"))
                                {
                                    Flow.Begin(t);
                                    var r = ConnectionStore.Load(doc, rec2.Id);
                                    type.Restore(doc, r); Flow.DeleteParts(doc, r); Flow.Commit(t);
                                }
                                if (rec2.Parts.Any(id => doc.GetElement(id) != null)) errs.Add("delete: parts left in the model");
                                var after = State();
                                if (!SameState(beamState, after)) errs.Add($"delete: members not restored ({beamState} -> {after})");
                            }
                            catch (Exception ex) { errs.Add("exception: " + ex.Message); Log.Write(ex.ToString()); }
                            if (made != null)
                                try { using (var t = new Transaction(doc, "test members")) { Quiet(t); t.Start(); doc.Delete(madeAll.Count > 0 ? madeAll : new List<ElementId> { made }); t.Commit(); } }
                                catch (Exception ex) { Log.Write("Test members delete: " + ex.Message); }
                            if (errs.Count == 0) { pass++; Line($"PASS {name}"); }
                            else { fail++; Line($"FAIL {name}"); foreach (var e in errs) Line("   - " + e); }
                        }
                    if (!stopped && Only == null && Nodes == null) TemplateTest(doc, pairs, Line, ref pass, ref fail);
                    if (!stopped && Only == null && Nodes == null) NodeToolsTest(doc, pairs, Line, ref pass, ref fail);
                }
                finally { Flow.Quiet = false; tg.RollBack(); }
            }
            Line($"Result: {pass} passed, {fail} failed, {skip} not applicable. " + (stopped ? "STOPPED before the end. " : "") + "Model unchanged.");
            if (show) TaskDialog.Show("Ook self test", rep.ToString());
            return fail == 0 ? Result.Succeeded : Result.Failed;
        }

        /// <summary>A column end that Revit trims by itself is trimmed anew after the delete, up to 1 mm elsewhere: that is no difference.</summary>
        internal static bool SameState(string a, string b)
        {
            if (a == b) return true;
            const string top = @"top (-?[\d.,]+)";
            double[] Tops(string s) => System.Text.RegularExpressions.Regex.Matches(s, top).Cast<System.Text.RegularExpressions.Match>()
                .Select(m => double.Parse(m.Groups[1].Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            string Rest(string s) => System.Text.RegularExpressions.Regex.Replace(s, top, "top");
            double[] x = Tops(a), y = Tops(b);
            return Rest(a) == Rest(b) && x.Length == y.Length && x.Zip(y, (p, q) => Math.Abs(p - q)).All(d => d <= 1.01);
        }

        internal static string MemberState(Element beam)
        {
            var fi = beam as FamilyInstance; var lc = beam.Location as LocationCurve;
            string ext(BuiltInParameter b) => U.F(U.Mm(fi?.get_Parameter(b)?.AsDouble() ?? 0));
            string top = "";
            if (Pairs.IsColumn(beam))
                try { top = " top " + U.F(U.Mm(GeoUtil.Extents(beam, XYZ.Zero, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ).max[2])); } catch (Exception ex) { top = " top? " + ex.Message; }
            if (lc == null) return "column" + top;
            return $"ext {ext(BuiltInParameter.START_EXTENSION)}/{ext(BuiltInParameter.END_EXTENSION)} line {Log.P(lc?.Curve.GetEndPoint(0))}-{Log.P(lc?.Curve.GetEndPoint(1))}{top}";
        }

        /// <summary>Nodes for the developer commands when the model has none: one of each of these subtypes on its own beam. Runs inside a transaction
        /// group of the caller, which is rolled back.</summary>
        internal static List<ConnectionRecord> Samples(UIApplication ui, int max = 5)
        {
            var doc = ui.ActiveUIDocument.Document; var used = new HashSet<ElementId>(); IgnoreSelection = true;
            try
            {
                var pairs = FindPairs(ui); var parts = Pairs.Parts(doc);
                foreach (var k in new[] { "FinPlate", "AngleCleats", "ExtendedEndPlate", "FinPlateWeb", "SeatAngles", "FinPlateTube", "RoundStubSplice" })
                    foreach (var (col, beam) in pairs)
                    {
                        if (used.Count >= max) return ConnectionStore.All(doc);
                        if (used.Contains(beam.Id) || !Registry.Types.TryGetValue("BeamColumn." + k, out var type)) continue;
                        var m = new List<Element> { col, beam };
                        try
                        {
                            var ctx = type.Analyze(doc, m); var p = AutoSize.Defaults(type, doc, ctx);
                            if (Check.Blocking(type.Evaluate(ctx, p), p) != null) continue;
                            Flow.Run(doc, type, m, p, null, type.Title); used.Add(beam.Id); Log.Write($"SAMPLE {k} on {Pairs.Where(m)}"); break;
                        }
                        catch (OokException) { }
                        catch (Exception ex) { Log.Write($"SAMPLE {k}: {ex}"); }
                    }
            }
            finally { IgnoreSelection = false; }
            return ConnectionStore.All(doc);
        }

        /// <summary>Developer command "RemoveTest": nodes are built on free beams and deleted the way the button in Connection Templates does it;
        /// the parts have to be gone and the members as before. Rolled back.</summary>
        internal static Result RemoveTest(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; bool quiet = Flow.Quiet; Flow.Quiet = true;
            using (new Unattended(ui))
            using (var tg = new TransactionGroup(doc, "Ook delete test"))
                try
                {
                    tg.Start(); var had = ConnectionStore.All(doc).Select(r => r.Id).ToList();
                    var before = FindPairs(ui).SelectMany(p => new[] { p.col, p.beam }).GroupBy(e => e.Id).ToDictionary(g => g.Key, g => MemberState(g.First()));
                    var recs = Samples(ui).Where(r => !had.Contains(r.Id)).ToList(); int all = recs.Count;
                    var first = recs.Take(2).ToList(); var rest = recs.Skip(2).ToList();
                    foreach (var part in new[] { first, rest })
                    {
                        var (done, failed) = Manager.RemoveRecords(doc, part); var left = ConnectionStore.All(doc);
                        bool ok = done.Count == part.Count && failed.Count == 0 && !left.Any(r => done.Contains(r.Id)) && !part.SelectMany(r => r.Parts).Any(id => doc.GetElement(id) != null)
                            && part.SelectMany(r => r.Members).Distinct().Where(id => !left.Any(r => r.Members.Contains(id))).All(id => !before.TryGetValue(id, out var was) || SameState(was, MemberState(doc.GetElement(id))));
                        Log.Write($"REMOVE {(ok ? "PASS" : "FAIL")}: {done.Count} of {part.Count} deleted ({string.Join(", ", part.Select(r => r.Kind))}), {left.Count - had.Count} of {all} left; {string.Join("; ", failed)}");
                    }
                }
                catch (Exception ex) { Log.Write("REMOVE FAIL: " + ex); }
                finally { Flow.Quiet = quiet; Flow.Warnings.Clear(); tg.RollBack(); }
            return Result.Succeeded;
        }

        /// <summary>Developer command "SwitchTest": the switch "Welds" pressed several times in a 3D view and in a section, a node built while the
        /// welds are off, and the status colours on and off in the open view. Rolled back.</summary>
        internal static Result SwitchTest(UIApplication ui)
        {
            var uidoc = ui.ActiveUIDocument; var doc = uidoc.Document; bool quiet = Flow.Quiet; Flow.Quiet = true;
            using (new Unattended(ui))
            using (var tg = new TransactionGroup(doc, "Ook switch test"))
                try
                {
                    tg.Start(); Samples(ui, 2); var recs = ConnectionStore.All(doc);
                    var rec = recs.First(r => r.Parts.Any(id => Probe.IsWeld(doc.GetElement(id))));
                    var o = new NodeViewOptions { Name = "OOK SWITCH", Scale = 10, Sides = new List<string> { "Front", "Right" }, View3D = true, Rotate = true };
                    NodeViews.Outcome res;
                    using (var t = new Transaction(doc, "views")) { Quiet(t); t.Start(); res = NodeViews.Build(doc, NodeViews.SourceOf(doc, rec.Parts.Select(doc.GetElement).Where(e => e != null), null), o); t.Commit(); }
                    foreach (var v in res.Created.Select(doc.GetElement).OfType<View>())
                    {
                        string State() => new FilteredElementCollector(doc, v.Id).OfClass(typeof(FamilyInstance)).Count(Probe.IsWeld) + " weld(s) visible, " + new FilteredElementCollector(doc, v.Id).OfClass(typeof(Group)).GetElementCount() + " symbol group(s)";
                        Log.Write($"SWITCH {v.ViewType} '{v.Name}': at first {State()}");
                        for (int i = 0; i < 4; i++) { var note = WeldSymbols.Toggle(doc, v); Log.Write($"SWITCH   press {i + 1}: {note}: {State()}"); }
                        if (v is View3D) { WeldSymbols.Toggle(doc, v); int n = ConnectionStore.All(doc).Count; Samples(ui, 3); Log.Write($"SWITCH   {ConnectionStore.All(doc).Count - n} node(s) built with the welds off: {State()}"); }
                    }
                    var a = doc.ActiveView; recs = ConnectionStore.All(doc);
                    Log.Write($"SWITCH colours in '{a.Name}' ({a.ViewType}): can {Status.CanColor(a)}, shown {Status.Shown(doc, a, recs)}");
                    Status.Command(uidoc); Log.Write("SWITCH   check on: shown " + Status.Shown(doc, a, recs));
                    Status.Clear(doc); Log.Write("SWITCH   check off: shown " + Status.Shown(doc, a, recs));
                }
                catch (Exception ex) { Log.Write("SWITCH FAIL: " + ex); }
                finally { Flow.Quiet = quiet; Flow.Warnings.Clear(); tg.RollBack(); }
            return Result.Succeeded;
        }

        /// <summary>The beams of one column, storey by storey (1 m apart or more).</summary>
        internal static IEnumerable<List<(Element col, Element beam)>> Storeys(IEnumerable<(Element col, Element beam)> pairs)
        {
            double At((Element col, Element beam) x)
            {
                var bb = x.col.get_BoundingBox(null); var m = (bb.Min + bb.Max) / 2; var l = ((LocationCurve)x.beam.Location).Curve;
                return new[] { l.GetEndPoint(0), l.GetEndPoint(1) }.OrderBy(q => new XYZ(q.X - m.X, q.Y - m.Y, 0).GetLength()).First().Z;
            }
            var now = new List<(Element, Element)>(); double last = 0;
            foreach (var x in pairs.OrderBy(At))
            {
                if (now.Count > 0 && At(x) - last > U.Ft(1000)) { yield return now; now = new List<(Element, Element)>(); }
                now.Add(x); last = At(x);
            }
            if (now.Count > 0) yield return now;
        }

        /// <summary>Developer command "EachTest": columns of the model with 2 to 4 beams, set beam after beam and built together as CreateEach does it:
        /// only: column ids, "1,2" (else the first four). Every beam gets the first or the rigid recommended subtype, in both orders of the beams, then the flange beams R1. Each run is rolled back.</summary>
        internal static Result EachTest(UIApplication ui, string only = null)
        {
            var doc = ui.ActiveUIDocument.Document; bool quiet = Flow.Quiet; Flow.Quiet = true; IgnoreSelection = true;
            using (new Unattended(ui))
                try
                {
                    var types = Registry.Types.Values.Where(t => t.Kind.StartsWith("BeamColumn.", StringComparison.Ordinal)).ToList();
                    foreach (var g in FindPairs(ui).GroupBy(p => p.col.Id).Where(g => only == null || only.Split(',').Contains(Ids.Value(g.Key).ToString()))
                        .SelectMany(Storeys).Where(g => g.Count > 1 && g.Count < 5).Take(5))
                        foreach (var (name, rigid, turned, r1) in new[] { ("recommended", false, false, false), ("rigid", true, false, false), ("rigid, other order", true, true, false), ("R1 one by one", true, false, true) })
                            using (var tg = new TransactionGroup(doc, "Ook each test"))
                            {
                                tg.Start();
                                var sets = (turned ? Enumerable.Reverse(g) : g).Select(x => (IList<Element>)new List<Element> { x.col, x.beam }).ToList();
                                var keys = sets.Select(m => Pairs.Key(m[0].Id, m[1].Id)).ToList();
                                var ctxs = sets.Select(m =>
                                {
                                    var d = new Dictionary<IConnectionType, object>();
                                    foreach (var t in types.Where(t => !(r1 && t is IAllMembers))) try { d[t] = t.Analyze(doc, m); } catch (OokException) { }
                                    return d;
                                }).ToList();
                                var picks = new Flow.Pick[sets.Count]; var built = Flow.Built(doc, g[0].col.Id);
                                for (int i = 0; i < sets.Count; i++)
                                {
                                    if (picks.Any(p => p != null && p.Beams.Contains(keys[i]))) continue;
                                    var why = new Dictionary<IConnectionType, string>(); var notes = new Dictionary<IConnectionType, string>();
                                    foreach (var kv in ctxs[i]) { Flow.TellBeside(doc, kv.Key, kv.Value, Flow.Others(picks, ctxs, Flow.BeamsOf(kv.Key, kv.Value, sets[i]), built), why, notes); Flow.TellTakesOver(kv.Key, kv.Value, sets[i], picks, notes); }
                                    var fits = ctxs[i].Keys.Where(t => !why.ContainsKey(t)).ToList(); if (fits.Count == 0) continue;
                                    var best = Registry.Recommend?.Invoke(fits.Where(t => !notes.ContainsKey(t)).ToList(), t => ctxs[i][t]) ?? new Dictionary<string, string>();
                                    Log.Write($"EACH   beam {Ids.Value(sets[i][1].Id)}: recommended {string.Join(", ", best.Keys.Select(Registry.Code))}; greyed {string.Join(", ", why.Keys.Select(t => Registry.Code(t.Kind)))}; with a change {string.Join(", ", notes.Keys.Select(t => Registry.Code(t.Kind)))}");
                                    var type = r1 ? fits.FirstOrDefault(t => t.Kind == "BeamColumn.ExtendedEndPlate") : null;
                                    type = type ?? (rigid ? fits.FirstOrDefault(t => best.ContainsKey(t.Kind) && Registry.IsRigid(t)) : null) ?? fits.FirstOrDefault(t => best.ContainsKey(t.Kind)) ?? fits.First();
                                    var p = AutoSize.Defaults(type, doc, ctxs[i][type]); p.Remove(Storage.Templates.Key);
                                    foreach (var c in type.Evaluate(ctxs[i][type], new ParamSet(p)).Where(c => c.Level >= Severity.Warning)) Log.Write($"EACH   {Registry.Code(type.Kind)} {c.Level}: {c.Text}");
                                    var rule = new Storage.ConnTemplate { Kind = type.Kind, Name = "", Values = new ParamSet(p), Auto = new HashSet<string>(type.Fields(doc, ctxs[i][type]).Where(f => f.Kind == FieldKind.Number || f.Kind == FieldKind.Choice).Select(f => f.Key)) };
                                    picks[i] = new Flow.Pick { Type = type, P = p, Beams = Flow.BeamsOf(type, ctxs[i][type], sets[i]).ToList(), Set = true, Rule = rule };
                                }
                                Flow.FitBeside(doc, picks, ctxs, built);
                                var todo = Enumerable.Range(0, sets.Count).Where(i => picks[i] != null).Select(i => (sets[i], picks[i])).ToList();
                                int was = ConnectionStore.All(doc).Count; var (bad, advice, failed) = Flow.BuildEach(doc, todo);
                                var red = ConnectionStore.All(doc).Where(r => r.Members.Count > 0 && r.Members[0] == g[0].col.Id).Select(r => Registry.Code(r.Kind) + " " + r.State.S("status")).ToList();
                                Log.Write($"EACH {(failed == 0 && bad.Count == 0 && ConnectionStore.All(doc).Count - was == todo.Count ? "PASS" : "FAIL")} column {Ids.Value(g[0].col.Id)}, {name}: {string.Join(", ", todo.Select(t => Registry.Code(t.Item2.Type.Kind)))}; {string.Join(", ", red)}; overlaps: {(bad.Count == 0 ? "none" : string.Join(" | ", bad.SelectMany(b => b.Value)))}; advice: {string.Join(" | ", advice)}");
                                tg.RollBack();
                            }
                }
                catch (Exception ex) { Log.Write("EACH FAIL: " + ex); }
                finally { Flow.Quiet = quiet; IgnoreSelection = false; Flow.Warnings.Clear(); Flow.BatchNotes.Clear(); }
            return Result.Succeeded;
        }

        /// <summary>Developer command "SizeTest": plate sizes typed by hand, every subtype on up to 8 member pairs. The lower and upper end of the
        /// range and a size between them must come out exactly as typed, without new failed checks, and twice the same. Nothing is built.</summary>
        internal static Result SizeTest(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; int ok = 0, bad = 0; IgnoreSelection = true; var time = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var seen = new HashSet<string>();
                foreach (var (col, beam) in FindPairs(ui))
                    foreach (var type in Registry.Types.Values)
                    {
                        if (time.Elapsed.TotalSeconds > 150) { Log.Write("SIZE stopped after 150 s"); goto end; }
                        object ctx; try { ctx = type.Analyze(doc, new List<Element> { col, beam }); } catch (OokException) { continue; }
                        if (!seen.Add(type.Kind + "|" + (beam as FamilyInstance)?.Symbol.Id + "|" + (col as FamilyInstance)?.Symbol.Id) || seen.Count(x => x.StartsWith(type.Kind + "|", StringComparison.Ordinal)) > 2) continue;
                        var fields = type.Fields(doc, ctx); var def = AutoSize.Defaults(type, doc, ctx); int Bad(ParamSet p) => type.Evaluate(ctx, new ParamSet(p)).Count(c => c.Level >= Severity.Warning);
                        var a = new AutoSize(fields, v => type.Evaluate(ctx, v)); var auto = new HashSet<string>(fields.Where(f => f.Kind == FieldKind.Number).Select(f => f.Key));
                        foreach (var f in fields.Where(f => f.Inner != null))
                        {
                            var (lo, hi, _, _) = a.Range(def, f, auto); var free = new HashSet<string>(auto); free.Remove(f.Key);
                            foreach (double v in new[] { lo, Math.Round((lo + hi) / 10) * 5, hi }.Distinct())
                            {
                                ParamSet Go() { var w = new ParamSet(def); w.Set(f.Key, v); var r = a.Solve(def, w, free); type.Evaluate(ctx, r); return r; }
                                var p = Go(); var q = Go();
                                bool good = Math.Abs(p.D(f.Key) - v) <= 1 && Bad(p) <= Bad(def) && fields.All(x => p.S(x.Key) == q.S(x.Key));
                                if (good) ok++; else { bad++; Log.Write($"SIZE FAIL {Registry.Code(type.Kind)} {Pairs.Where(new List<Element> { col, beam })}: {f.Label} {U.F(v)} of {U.F(lo)}…{U.F(hi)} → {p.S(f.Key)}, failed checks {Bad(def)} → {Bad(p)}: " + string.Join(" | ", type.Evaluate(ctx, new ParamSet(p)).Where(c => c.Level >= Severity.Warning).Select(c => c.Text))); }
                            }
                            if (type.Kind == "BeamColumn.FlangePlatesWeb") Log.Write($"SIZE {Registry.Code(type.Kind)} {f.Label}: default {def.S(f.Key)}, range {U.F(lo)}…{U.F(hi)}, gap {def.S("gap")}, failed checks {Bad(def)}");
                        }
                    }
            }
            catch (Exception ex) { Log.Write("SIZE FAIL: " + ex); }
            finally { IgnoreSelection = false; }
        end:
            Log.Write($"SIZE result: {ok} right, {bad} wrong, {time.Elapsed.TotalSeconds:0} s");
            return Result.Succeeded;
        }

        internal static List<(Element col, Element beam)> FindPairs(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document;
            if (Pair != null) return new List<(Element, Element)> { (doc.GetElement(Ids.Make(Pair[0])), doc.GetElement(Ids.Make(Pair[1]))) };
            var sel = IgnoreSelection ? new List<Element>() : ui.ActiveUIDocument.Selection.GetElementIds().Select(doc.GetElement).ToList();
            var sc = sel.Where(e => Pairs.IsColumn(e)).ToList();
            var sb = sel.Where(e => Pairs.IsBeam(e)).ToList();
            if (sc.Count == 1 && sb.Count == 1) return new List<(Element, Element)> { (sc[0], sb[0]) };

            var cols = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToList();
            var beams = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().ToList();
            // the same pair finder as mass placement, so the self test also checks it
            return Pairs.ColumnBeam(doc, cols.Concat(beams).ToList()).Select(m => (m[0], m[1])).ToList();
        }

        /// <summary>Vertical framing members as columns (Pairs.IsColumn): two copies of a horizontal I-beam of the model, each with a
        /// vertical member of the widest I framing section at its end, flange and web toward the beam. Rolled back with the test.</summary>
        static List<(Element col, Element beam)> StandingBeams(Document doc, List<(Element col, Element beam)> pairs, Action<string> Line, ref int pass, ref int fail)
        {
            if (Pair != null) return PairVariants(doc, Line, ref fail);
            var res = new List<(Element, Element)>(); var errs = new List<string>();
            try
            {
                Section Sec(Element e) { try { var s = Section.Read(e); return s.Box || s.Channel ? null : s; } catch (Exception) { return null; } }
                var parts = Pairs.Parts(doc);
                var widest = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().OfType<FamilyInstance>()
                    .Where(f => f.Location is LocationCurve lc && lc.Curve is Line && !parts.Contains(Ids.Value(f.Id))).GroupBy(f => Ids.Value(f.Symbol.Id)).Select(g => (g.First().Symbol, s: Sec(g.First())))
                    .Where(x => x.s != null).OrderByDescending(x => x.s.B).FirstOrDefault();
                var src = pairs.FirstOrDefault(x => x.beam.Location is LocationCurve lc && lc.Curve is Line l && Math.Abs(l.Direction.Z) < 1e-4 && Sec(x.beam) != null);
                if (widest.Symbol == null || src.beam == null) { Line("SKIP vertical beams as columns: no horizontal I-beam in the model"); return res; }
                using (var t = new Transaction(doc, "vertical beams"))
                {
                    Quiet(t); t.Start();
                    for (int k = 0; k < 2; k++)
                    {
                        var shift = new XYZ(0, 0, U.Ft(100000)) + XYZ.BasisX * U.Ft(30000 * k); // above the model: nothing is there to join with
                        var beam = doc.GetElement(ElementTransformUtils.CopyElement(doc, src.beam.Id, shift).First());
                        var line = (Line)((LocationCurve)beam.Location).Curve; var end = line.GetEndPoint(0);
                        var up = XYZ.BasisZ * U.Ft(1500);
                        var col = doc.Create.NewFamilyInstance(Autodesk.Revit.DB.Line.CreateBound(end - up, end + up), widest.Symbol, Place.LevelFor(doc, src.beam, end), Autodesk.Revit.DB.Structure.StructuralType.Beam);
                        doc.Regenerate();
                        // turn the section: a flange (k = 0) or the web (k = 1) toward the beam
                        var rot = col.get_Parameter(BuiltInParameter.STRUCTURAL_BEND_DIR_ANGLE); var sec = Sec(col);
                        if (sec == null) { errs.Add("the section of the vertical member was not recognised"); continue; }
                        double want = Math.Atan2(line.Direction.Y, line.Direction.X) + k * Math.PI / 2, now = Math.Atan2(sec.D.Y, sec.D.X);
                        foreach (var turn in new[] { want - now, now - want })
                        {
                            if (Math.Abs(sec.D.CrossProduct(new XYZ(Math.Cos(want), Math.Sin(want), 0)).Z) < 1e-3) break;
                            if (rot == null || rot.IsReadOnly) break;
                            rot.Set(turn); doc.Regenerate(); sec = Sec(col) ?? sec;
                        }
                        Line($"  vertical beam {Ids.Value(col.Id)} ({widest.Symbol.Name}) as a column for a copy of beam {Ids.Value(src.beam.Id)}, {(k == 0 ? "flange" : "web")} side");
                        if (!Pairs.IsColumn(col) || Pairs.IsBeam(col)) errs.Add("a vertical framing member is not taken as a column");
                        if (Pairs.IsColumn(beam) || !Pairs.IsBeam(beam)) errs.Add("a horizontal beam is taken as a column");
                        var found = Pairs.ColumnBeam(doc, new List<Element> { beam, col });
                        if (found.Count != 1 || found[0][0].Id != col.Id || found[0][1].Id != beam.Id) errs.Add($"box selection found {found.Count} pair(s) instead of 1");
                        res.Add((col, beam));
                    }
                    if (t.Commit() != TransactionStatus.Committed) { errs.Add("Revit refused the vertical members"); res.Clear(); }
                }
            }
            catch (Exception ex) { errs.Add("exception: " + ex.Message); Log.Write(ex.ToString()); res.Clear(); }
            if (errs.Count == 0) { pass++; Line("PASS vertical beams are found as columns"); }
            else { fail++; Line("FAIL vertical beams as columns"); foreach (var e in errs) Line("   - " + e); }
            return res;
        }

        static long[] Pair; static Action<ParamSet> Tweak;

        /// <summary>Developer command "PairTest column,beam [flip] [wide] [nodes=R1,T6]": every subtype on one column and beam and on copies of them high above the model:
        /// the column turned by 90°, ending at the beam top, the beam rising, falling and level. flip: the other column top (level instead of inclined);
        /// wide: R4 wider at the column.</summary>
        internal static void PairTest(UIApplication ui, string arg)
        {
            var a = arg.Split(' '); bool flip = a.Contains("flip"), wide = a.Contains("wide"); var nodes = a.FirstOrDefault(x => x.StartsWith("nodes=", StringComparison.Ordinal))?.Substring(6).Split(',');
            Pair = a[0].Split(',').Select(x => long.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            Tweak = p => { if (flip && p.S("capI", null) != null) p.Set("capI", !p.B("capI")); if (wide && p.S("wide", null) != null) p.Set("wide", true); };
            if (nodes != null) Nodes = new HashSet<string>(Registry.Types.Keys.Where(k => nodes.Contains(Registry.Code(k))).Select(k => k.Substring(k.IndexOf('.') + 1)));
            try { Run(ui, false); } finally { Pair = null; Tweak = null; Nodes = null; }
        }

        static List<(Element col, Element beam)> PairVariants(Document doc, Action<string> Line, ref int fail)
        {
            var res = new List<(Element, Element)>(); var col0 = doc.GetElement(Ids.Make(Pair[0])); var beam0 = doc.GetElement(Ids.Make(Pair[1])); int n = 0;
            // a column that stands on levels has no line: its top moves by its offset, and a tube is not turned
            var lines = col0.Location is LocationCurve;
            foreach (var turn in lines ? new[] { false, true } : new[] { false })
                foreach (var atTop in new[] { false, true })
                    foreach (int slope in new[] { 1, -1, 0 })
                        try
                        {
                            using (var t = new Transaction(doc, "test pair"))
                            {
                                Quiet(t); t.Start();
                                var shift = new XYZ(U.Ft(30000 * n++), 0, U.Ft(100000));
                                var col = doc.GetElement(ElementTransformUtils.CopyElement(doc, col0.Id, shift).First()); var beam = doc.GetElement(ElementTransformUtils.CopyElement(doc, beam0.Id, shift).First());
                                var cl = col.Location as LocationCurve; XYZ c0, c1;
                                if (cl != null) { c0 = cl.Curve.GetEndPoint(0); c1 = cl.Curve.GetEndPoint(1); if (c0.Z > c1.Z) (c0, c1) = (c1, c0); }
                                else { c0 = ((LocationPoint)col.Location).Point; c1 = new XYZ(c0.X, c0.Y, GeoUtil.Extents(col, XYZ.Zero, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ).max[2]); }
                                var bl = (LocationCurve)beam.Location; XYZ q0 = bl.Curve.GetEndPoint(0), q1 = bl.Curve.GetEndPoint(1); double Off(XYZ q) => new XYZ(q.X - c0.X, q.Y - c0.Y, 0).GetLength();
                                bool first = Off(q0) < Off(q1); var near = first ? q0 : q1; var far = first ? q1 : q0; double rise = Math.Max(Math.Abs(far.Z - near.Z), far.DistanceTo(near) * 0.08);
                                var far1 = new XYZ(far.X, far.Y, near.Z + slope * rise); bl.Curve = first ? Autodesk.Revit.DB.Line.CreateBound(near, far1) : Autodesk.Revit.DB.Line.CreateBound(far1, near);
                                doc.Regenerate(); double top = GeoUtil.Extents(beam, near, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ).max[2]; if (slope > 0) top -= rise;
                                double end = atTop ? near.Z + top : Math.Max(c1.Z, near.Z + top + U.Ft(1000));
                                if (cl != null) cl.Curve = Autodesk.Revit.DB.Line.CreateBound(c0, new XYZ(c1.X, c1.Y, end));
                                else { var off = col.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM); off.Set(off.AsDouble() + end - c1.Z); }
                                if (turn) { var rot = col.get_Parameter(BuiltInParameter.STRUCTURAL_BEND_DIR_ANGLE); rot.Set(rot.AsDouble() + Math.PI / 2); }
                                if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit refused the copy");
                                Line($"  pair col {Ids.Value(col.Id)} beam {Ids.Value(beam.Id)}: column {(turn ? "turned" : "as drawn")}, {(atTop ? "ends at the beam top" : "goes on above")}, beam {(slope > 0 ? "rises" : slope < 0 ? "falls" : "level")}");
                                res.Add((col, beam));
                            }
                        }
                        catch (Exception ex) { fail++; Line("FAIL test pair: " + ex.Message); }
            return res;
        }

        /// <summary>Generic geometry checks for any connection: parts exist, bolts pass through plates and members,
        /// nothing else overlaps (touching is fine).</summary>
        public static List<string> Verify(Document doc, ConnectionRecord rec, string stage)
        {
            var errs = new List<string>();
            var parts = rec.Parts.Select(doc.GetElement).ToList();
            if (parts.Any(p => p == null)) { errs.Add(stage + ": a part is missing"); return errs; }
            var members = rec.Members.Select(doc.GetElement).ToList();
            bool IsBolt(Element e) => Families.FamilyService.BoltNames.Contains((e as FamilyInstance)?.Symbol.FamilyName);
            var solids = new Dictionary<ElementId, List<Solid>>();
            List<Solid> S(Element e) { if (!solids.TryGetValue(e.Id, out var l)) solids[e.Id] = l = GeoUtil.Solids(e); return l; }
            double Overlap(Element a, Element b)
            {
                double v = 0;
                foreach (var x in S(a)) foreach (var y in S(b))
                    try { var r = Native.Keep(BooleanOperationsUtils.ExecuteBooleanOperation(x, y, BooleanOperationsType.Intersect)); if (r != null) v += r.Volume; } catch { }
                return v * Math.Pow(U.MmPerFt, 3); // mm³
            }
            string N(Element e) => $"{(e as FamilyInstance)?.Symbol.FamilyName ?? e.Name} {Ids.Value(e.Id)}";
            // the weld at the far end of a sloped haunch flange starts at the root under its square end and runs into it: up to a quarter of leg² × length
            double Toe(Element w, Element q) => Probe.IsWeld(w) && !Families.WeldButtFamily.IsButt((w as FamilyInstance).Symbol.FamilyName) && q.get_Parameter(ShopParams.RoleGuid)?.AsString() == PartRole.Haunch
                ? 0.25 * Math.Pow(U.Mm(w.LookupParameter("Leg")?.AsDouble() ?? 0), 2) * U.Mm(w.LookupParameter("Length")?.AsDouble() ?? 0) : 0;
            var all = parts.Concat(members).ToList();
            foreach (var p in parts)
            {
                if (S(p).Count == 0) { errs.Add($"{stage}: {N(p)} has no geometry"); continue; }
                foreach (var q in all)
                {
                    if (q.Id == p.Id || (parts.Contains(q) && Ids.Value(q.Id) < Ids.Value(p.Id))) continue;
                    var v = Overlap(p, q);
                    bool boltPair = IsBolt(p) ^ IsBolt(q);
                    bool bothBolts = IsBolt(p) && IsBolt(q);
                    if (bothBolts) { if (v > 1) errs.Add($"{stage}: bolts overlap {N(p)} / {N(q)}"); continue; }
                    if (boltPair) continue; // checked below
                    // a declared penetration (through plate in a column that cannot be cut): allowed up to its expected volume
                    bool pen = members.Contains(q) && rec.State.S("pen") == Ids.Value(p.Id).ToString() && v <= rec.State.D("penMax");
                    if (v > (Probe.IsWeld(p) || Probe.IsWeld(q) ? 100 : 50) && !pen && !(v <= Math.Max(Toe(p, q), Toe(q, p)))) errs.Add($"{stage}: {N(p)} overlaps {N(q)} by {U.F(v)} mm³");
                }
            }
            // every weld must touch two parts: a line from inside the weld through each of its two faces runs into the part welded there
            // (v92: the haunch of S2m stood 25 mm off its diaphragm and no check saw it)
            // stiffeners of the connections beside it count: P1w is welded to them
            var beside = rec.Members.Count == 0 ? new List<Element>() : ConnectionStore.All(doc).Where(r => r.Id != rec.Id && r.Members.Count > 0 && r.Members[0] == rec.Members[0]).SelectMany(r => r.Parts.Select(doc.GetElement)).Where(Neighbours.Holds).ToList();
            var solidParts = all.Concat(beside).Where(q => !IsBolt(q) && !Probe.IsWeld(q) && !Families.WeldRingFamily.IsRing((q as FamilyInstance)?.Symbol.FamilyName)).ToList();
            var tubes = members.Where(m => { try { return GeoUtil.Cylinders(m, Section.AxisOf(m, out _, out _)).Count(x => x.r > U.Ft(40)) > 1; } catch { return false; } }).Select(m => m.Id).ToList();
            foreach (var w in parts.OfType<FamilyInstance>().Where(Probe.IsWeld))
            {
                var tr = w.GetTransform(); XYZ x = tr.BasisX.Normalize(), y = tr.BasisY.Normalize(), z = tr.BasisZ.Normalize();
                double len = w.LookupParameter("Length")?.AsDouble() ?? 0;
                bool butt = Families.WeldButtFamily.IsButt(w.Symbol.FamilyName);
                double dz = butt ? (w.Symbol.LookupParameter("Gap")?.AsDouble() ?? 0) / 2 : U.Ft((w.LookupParameter("Leg")?.AsInteger() ?? 6) / 4.0);
                double dy = butt ? (w.Symbol.LookupParameter("Thickness")?.AsDouble() ?? 0) / 2 : dz;
                double Gap(XYZ dir, double inside, double ay, double az)   // mm from the weld face to the nearest part, middle of three places
                {
                    var found = new[] { 0.25, 0.5, 0.75 }.Select(k =>
                    {
                        var a = tr.Origin + x * (len * k) + y * ay + z * az; var ln = Line.CreateBound(a, a + dir * (inside + U.Ft(40)));
                        double best = 999;
                        foreach (var q in solidParts) foreach (var so in S(q))
                            try
                            {
                                var r = so.IntersectWithCurve(ln, new SolidCurveIntersectionOptions());
                                for (int i = 0; r != null && i < r.SegmentCount; i++)
                                {
                                    var cs = r.GetCurveSegment(i);
                                    best = Math.Min(best, U.Mm(Math.Min(cs.GetEndPoint(0).DistanceTo(a), cs.GetEndPoint(1).DistanceTo(a)) - inside));
                                }
                            }
                            catch { }
                        return best;
                    }).OrderBy(v => v).ToList();
                    return found[1];
                }
                // a fillet between faces that are not square to each other (sloped beam) bears on one of them at the tip of its leg: probed there too
                double tip = 4 * dz * 0.85, low = 4 * dz * 0.07;
                double g1 = Gap(-z, dz, dy, dz), g2 = butt ? Gap(z, dz, dy, dz) : Gap(-y, dy, dy, dz);
                if (!butt && g1 > 2.5) g1 = Math.Min(g1, Gap(-z, low, tip, low));
                if (!butt && g2 > 2.5) g2 = Math.Min(g2, Gap(-y, low, low, tip));
                double g = Math.Max(g1, g2);
                // a sloped haunch flange has a square end: the groove opens by up to t/2·sinα at half its thickness (α ≤ 35°)
                // a fillet is probed at a quarter of its leg: at a beam sloped by 30° the simple triangle opens by leg / 4 · tan 30° there (legs over 17 mm)
                double root = Math.Max(rec.Members.Any(m => tubes.Contains(m)) ? 4 : 2.5, butt ? 0 : 0.58 * U.Mm(dz));      // a plate beside the axis of a round tube leaves a wedge at its far side
                if (g1 <= root && g <= (butt ? Math.Max(2.5, 0.3 * U.Mm(2 * dy)) : root)) continue;
                string msg = $"{stage}: {N(w)} (L {U.F(U.Mm(len))}) stands {(g > 900 ? "over 40" : U.F(g))} mm off the part it welds";
                errs.Add(msg);
                string V(XYZ q) => $"({q.X:F2} {q.Y:F2} {q.Z:F2})";
                Log.Write($"TEST weld {Ids.Value(w.Id)}: at ({U.F(U.Mm(tr.Origin.X) % 100000)} {U.F(U.Mm(tr.Origin.Y) % 100000)} {U.F(U.Mm(tr.Origin.Z))}), along {V(x)}, legs {V(y)} {V(z)}, gaps {U.F(g1)} / {U.F(g2)}");
            }
            // bolts at Medium and Fine, welds not at Coarse (one of each family)
            foreach (var fi in parts.Where(x => IsBolt(x) || Probe.IsWeld(x)).OfType<FamilyInstance>().GroupBy(x => x.Symbol.FamilyName).Select(x => x.First()))
                if (Families.DetailLevels.Problem(fi, IsBolt(fi)) is string bad) errs.Add($"{stage}: {N(fi)} is {bad}");
            // every bolt must pass through at least two elements (plate + member, or two plates)
            foreach (var b in parts.Where(IsBolt))
            {
                // each of them has the hole of this bolt, and nothing of it is left in the way of the shank
                var cut = new HashSet<ElementId>(InstanceVoidCutUtils.GetElementsBeingCut((FamilyInstance)b));
                int n = all.Count(x => cut.Contains(x.Id));
                if (n < 2) errs.Add($"{stage}: {N(b)} has holes in {n} element(s), expected at least 2");
                var fb = (FamilyInstance)b; double grip = U.Mm(Families.ParamNames.Get(fb, Families.ParamNames.Grip)?.AsDouble() ?? 0), d = U.Mm(Families.FamilyService.TypeLength(fb.Symbol, "d") ?? 0);
                var up = fb.GetTransform().BasisZ.Normalize(); var shank = Probe.Cylinder(((LocationPoint)fb.Location).Point - up * U.Ft(0.5), -up, d / 2 - 0.5, grip - 1);
                var hit = Probe.Hits(doc, shank, parts.Where(x => IsBolt(x)).Select(x => x.Id).ToList()).Where(x => !Erection.Unfinished(doc, rec, x));
                foreach (var x in hit) errs.Add($"{stage}: the shank of {N(b)} runs into {N(x)}: no hole there");
            }
            return errs;
        }
    }
}
