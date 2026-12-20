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
        public static Result Run(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document;
            var rep = new StringBuilder(); int pass = 0, fail = 0, skip = 0;
            void Line(string s) { rep.AppendLine(s); Log.Write("TEST " + s); }

            var pairs = FindPairs(ui);
            Line($"Self test: {pairs.Count} column-beam pair(s), {Registry.Types.Count} connection type(s)");
            Flow.Quiet = true;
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

                    foreach (var (col, beam) in pairs)
                        foreach (var type in Registry.Types.Values)
                        {
                            var name = $"{type.Kind} col {Ids.Value(col.Id)} beam {Ids.Value(beam.Id)}";
                            var members = new List<Element> { col, beam };
                            object ctx;
                            try { ctx = type.Analyze(doc, members); }
                            catch (OokException ex) { skip++; Line($"SKIP {name}: {ex.Message}"); continue; }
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
                                errs.AddRange(Flow.Warnings.Select(w => "create: " + w));
                                errs.AddRange(Verify(doc, rec, "create"));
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
                            if (errs.Count == 0) { pass++; Line($"PASS {name}"); }
                            else { fail++; Line($"FAIL {name}"); foreach (var e in errs) Line("   - " + e); }
                        }
                }
                finally { Flow.Quiet = false; tg.RollBack(); }
            }
            Line($"Result: {pass} passed, {fail} failed, {skip} not applicable. Model unchanged.");
            TaskDialog.Show("Ook self test", rep.ToString());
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
            var sel = ui.ActiveUIDocument.Selection.GetElementIds().Select(doc.GetElement).ToList();
            bool IsCat(Element e, BuiltInCategory c) => e?.Category != null && Ids.Value(e.Category.Id) == (long)c;
            var sc = sel.Where(e => IsCat(e, BuiltInCategory.OST_StructuralColumns)).ToList();
            var sb = sel.Where(e => IsCat(e, BuiltInCategory.OST_StructuralFraming)).ToList();
            if (sc.Count == 1 && sb.Count == 1) return new List<(Element, Element)> { (sc[0], sb[0]) };

            var cols = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().ToList();
            var beams = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().ToList();
            var res = new List<(Element, Element)>();
            foreach (var b in beams)
            {
                if (!(b.Location is LocationCurve lc)) continue;
                foreach (var end in new[] { lc.Curve.GetEndPoint(0), lc.Curve.GetEndPoint(1) })
                    foreach (var c in cols)
                    {
                        var bb = c.get_BoundingBox(null); if (bb == null) continue;
                        var tol = U.Ft(600);
                        if (end.X > bb.Min.X - tol && end.X < bb.Max.X + tol && end.Y > bb.Min.Y - tol && end.Y < bb.Max.Y + tol && end.Z > bb.Min.Z && end.Z < bb.Max.Z)
                            res.Add((c, b));
                    }
            }
            return res.Distinct().ToList();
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
                    if (v > 50) errs.Add($"{stage}: {N(p)} overlaps {N(q)} by {U.F(v)} mm³");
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
