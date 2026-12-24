using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>Times of the steps of a build, only while a test asks for them. A step inside another one counts in both.</summary>
    static class Prof
    {
        internal static Dictionary<string, (int n, double ms)> Times;
        sealed class Lap : IDisposable
        {
            readonly string _name; readonly Stopwatch _clock = Stopwatch.StartNew();
            public Lap(string name) { _name = name; }
            public void Dispose() { if (Times == null) return; Times.TryGetValue(_name, out var t); Times[_name] = (t.n + 1, t.ms + _clock.Elapsed.TotalMilliseconds); }
        }
        internal static IDisposable Step(string name) => Times == null ? null : new Lap(name);
    }

    /// <summary>Developer command "MassTest [n=60] [min=6] [kind=FinPlate,ExtendedEndPlate]" (Pavel 2026-12-24: what is slow when many equal nodes are placed). A free column
    /// and beam of the model are copied n times beside the model, the connections are built as mass placement does it, then one more connection is built
    /// alone, all are rebuilt, checked and deleted. Everything is rolled back; the times go to "mass.log" beside the log.</summary>
    static class MassTest
    {
        public static void Run(UIApplication ui, string arg)
        {
            var doc = ui.ActiveUIDocument.Document; var a = arg.Split(' '); string Opt(string k) => a.FirstOrDefault(x => x.StartsWith(k + "=", StringComparison.Ordinal))?.Substring(k.Length + 1);
            int n = int.TryParse(Opt("n"), out var v) ? v : 60; double limit = double.TryParse(Opt("min"), out var m) ? m : 6; var kinds = (Opt("kind") ?? "FinPlate,ExtendedEndPlate").Split(',');
            var file = Path.Combine(Path.GetDirectoryName(Log.PathName), "mass.log"); void Say(string s) => File.AppendAllText(file, DateTime.Now.ToString("HH:mm:ss ") + s + Environment.NewLine);
            Say("=== MassTest " + arg + ", view " + doc.ActiveView.Name + " " + doc.ActiveView.ViewType); bool quiet = Flow.Quiet;
            if (arg.Contains("storeys")) { using (new Unattended(ui)) try { Storeys(); } catch (Exception ex) { Say("BROKEN: " + ex); } }
            else using (new Unattended(ui))
                foreach (var kind in kinds)
                    try { One("BeamColumn." + kind); } catch (Exception ex) { Say("BROKEN " + kind + ": " + ex); } finally { Flow.Quiet = quiet; Flow.Batch = false; Prof.Times = null; Flow.Warnings.Clear(); Flow.BatchNotes.Clear(); }
            Say("=== DONE");
            if (arg.Contains("storeys")) return;

            void One(string kind)
            {
                var type = Registry.Types[kind]; var busy = Pairs.Connected(doc); var total = Stopwatch.StartNew();
                List<Element> first = null; ParamSet sizes = null;
                foreach (var (c, b) in SelfTest.FindPairs(ui).Where(p => !busy.Contains(Pairs.Key(p.col.Id, p.beam.Id))))
                    try { var l = new List<Element> { c, b }; var ctx = type.Analyze(doc, l); var p = AutoSize.Defaults(type, doc, ctx); if (Check.Blocking(type.Evaluate(ctx, p), p) == null) { first = l; sizes = p; break; } }
                    catch (OokException) { }
                if (first == null) { Say(kind + ": no place"); return; }
                Say($"--- {kind}, {n} places like {Pairs.Where(first)}");
                using (var tg = new TransactionGroup(doc, "Ook mass test"))
                {
                    tg.Start();
                    try
                    {
                        var sets = new List<IList<Element>>(); var clock = Stopwatch.StartNew();
                        using (var t = new Transaction(doc, "Ook: members"))
                        {
                            SelfTest.Quiet(t); t.Start(); int side = (int)Math.Ceiling(Math.Sqrt(n + 1));
                            for (int i = 0; i <= n; i++)
                            {
                                var ids = ElementTransformUtils.CopyElements(doc, first.Select(e => e.Id).ToList(), new XYZ(U.Ft(200000 + 20000 * (i % side)), U.Ft(20000 * (i / side)), 0)).Select(doc.GetElement).ToList();
                                sets.Add(new List<Element> { ids.First(e => e.GetTypeId() == first[0].GetTypeId() && Pairs.Fits(e, BuiltInCategory.OST_StructuralColumns)), ids.First(e => e.GetTypeId() == first[1].GetTypeId() && !Pairs.Fits(e, BuiltInCategory.OST_StructuralColumns)) });
                            }
                            t.Commit();
                        }
                        Say($"members copied: {clock.Elapsed.TotalSeconds:0.0} s"); var recs = new List<ConnectionRecord>();
                        void Lap(string what, Action act)
                        {
                            Prof.Times = new Dictionary<string, (int, double)>(); clock.Restart(); act(); double s = clock.Elapsed.TotalSeconds;
                            Say($"{what}: {s:0.0} s"); foreach (var kv in Prof.Times.OrderByDescending(x => x.Value.ms)) Say($"      {kv.Key}: {kv.Value.ms / 1000:0.00} s, {kv.Value.n} times"); Prof.Times = null;
                        }
                        Lap("analysis of all types, like the window", () => { using (Measure()) foreach (var ty in Registry.Types.Values) foreach (var s in sets.Take(n)) try { ty.Analyze(doc, s); } catch (OokException) { } });
                        Lap("types of the project for the selection", () => NodeTypes.Suitable(doc, sets.Take(n).ToList()));
                        Flow.Quiet = false; Flow.Batch = true; int ten = Math.Max(1, n / 4); bool Over() => total.Elapsed.TotalMinutes > limit;
                        using (var one = new TransactionGroup(doc, "Ook: build many"))
                        {
                            one.Start();
                            Lap("all built", () =>
                            {
                                var part = Stopwatch.StartNew();
                                using (NodeTypes.Hold(doc))
                                    for (int i = 0; i < n && !Over(); i++)
                                    {
                                        try { recs.Add(Flow.Run(doc, type, sets[i], new ParamSet(sizes), null, type.Title)); } catch (Exception ex) { Say("not built: " + ex.Message); }
                                        if ((i + 1) % ten == 0) { Say($"   {i + 1} built, the last {ten} at {part.Elapsed.TotalMilliseconds / ten:0} ms each"); part.Restart(); }
                                    }
                            });
                            Lap("weld symbols of the view", () => WeldSymbols.Refresh(doc, doc.ActiveView));
                            one.Assimilate();
                        }
                        Flow.Batch = false; Flow.Quiet = true; NodeTypes.Testing = true;
                        try
                        {
                            Lap("one more alone", () => Flow.Run(doc, type, sets[n], new ParamSet(sizes), null, type.Title));
                            Lap("types of the project for one place", () => NodeTypes.Suitable(doc, new List<IList<Element>> { sets[0] }));
                            if (!Over()) Lap("a quarter rebuilt", () => Flow.RebuildMany(doc, type, recs.Take(ten).Select(r => ConnectionStore.Load(doc, r.Id)).ToList(), new ParamSet(sizes)));
                            Lap("all checked", () => { using (var t = new Transaction(doc, "Ook: check")) { t.Start(); using (Measure()) foreach (var r in ConnectionStore.All(doc)) Status.Recheck(doc, r); t.RollBack(); } });
                            // the same nodes made by Revit's own Copy, beams and column with all parts: what stays of the cuts, and how long it takes
                            {
                                var r0 = ConnectionStore.Load(doc, recs[1].Id); var own = r0.Members.Concat(r0.Parts).Distinct().ToList(); var made = new List<ElementId>(); double Vol(Element e) => Geometry.GeoUtil.Solids(e).Sum(x => x.Volume) * 28316.8;
                                using (var tc = new TransactionGroup(doc, "Ook: copies"))
                                {
                                    tc.Start();
                                    Lap(ten + " nodes copied with Revit, one by one", () => { using (var t = new Transaction(doc, "copies")) { SelfTest.Quiet(t); t.Start(); for (int i = 0; i < ten; i++) made = ElementTransformUtils.CopyElements(doc, own, new XYZ(0, U.Ft(400000 + 20000 * i), 0)).ToList(); t.Commit(); } });
                                    Say($"      {own.Count} elements copied to {made.Count}; volumes before: {string.Join(" ", own.Select(id => $"{Vol(doc.GetElement(id)):0.0}"))}; copies: {string.Join(" ", made.Select(id => $"{Vol(doc.GetElement(id)):0.0}"))}");
                                    tc.RollBack();
                                }
                            }
                            Lap("one connection read", () => ConnectionStore.Load(doc, recs[0].Id));
                            if (!Over()) Lap("a quarter deleted", () => Manager.RemoveRecords(doc, recs.Take(ten).Select(r => ConnectionStore.Load(doc, r.Id)).ToList()));
                        }
                        finally { NodeTypes.Testing = false; }
                    }
                    finally { tg.RollBack(); }
                }
            }
            // columns drawn storey by storey: a beam at the joint of two columns, the members selected in both orders
            void Storeys()
            {
                foreach (var (c, b) in SelfTest.FindPairs(ui).Where(p => p.col is FamilyInstance && Pairs.Fits(p.col, BuiltInCategory.OST_StructuralColumns) && !Pairs.IsVerticalFraming(p.col)).GroupBy(p => p.col.GetTypeId()).Select(g => g.First()))
                    using (var tg = new TransactionGroup(doc, "Ook storeys"))
                    {
                        tg.Start();
                        try
                        {
                            var bb = c.get_BoundingBox(null); double h = bb.Max.Z - bb.Min.Z; var line = (Line)((LocationCurve)b.Location).Curve; Element lower, upper, beam;
                            using (var t = new Transaction(doc, "members"))
                            {
                                SelfTest.Quiet(t); t.Start(); Element Copy(Element e, double z) => doc.GetElement(ElementTransformUtils.CopyElement(doc, e.Id, new XYZ(U.Ft(200000), 0, z)).First());
                                lower = Copy(c, 0); upper = Copy(c, h); double end = line.GetEndPoint(0).DistanceTo((bb.Min + bb.Max) / 2) < line.GetEndPoint(1).DistanceTo((bb.Min + bb.Max) / 2) ? line.GetEndPoint(0).Z : line.GetEndPoint(1).Z; beam = Copy(b, bb.Max.Z - end); t.Commit();
                            }
                            string Name(Element e) => e.Id == lower.Id ? "lower" : e.Id == upper.Id ? "upper" : "?"; var bz = beam.get_BoundingBox(null); double top = U.Mm(bz.Max.Z - bb.Max.Z);
                            foreach (var sel in new[] { new List<Element> { lower, upper, beam }, new List<Element> { upper, lower, beam } })
                            {
                                var found = Pairs.ColumnBeam(doc, sel); string s = string.Join(", ", found.Select(f => Name(f[0]) + ", types that fit " + Registry.Types.Values.Count(ty => { try { ty.Analyze(doc, f); return true; } catch (OokException) { return false; } })));
                                Say($"storeys {doc.GetElement(c.GetTypeId()).Name}, beam top {top:0} mm over the joint, order {Name(sel[0])} first: {found.Count} place(s): {s}");
                            }
                        }
                        catch (Exception ex) { Say("storeys: " + ex.Message); }
                        finally { tg.RollBack(); }
                    }
            }
            IDisposable Measure() => Geometry.Measure.Scope(doc);
        }
    }
}
