using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>Developer command "TypesTest": node types and corrections made by hand, through the calls that the windows use. Two places with the same
    /// sections and a place with several beams are taken from the model. Everything is rolled back; lines "TYPES PASS / FAIL" go to the log.</summary>
    static class TypesTest
    {
        public static Result Run(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; bool quiet = Flow.Quiet; Flow.Quiet = true; NodeTypes.Testing = true; int pass = 0, fail = 0;
            void Say(string what, bool ok, string note = "") { if (ok) pass++; else fail++; Log.Write($"TYPES {(ok ? "PASS" : "FAIL")} {what}" + (note == "" ? "" : ": " + note)); }
            string Name(ConnectionRecord r) => ConnectionStore.Load(doc, r.Id)?.Params.S(NodeTypes.TypeKey) ?? "(lost)";
            ConnectionRecord Now(ConnectionRecord r) => ConnectionStore.Load(doc, r.Id);
            void Do(string name, Action a) { using (var t = new Transaction(doc, name)) { Flow.Begin(t); a(); Flow.Commit(t); } }
            void Step(string what, Action a) { try { a(); } catch (Exception ex) { Say(what, false, ex.Message); if (!(ex is OokException)) Log.Write(ex.ToString()); } }
            using (new Unattended(ui))
                try
                {
                    var parts = Pairs.Parts(doc); var busy = Pairs.Connected(doc);
                    var free = SelfTest.FindPairs(ui).Where(p => !busy.Contains(Pairs.Key(p.col.Id, p.beam.Id))).ToList();
                    foreach (var kind in new[] { "BeamColumn.FinPlate", "BeamColumn.ExtendedEndPlate", "BeamColumn.AngleCleats", "BeamColumn.StubSplice" })
                        Step(kind, () => { if (Registry.Types.TryGetValue(kind, out var type)) One(type); });
                    foreach (var kind in new[] { "BeamColumn.CapEaves", "BeamColumn.HaunchedEndPlate", "BeamColumn.FlangePlates", "BeamColumn.FlangePlatesWeb" })
                        Step(kind + " places", () => { if (Registry.Types.TryGetValue(kind, out var type)) Places(type); });
                    Step("common node", Common);
                    Step("copied node", Copied);

                    // after parts were deleted, saved and brought back every part stands where it stood (Pavel 2026-12-24, T6), sloped beams first
                    void Places(IConnectionType type)
                    {
                        string code = Registry.Code(type.Kind); int done = 0;
                        double Slope(Element b) => b.Location is LocationCurve lc && lc.Curve is Line l ? Math.Abs(l.Direction.Z) : 0;
                        foreach (var (col, beam) in free.OrderByDescending(p => Slope(p.beam)))
                        {
                            if (done == 2) return; var m = new List<Element> { col, beam }; ParamSet p;
                            try { var ctx = type.Analyze(doc, m); p = AutoSize.Defaults(type, doc, ctx); if (Check.Blocking(type.Evaluate(ctx, p), p) != null) continue; } catch (OokException) { continue; }
                            using (var tg = new TransactionGroup(doc, "Ook types test"))
                            {
                                tg.Start();
                                try
                                {
                                    var a = Flow.Run(doc, type, m, p, null, type.Title); done++;
                                    List<XYZ> At() { var r = Now(a); return r.Parts.Where(id => !r.Members.Contains(id)).Select(id => (doc.GetElement(id) as FamilyInstance)?.GetTransform().Origin ?? XYZ.Zero).ToList(); }
                                    var first = At(); double Off() { var now = At(); return now.Count != first.Count ? 9999 : first.Zip(now, (x, y) => U.Mm(x.DistanceTo(y))).Max(); }
                                    void Cut(int n) { var r = Now(a); var plates = r.Parts.Where(id => !r.Members.Contains(id)).Select(doc.GetElement).Where(Probe.IsPlate).Select(e => e.Id).ToList(); Do("Delete", () => doc.Delete(plates.Skip(1).Take(n).ToList())); }
                                    string where = $"{code} {Pairs.Where(m)} slope {Math.Asin(Slope(beam)) * 180 / Math.PI:0.#}°";
                                    Cut(2); Flow.SettleByHand(doc, NodeTypes.Of(doc, Now(a)), Flow.HandChoice.Back); Say(where + ": put back, places", Off() < 1, $"{Off():0.##} mm");
                                    Cut(2); int welds = Now(a).Parts.Count(id => Probe.IsWeld(doc.GetElement(id))); Flow.SettleByHand(doc, NodeTypes.Of(doc, Now(a)), Flow.HandChoice.New);
                                    Say(where + ": welds of deleted plates go", Now(a).Parts.Count(id => Probe.IsWeld(doc.GetElement(id))) <= welds, $"{welds} -> {Now(a).Parts.Count(id => Probe.IsWeld(doc.GetElement(id)))}");
                                    var ra = Now(a); Flow.Run(doc, type, ra.Members.Select(doc.GetElement).ToList(), new ParamSet(ra.Params), ra, type.Title, HandMode.Drop); Say(where + ": sizes without corrections, places", Off() < 1, $"{Off():0.##} mm");
                                    ra = Now(a); Flow.Run(doc, type, ra.Members.Select(doc.GetElement).ToList(), new ParamSet(ra.Params), ra, type.Title); Say(where + ": rebuilt, places", Off() < 1, $"{Off():0.##} mm");
                                }
                                finally { tg.RollBack(); Flow.Warnings.Clear(); }
                            }
                        }
                        if (done == 0) Log.Write("TYPES " + code + ": no place in this model");
                    }

                    // the node, its column and its beam copied with Revit: a node of its own, which can be rebuilt and deleted
                    void Copied()
                    {
                        foreach (var kind in new[] { "BeamColumn.FinPlate", "BeamColumn.ExtendedEndPlate", "BeamColumn.CapEaves" })
                        {
                            if (!Registry.Types.TryGetValue(kind, out var type)) continue; string code = Registry.Code(kind);
                            foreach (var (col, beam) in free)
                            {
                                var m = new List<Element> { col, beam }; ParamSet p;
                                try { var ctx = type.Analyze(doc, m); p = AutoSize.Defaults(type, doc, ctx); if (Check.Blocking(type.Evaluate(ctx, p), p) != null) continue; } catch (OokException) { continue; }
                                using (var tg = new TransactionGroup(doc, "Ook types test"))
                                {
                                    tg.Start();
                                    try
                                    {
                                        var bare = new List<ElementId>();   // a copy has no neighbours at the far end, so Revit may trim it otherwise there: compared with a copy that never had a node
                                        Do("Copy", () => bare.AddRange(m.Select(e => ElementTransformUtils.CopyElement(doc, e.Id, new XYZ(U.Ft(400000), 0, 0)).First())));
                                        var a = Flow.Run(doc, type, m, p, null, type.Title); var had = new HashSet<string>(ConnectionStore.All(doc).Select(r => r.Id)); var r0 = Now(a);
                                        Do("Copy", () => ElementTransformUtils.CopyElements(doc, r0.Parts.Concat(r0.Members).Distinct().ToList(), new XYZ(U.Ft(200000), 0, 0)));
                                        int n = Adopt.All(doc); var b = ConnectionStore.All(doc).FirstOrDefault(r => !had.Contains(r.Id));
                                        Say(code + " copied node is taken over", n == 1 && b != null && b.Parts.Count == r0.Parts.Count && Name(b) == Name(a) && Now(a).Copies.Count == 0, $"{n} node(s), {b?.Parts.Count} of {r0.Parts.Count} parts"); if (b == null) return;
                                        Say(code + " copied node is not changed by hand", !HandEdits.Pending(doc, b), HandEdits.Diff(doc, b)?.Serialize());
                                        XYZ Mid(ConnectionRecord r) { var l = r.Parts.Where(id => !r.Members.Contains(id)).Select(id => ((FamilyInstance)doc.GetElement(id)).GetTransform().Origin).ToList(); return l.Aggregate(XYZ.Zero, (s, q) => s + q) / l.Count; }
                                        var c0 = Mid(b); Flow.Run(doc, type, b.Members.Select(doc.GetElement).ToList(), new ParamSet(b.Params), b, type.Title);
                                        Say(code + " copied node rebuilt in its place", Now(b).Parts.Count == b.Parts.Count && Mid(Now(b)).DistanceTo(c0) < U.Ft(1), $"{U.Mm(Mid(Now(b)).DistanceTo(c0)):0.##} mm");
                                        double Vol(ElementId id) => Geometry.GeoUtil.Solids(doc.GetElement(id)).Sum(s => s.Volume); double before = Vol(b.Members[1]);
                                        Manager.RemoveRecords(doc, new List<ConnectionRecord> { Now(b) }); Manager.RemoveRecords(doc, new List<ConnectionRecord> { Now(a) });
                                        Say(code + " copied node deleted, the beam is whole again", Math.Abs(Vol(b.Members[1]) - Vol(bare[1])) < 1e-4 && Math.Abs(Vol(b.Members[0]) - Vol(bare[0])) < 1e-4, $"beam {Vol(b.Members[1]) * 28316.8:0} and {Vol(bare[1]) * 28316.8:0} cm³, column {Vol(b.Members[0]) * 28316.8:0} and {Vol(bare[0]) * 28316.8:0} cm³"); break;
                                    }
                                    finally { tg.RollBack(); Flow.Warnings.Clear(); }
                                }
                            }
                        }
                    }

                    void One(IConnectionType type)
                    {
                        bool Main(Element e) => Probe.IsPlate(e) || type.Kind == "BeamColumn.AngleCleats" && e is FamilyInstance && !Probe.IsBolt(e) && !Probe.IsWeld(e);   // P4 has angles, no plate
                        using (var tg = new TransactionGroup(doc, "Ook types test"))
                        {
                            tg.Start();
                            try
                            {
                                // the first place that suits, then another one that the type is offered for
                                string code = Registry.Code(type.Kind); ConnectionRecord a = null; IList<Element> first = null;
                                foreach (var (col, beam) in free)
                                {
                                    var m = new List<Element> { col, beam };
                                    try { var ctx = type.Analyze(doc, m); var p = AutoSize.Defaults(type, doc, ctx); if (Check.Blocking(type.Evaluate(ctx, p), p) != null) continue; a = Flow.Run(doc, type, m, p, null, type.Title); first = m; break; }
                                    catch (OokException) { }
                                }
                                if (a == null) { Log.Write("TYPES " + code + ": no place in this model"); return; }
                                string t0 = Name(a); Say(code + " gets a type", t0.StartsWith(code + "-", StringComparison.Ordinal), t0); Say(code + " untouched is not changed by hand", !HandEdits.Pending(doc, Now(a)), HandEdits.Diff(doc, Now(a))?.Serialize());
                                var other = free.Where(p => p.beam.Id != first[1].Id).Select(p => (IList<Element>)new List<Element> { p.col, p.beam }).Select(m => NodeTypes.Suitable(doc, new List<IList<Element>> { m }).FirstOrDefault(r => r.Type.Name == Name(a) && r.Why == null)).FirstOrDefault(r => r != null);
                                ConnectionRecord b = null;
                                if (other == null) Log.Write("TYPES " + code + ": no second place with the same sections");
                                else
                                {
                                    var had = new HashSet<string>(ConnectionStore.All(doc).Select(r => r.Id));
                                    using (NodeTypes.Hold(doc)) Flow.BuildReady(doc, other.Type, other.Places[0].rot, other.Places[0].members);
                                    b = ConnectionStore.All(doc).First(r => !had.Contains(r.Id)); Say(code + " placed as a type", Name(b) == Name(a), $"{Name(b)}, turned {b.Params.S(NodeTypes.RotKey)}°");
                                }
                                // the main plate (P4: the main angle) is moved by hand, 5 mm down
                                var plate = Now(a).Parts.Where(id => !Now(a).Members.Contains(id)).Select(doc.GetElement).First(Main);
                                Do("Move", () => ElementTransformUtils.MoveElement(doc, plate.Id, new XYZ(0, 0, -U.Ft(5)))); var diff = HandEdits.Diff(doc, Now(a));
                                Say(code + " moved plate is noticed", HandEdits.Pending(doc, Now(a)), HandEdits.Describe(new[] { diff }) + " " + diff.Serialize());
                                var (msg, bad) = Flow.SettleByHand(doc, NodeTypes.Of(doc, Now(a)), Flow.HandChoice.All);
                                Say(code + " applied to all the same", bad.Count == 0 && Name(a) == t0 && (b == null || Name(b) == t0 && HandEdits.Accepted(Now(b)).Any), msg + " " + string.Join("; ", bad));
                                // rebuilt with the same values (a neighbour, a check): the correction stays
                                var ra = Now(a); Flow.Warnings.Clear(); Flow.Run(doc, type, ra.Members.Select(doc.GetElement).ToList(), new ParamSet(ra.Params), ra, type.Title);
                                Say(code + " correction kept by a rebuild", HandEdits.Accepted(Now(a)).Same(HandEdits.Accepted(ra)) && Name(a) == t0, Name(a) + " " + string.Join("; ", Flow.Warnings));
                                // corrected by hand: yellow until the user accepts it, and this mark stays while nothing changes
                                var notes = Status.Recheck(doc, Now(a)); Say(code + " corrected by hand is not green", notes.Any(x => x.Text == Status.ByHand) && Status.Of(Now(a)) != Severity.Ok, Now(a).State.S(Status.NotesKey));
                                if (notes.All(x => x.Level != Severity.Error))
                                {
                                    Do("Seen", () => { var r = Now(a); Status.Accept(doc, r, notes, true); ConnectionStore.UpdateState(doc, r); });
                                    Do("Check", () => { var r = Now(a); Status.Store(doc, r, Status.Recheck(doc, r)); ConnectionStore.UpdateState(doc, r); });
                                    Say(code + " checked by me stays", Status.Of(Now(a)) == Severity.Ok, Now(a).State.S(Status.NotesKey));
                                    var other1 = Now(a); other1.Params["tested"] = "1"; Do("Change", () => Status.Store(doc, other1, notes));
                                    Say(code + " checked by me goes with a change", Status.Of(other1) == Severity.Warning, other1.State.S(Status.NotesKey));
                                }
                                // the main plate is deleted: the connection is still known; put back
                                int count = Now(a).Parts.Count; var main = Now(a).Parts.First(id => !Now(a).Members.Contains(id)); Do("Delete", () => doc.Delete(main));
                                Say(code + " main part deleted", Now(a) != null && HandEdits.Pending(doc, Now(a)), Now(a) == null ? "lost" : HandEdits.Diff(doc, Now(a)).Edits.Count + " edits");
                                if (Now(a) != null) { Flow.SettleByHand(doc, NodeTypes.Of(doc, Now(a)), Flow.HandChoice.Back); Say(code + " put back", Now(a).Parts.Count == count && !HandEdits.Pending(doc, Now(a)) && HandEdits.Accepted(Now(a)).Any, $"{Now(a).Parts.Count} of {count} parts, {Name(a)}"); }
                                // one part copied beside: a new type
                                var weldOrBolt = Now(a).Parts.Where(id => !Now(a).Members.Contains(id)).Select(doc.GetElement).First(Main);
                                Do("Copy", () => ElementTransformUtils.CopyElement(doc, weldOrBolt.Id, new XYZ(0, 0, -U.Ft(60)))); int before = NodeTypes.All(doc).Count;
                                Say(code + " copied part is noticed", HandEdits.Pending(doc, Now(a)), HandEdits.Describe(new[] { HandEdits.Diff(doc, Now(a)) }));
                                (msg, bad) = Flow.SettleByHand(doc, NodeTypes.Of(doc, Now(a)), Flow.HandChoice.New);
                                Say(code + " saved as a new type", bad.Count == 0 && Name(a) != t0 && Name(a).StartsWith(code + "-", StringComparison.Ordinal) && NodeTypes.All(doc).Count == before + 1 && (b == null || Name(b) == t0), msg + " " + string.Join("; ", bad));
                                // the whole connection copied with Revit: not a part of it
                                var own = Now(a).Parts.Where(id => !Now(a).Members.Contains(id)).ToList(); Do("Copy", () => ElementTransformUtils.CopyElements(doc, own, new XYZ(U.Ft(20000), 0, 0)));
                                Say(code + " whole copy is told apart", Now(a).Parts.Count == own.Count + Now(a).Parts.Count(Now(a).Members.Contains) && Now(a).Copies.Count >= own.Count && !HandEdits.Pending(doc, Now(a)), $"{Now(a).Copies.Count} copies of {own.Count}");
                                // the second node goes, the type with the corrections is placed there
                                if (b == null) return;
                                Manager.RemoveRecords(doc, new List<ConnectionRecord> { Now(b) }); var again = NodeTypes.Suitable(doc, new List<IList<Element>> { other.Places[0].members[0].Select(e => doc.GetElement(e.Id)).ToList() }).FirstOrDefault(r => r.Type.Name == code + "-2");
                                if (again == null) { Say(code + " type with corrections is offered", false); return; }
                                var was = new HashSet<string>(ConnectionStore.All(doc).Select(r => r.Id)); using (NodeTypes.Hold(doc)) Flow.BuildReady(doc, again.Type, again.Places[0].rot, again.Places[0].members);
                                var c = ConnectionStore.All(doc).First(r => !was.Contains(r.Id)); Say(code + " type with corrections placed", Name(c) == code + "-2" && c.Parts.Count == Now(a).Parts.Count, $"{Name(c)}, {c.Parts.Count} of {Now(a).Parts.Count} parts");
                                // a deleted part that is wanted is not missing
                                var gone = Now(a).Parts.Last(id => !Now(a).Members.Contains(id)); Do("Delete", () => doc.Delete(gone)); Flow.SettleByHand(doc, NodeTypes.Of(doc, Now(a)), Flow.HandChoice.New);
                                Say(code + " accepted deletion is not an error", Status.Recheck(doc, Now(a)).All(x => !x.Text.StartsWith("Parts of the connection were deleted", StringComparison.Ordinal)), Now(a).State.S(Status.NotesKey));
                            }
                            finally { tg.RollBack(); Flow.Warnings.Clear(); }
                        }
                    }

                    void Common()
                    {
                        var place = free.GroupBy(p => p.col.Id).Where(g => g.Count() >= 2 && g.Count() <= 4).Select(g => g.Select(p => (IList<Element>)new List<Element> { p.col, p.beam }).ToList()).ToList();
                        foreach (var sets in place)
                        {
                            var ctxs = sets.Select(m => { var d = new Dictionary<IConnectionType, object>(); foreach (var t in Registry.Types.Values) try { d[t] = t.Analyze(doc, m); } catch (OokException) { } return d; }).ToList();
                            foreach (var plan in Registry.Common(doc, sets, ctxs))
                            {
                                var picks = Flow.Compose(doc, plan, sets, ctxs, Flow.Built(doc, sets[0][0].Id)).picks; if (picks == null) continue;
                                string code = Registry.Code(plan.Node.Kind); var todo = Enumerable.Range(0, sets.Count).Where(i => picks[i] != null).Select(i => (sets[i], picks[i])).ToList(); if (todo.Count < 2) continue;
                                using (var tg = new TransactionGroup(doc, "Ook types test"))
                                {
                                    tg.Start();
                                    try
                                    {
                                        var had = new HashSet<string>(ConnectionStore.All(doc).Select(r => r.Id)); List<ConnectionRecord> Mine() => ConnectionStore.All(doc).Where(r => !had.Contains(r.Id)).ToList();
                                        int failed; using (NodeTypes.Hold(doc)) failed = Flow.BuildEach(doc, todo, code).failed;
                                        if (failed > 0) continue;
                                        var given = Mine().Select(r => r.Params.S(NodeTypes.TypeKey)).Distinct().ToList();   // the model may have types of this code already
                                        Say(code + " is one node", given.Count == 1 && given[0].StartsWith(code + "-", StringComparison.Ordinal) && NodeTypes.Of(doc, Mine()[0]).Recs.Count == todo.Count, string.Join(", ", Mine().Select(Name)));
                                        Say(code + " untouched is not changed by hand", !Mine().Any(r => HandEdits.Pending(doc, r)), string.Join(" / ", Mine().Select(r => HandEdits.Diff(doc, r)?.Serialize())));
                                        Manager.RemoveRecords(doc, Mine()); var ready = NodeTypes.Suitable(doc, sets.Select(m => (IList<Element>)m.Select(e => doc.GetElement(e.Id)).ToList()).ToList()).FirstOrDefault(r => r.Type.Name == given[0]);
                                        if (ready == null) { Say(code + " is offered again", false); return; }
                                        using (NodeTypes.Hold(doc)) Flow.BuildReady(doc, ready.Type, ready.Places[0].rot, ready.Places[0].members);
                                        Say(code + " placed as a type", Mine().Count == todo.Count && Mine().All(r => Name(r) == given[0]), string.Join(", ", Mine().Select(Name))); return;
                                    }
                                    finally { tg.RollBack(); Flow.Warnings.Clear(); }
                                }
                            }
                        }
                        Log.Write("TYPES common node: no place in this model");
                    }
                }
                catch (Exception ex) { Say("test", false, ex.ToString()); }
                finally { Flow.Quiet = quiet; NodeTypes.Testing = false; Flow.Warnings.Clear(); }
            Log.Write($"TYPES done: {pass} pass, {fail} fail"); return Result.Succeeded;
        }
    }
}
