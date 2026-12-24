using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Developer command "RecommendTest [min=20]" (Pavel 2026-12-24: a careful look at the recommended nodes, their sizes and whether they work). For one beam of
    /// every kind in the model (column section, side, slope), with its own section and with sections from small to large: the recommended types with the
    /// reason, their default sizes, every remark of the checks, and what the check after a build finds. Rolled back; the results go to "recommend.log".
    /// </summary>
    static partial class ComboTest
    {
        public static void Recommended(UIApplication ui, string arg)
        {
            var doc = ui.ActiveUIDocument.Document; string dir = Path.GetDirectoryName(Log.PathName), file = Path.Combine(dir, "recommend.log"), stop = Path.Combine(dir, "ook-stop.txt");
            double limit = arg.Split(' ').Where(x => x.StartsWith("min=", StringComparison.Ordinal)).Select(x => double.Parse(x.Substring(4))).DefaultIfEmpty(20).First();
            if (File.Exists(stop)) File.Delete(stop);
            void Say(string s) => File.AppendAllText(file, s + Environment.NewLine);
            var time = System.Diagnostics.Stopwatch.StartNew(); bool quiet = Flow.Quiet; Flow.Quiet = true; SelfTest.IgnoreSelection = true; SelfTest.RunNo++; int n = 0, bad = 0; Action<string> report = null; Func<FamilySymbol, double> Mark = null;
            Say($"=== RecommendTest {arg} {DateTime.Now:HH:mm:ss}");
            using (new Unattended(ui))
            using (var win = new UI.ProgressWindow((int)(limit * 60), "Ook self test"))
            using (var all = new TransactionGroup(doc, "Ook recommended"))
                try
                {
                    bool Over() => win.StopRequested || File.Exists(stop) || time.Elapsed.TotalMinutes > limit;
                    report = t => win.Report((int)time.Elapsed.TotalSeconds, t);
                    all.Start(); Families.FamilyService.PrepareStandard(doc, true); Families.CutterFamily.Ensure(doc);
                    string Family(Element e) => (e as FamilyInstance)?.Symbol?.Family?.Name ?? "";
                    var seen = new HashSet<string>(); var kinds = new List<(Element col, Element beam, string key)>();
                    var busy = Pairs.Connected(doc); foreach (var (col, beam) in SelfTest.FindPairs(ui).Where(x => !busy.Contains(Pairs.Key(x.col.Id, x.beam.Id))))
                    {
                        double a = Angle(col, beam, out var s, out _); string side = Family(col) + "|" + Math.Round(a % 180) + "|" + Family(beam) + "|" + Math.Round(s);
                        if (seen.Add(side + TypeName(col) + TypeName(beam))) kinds.Add((col, beam, side));
                    }
                    foreach (var k in kinds) { if (Over()) break; One(k.col, k.beam, "MODEL"); }
                    // other sections, once for every kind of column, side, beam and slope
                    foreach (var k in kinds.GroupBy(x => x.key).Select(g => g.First()))
                        foreach (var ct in Range(k.col, 200, 250, 300, 400, 500))
                            foreach (var bt in Range(k.beam, 160, 200, 300, 400, 500, 600, 700, 900))
                            {
                                if (Over()) { Say("NOT DONE"); goto end; }
                                if (Mark((FamilySymbol)doc.GetElement(bt)) > 2.5 * Mark((FamilySymbol)doc.GetElement(ct))) continue;   // no such pairs in practice
                                using (var tg = new TransactionGroup(doc, "Ook sizes"))
                                {
                                    tg.Start(); bool ok = false;
                                    using (var t = new Transaction(doc, "sizes"))
                                    {
                                        SelfTest.Quiet(t); t.Start();
                                        try { Change(k.col, ct); Change(k.beam, bt); doc.Regenerate(); ok = t.Commit() == TransactionStatus.Committed; }
                                        catch (Exception ex) { Say("SKIP " + ex.Message); if (t.HasStarted() && !t.HasEnded()) t.RollBack(); }
                                    }
                                    if (ok) One(doc.GetElement(k.col.Id), doc.GetElement(k.beam.Id), "SIZE");
                                    tg.RollBack();
                                }
                            }
                    end:;
                }
                catch (Exception ex) { Say("BROKEN: " + ex); }
                finally { if (all.HasStarted() && !all.HasEnded()) all.RollBack(); Flow.Quiet = quiet; SelfTest.IgnoreSelection = false; Flow.Warnings.Clear(); Flow.BatchNotes.Clear(); }
            Say($"=== DONE RecommendTest: {n} connections, {bad} with errors, {time.Elapsed.TotalMinutes:0.0} min");

            void Change(Element e, ElementId t) { if (((FamilyInstance)e).Symbol.Id != t) { if (doc.GetElement(t) is FamilySymbol s && !s.IsActive) s.Activate(); e.ChangeTypeId(t); } }

            List<ElementId> Range(Element e, params int[] marks)
            {
                double Size(FamilySymbol s) { var m = System.Text.RegularExpressions.Regex.Match(s.Name, @"\d+([.,]\d+)?"); double v = m.Success ? double.Parse(m.Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) : 0; return v < 101 && !s.Name.Any(ch => "xх*×".IndexOf(ch) >= 0) ? v * 10 : v; }
                Mark = Size;
                var types = ((FamilyInstance)e).Symbol.Family.GetFamilySymbolIds().Select(doc.GetElement).OfType<FamilySymbol>().OrderBy(s => s.Name).ToList();
                return marks.Select(m => types.OrderBy(s => Math.Abs(Size(s) - m)).First()).Where(s => Size(s) >= 100).Select(s => s.Id).Distinct().ToList();
            }

            void One(Element col, Element beam, string head)
            {
                double a = Angle(col, beam, out var slope, out _);
                Say($"{head} column {TypeName(col)}, beam {TypeName(beam)}, at {U.F(Math.Round(a))}°, slope {U.F(Math.Round(slope, 1))}° ({Ids.Value(col.Id)} {Ids.Value(beam.Id)})");
                var m = new List<IList<Element>> { new List<Element> { col, beam } }; var ctxs = Analyse(doc, m); var none = new List<(IConnectionType, object, ParamSet)>();
                // greyed ones are told too when nothing is left to recommend
                var list = Offered(doc, 0, new Flow.Pick[1], ctxs, m, none, true); var why = Registry.Recommend(list, t => ctxs[0][t]);
                if (!list.Any(Registry.IsRigid)) Say("  no rigid type"); if (list.All(Registry.IsRigid)) Say("  no pinned type");
                foreach (var type in list)
                {
                    var ctx = ctxs[0][type]; var pick = Choose(doc, type, ctx, m[0]); var p = pick.P; n++;
                    var checks = type.Evaluate(ctx, p).Where(c => c.Level >= Severity.Warning).Select(c => $"{(c.Level == Severity.Error ? "ERROR" : "warn")} {c.Text}").ToList();
                    Say($"  {Code(type)} [{(why.TryGetValue(type.Kind, out var w) ? w : "")}] " + string.Join(" ", type.Fields(doc, ctx).Where(f => f.Kind != FieldKind.Info || f.Key.StartsWith("info_", StringComparison.Ordinal) && f.Key != "info_members").Select(f => $"{f.Key}={p.S(f.Key)}")).Replace("\n", " / "));
                    foreach (var c in checks) Say("    " + c);
                    using (var tg = new TransactionGroup(doc, "Ook build"))
                    {
                        tg.Start(); Flow.Warnings.Clear(); Flow.BatchNotes.Clear(); var was = new HashSet<string>(ConnectionStore.All(doc).Select(r => r.Id));
                        var (wrong, _, _) = Flow.BuildEach(doc, new List<(IList<Element>, Flow.Pick)> { (m[0], pick) });
                        var text = Judge(doc, was, wrong.Values.SelectMany(x => x).ToList(), true, out bool good); if (!good) { bad++; Say("    BUILD" + text); }
                        foreach (var r in ConnectionStore.All(doc).Where(r => !was.Contains(r.Id)))
                            if (Status.Of(r) == Severity.Warning) Say("    after: " + r.State.S("status.notes").Replace("\n", " ¦ "));
                        foreach (var x in Flow.Warnings.Concat(Flow.BatchNotes).Distinct()) Say("    note: " + x.Replace("\n", " "));
                        tg.RollBack();
                    }
                }
                report($"{n}   ✖ {bad}");
            }
        }
    }
}
