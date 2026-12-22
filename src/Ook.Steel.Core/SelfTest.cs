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
        static void Quiet(Transaction t)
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
                    try { var ctx = type.Analyze(doc, m); if (!type.Evaluate(ctx, type.Defaults(doc, ctx)).Any(c => c.Level == Severity.Error)) use.Add((m, ctx)); }
                    catch (OokException) { }
                    if (use.Count == 3) break;
                }
                if (use.Count < 2) { Line("SKIP templates: fewer than 2 pairs fit a fin plate"); return; }
                var fields = type.Fields(doc, use[0].ctx);
                var t = new ConnTemplate { Kind = kind, Name = "TEST-1", Values = new ParamSet() };
                var d0 = type.Defaults(doc, use[0].ctx);
                foreach (var f in fields.Where(f => f.Kind != FieldKind.Info)) t.Values[f.Key] = d0.S(f.Key);
                foreach (var f in fields.Where(f => f.Kind == FieldKind.Number)) t.Auto.Add(f.Key);
                using (var tr = new Transaction(doc, "template")) { tr.Start(); Templates.Save(doc, t); tr.Commit(); }
                if (Templates.Find(doc, kind, "TEST-1") == null) errs.Add("template not found after saving");
                var ids = new List<string>();
                foreach (var (m, ctx) in use) ids.Add(Flow.Run(doc, type, m, t.Resolve(type.Defaults(doc, ctx)), null, type.Title).Id);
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
                    var (done, skipped) = Manager.ReplaceRecords(doc, rest, ep, null);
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

        /// <summary>true for a run from the command file: always the whole model, whatever is selected.</summary>
        public static bool IgnoreSelection;
        public static Result Run(UIApplication ui) => Run(ui, true);

        /// <summary>show = false: run from the command file (no dialog; results only in the log).</summary>
        public static Result Run(UIApplication ui, bool show)
        {
            var doc = ui.ActiveUIDocument.Document;
            var rep = new StringBuilder(); int pass = 0, fail = 0, skip = 0; bool stopped = false;
            void Line(string s) { rep.AppendLine(s); Log.Write("TEST " + s); }

            var pairs = FindPairs(ui);
            Line($"Self test: {pairs.Count} column-beam pair(s), {Registry.Types.Count} connection type(s)");
            int step = 0, steps = pairs.Count * Registry.Types.Count;
            Flow.Quiet = true;
            using (var progress = new UI.TestProgress(steps))
            using (var tg = new TransactionGroup(doc, "Ook self test"))
            {
                tg.Start();
                try
                {
                    // the same family preparation as a real build (incl. freeing the bolt length parameter); rolled back with the test
                    try
                    {
                        Families.FamilyService.PrepareStandard(doc, true);
                        var bolt = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                            .FirstOrDefault(x => Families.FamilyService.BoltNames.Contains(x.Symbol.FamilyName));
                        var np = bolt?.LookupParameter(Families.FamilyService.BoltNominalParam);
                        Line($"Families ready; bolt '{Families.FamilyService.BoltNominalParam}' " + (np == null ? "not checked (no bolts in the model)" : np.IsReadOnly ? "is still READ-ONLY" : "is writable"));
                        if (np != null && np.IsReadOnly) fail++;
                    }
                    catch (Exception ex) { fail++; Line("FAIL family preparation: " + ex.Message); }

                    // existing connections on the test beams are removed first (rolled back with the test), so the test builds on bare members
                    foreach (var beamId in pairs.Select(x => x.Item2.Id).Distinct())
                        foreach (var cid in ConnectionStore.ConnectionsOfMember(doc, beamId))
                        {
                            var old = ConnectionStore.Load(doc, cid);
                            if (old == null || !Registry.Types.TryGetValue(old.Kind, out var ot)) continue;
                            using (var t = new Transaction(doc, "remove existing")) { t.Start(); ot.Restore(doc, old); Flow.DeleteParts(doc, old); t.Commit(); }
                            Line($"Existing connection {old.Kind} on beam {Ids.Value(beamId)} removed for the test (restored afterwards)");
                        }

                    // the Stop button, or "ook-stop.txt" next to the log, stops the test between two connections (Revit takes no commands while it runs)
                    var stopFile = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Log.PathName), "ook-stop.txt");
                    if (System.IO.File.Exists(stopFile)) System.IO.File.Delete(stopFile); // left from an earlier run
                    foreach (var (col, beam) in pairs)
                        foreach (var type in Registry.Types.Values)
                        {
                            if (stopped) break;
                            progress.Report(step, $"{step * 100 / Math.Max(1, steps)} %   ✔ {pass}   ✖ {fail}"); step++;
                            if (progress.StopRequested || System.IO.File.Exists(stopFile)) { stopped = true; System.IO.File.Delete(stopFile); Line("STOPPED on request, the rest is not tested"); break; }
                            if (!col.IsValidObject || !beam.IsValidObject) { skip++; Line("SKIP: a member of the pair is no longer in the model"); break; }
                            var name = $"{type.Kind} col {Ids.Value(col.Id)} beam {Ids.Value(beam.Id)}";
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
                                    made = mm.Last().Id; madeAll = mm.Skip(members.Count).Select(e => e.Id).ToList(); members = mm;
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
                                var p = type.Defaults(doc, ctx);
                                var checks = type.Evaluate(ctx, p);
                                foreach (var c in checks.Where(c => c.Level == Severity.Error)) errs.Add("default check: " + c.Text);
                                foreach (var c in checks.Where(c => c.Level == Severity.Warning)) Line($"  note {name}: {c.Text}");
                                var beamState = MemberState(beam);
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
                                    using (var t = new Transaction(doc, "weld symbols"))
                                    {
                                        t.Start();
                                        foreach (var v in views) { int k = WeldSymbols.Update(doc, v, symErr); drawn += k; if (k > 0) nv++; }
                                        t.Commit();
                                    }
                                    Log.Write($"TEST   weld symbols {name}: {drawn} weld(s) drawn in {nv} of {views.Count} views");
                                    errs.AddRange(symErr.Select(x => "weld symbols: " + x));
                                }
                                var rec2 = Flow.Run(doc, type, members, p, ConnectionStore.Load(doc, rec.Id), type.Title);
                                errs.AddRange(Verify(doc, rec2, "rebuild"));
                                if (rec2.Parts.Count != rec.Parts.Count) errs.Add($"rebuild: {rec2.Parts.Count} parts instead of {rec.Parts.Count}");
                                using (var t = new Transaction(doc, "delete"))
                                {
                                    t.Start();
                                    var r = ConnectionStore.Load(doc, rec2.Id);
                                    type.Restore(doc, r); Flow.DeleteParts(doc, r); t.Commit();
                                }
                                if (rec2.Parts.Any(id => doc.GetElement(id) != null)) errs.Add("delete: parts left in the model");
                                var after = MemberState(beam);
                                if (after != beamState) errs.Add($"delete: beam not restored ({beamState} -> {after})");
                            }
                            catch (Exception ex) { errs.Add("exception: " + ex.Message); Log.Write(ex.ToString()); }
                            if (made != null)
                                try { using (var t = new Transaction(doc, "test members")) { Quiet(t); t.Start(); doc.Delete(madeAll.Count > 0 ? madeAll : new List<ElementId> { made }); t.Commit(); } }
                                catch (Exception ex) { Log.Write("Test members delete: " + ex.Message); }
                            if (errs.Count == 0) { pass++; Line($"PASS {name}"); }
                            else { fail++; Line($"FAIL {name}"); foreach (var e in errs) Line("   - " + e); }
                        }
                    if (!stopped) TemplateTest(doc, pairs, Line, ref pass, ref fail);
                }
                finally { Flow.Quiet = false; tg.RollBack(); }
            }
            Line($"Result: {pass} passed, {fail} failed, {skip} not applicable. " + (stopped ? "STOPPED before the end. " : "") + "Model unchanged.");
            if (show) TaskDialog.Show("Ook self test", rep.ToString());
            return fail == 0 ? Result.Succeeded : Result.Failed;
        }

        static string MemberState(Element beam)
        {
            var fi = beam as FamilyInstance; var lc = beam.Location as LocationCurve;
            string ext(BuiltInParameter b) => U.F(U.Mm(fi?.get_Parameter(b)?.AsDouble() ?? 0));
            return $"ext {ext(BuiltInParameter.START_EXTENSION)}/{ext(BuiltInParameter.END_EXTENSION)} line {Log.P(lc?.Curve.GetEndPoint(0))}-{Log.P(lc?.Curve.GetEndPoint(1))}";
        }

        static List<(Element col, Element beam)> FindPairs(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document;
            var sel = IgnoreSelection ? new List<Element>() : ui.ActiveUIDocument.Selection.GetElementIds().Select(doc.GetElement).ToList();
            bool IsCat(Element e, BuiltInCategory c) => e?.Category != null && Ids.Value(e.Category.Id) == (long)c;
            var sc = sel.Where(e => IsCat(e, BuiltInCategory.OST_StructuralColumns)).ToList();
            var sb = sel.Where(e => IsCat(e, BuiltInCategory.OST_StructuralFraming)).ToList();
            if (sc.Count == 1 && sb.Count == 1) return new List<(Element, Element)> { (sc[0], sb[0]) };

            var cols = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToList();
            var beams = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().ToList();
            // the same pair finder as mass placement, so the self test also checks it
            return Pairs.ColumnBeam(doc, cols.Concat(beams).ToList()).Select(m => (m[0], m[1])).ToList();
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
                    try { var r = BooleanOperationsUtils.ExecuteBooleanOperation(x, y, BooleanOperationsType.Intersect); if (r != null) v += r.Volume; } catch { }
                return v * Math.Pow(U.MmPerFt, 3); // mm³
            }
            string N(Element e) => $"{(e as FamilyInstance)?.Symbol.FamilyName ?? e.Name} {Ids.Value(e.Id)}";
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
                    if (v > 50 && !pen) errs.Add($"{stage}: {N(p)} overlaps {N(q)} by {U.F(v)} mm³");
                }
            }
            // every bolt must pass through at least two elements (plate + member, or two plates)
            foreach (var b in parts.Where(IsBolt))
            {
                int n = all.Where(x => !IsBolt(x)).Count(x => Overlap(b, x) > 1);
                if (n < 2) errs.Add($"{stage}: {N(b)} passes through {n} element(s), expected at least 2");
            }
            return errs;
        }
    }
}
