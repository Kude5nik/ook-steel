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
    /// Developer command "ComboTest [mode] [ids=1,2] [min=20] [sizes]" (Pavel 2026-12-23: go through every combination at the places of the model with 2 or more
    /// beams). Types are set beam after beam exactly as CreateEach does it, with the same greying and the same recommendations, and built together.
    /// Modes: places (the list only); roof: the common nodes at column tops made for the test (level, ridge, one slope, beams on the column); common: only the common nodes K1–K6; edit: the common nodes, then every connection of them is changed (other bolts); flip: common nodes with the other column top (level instead of inclined), replaced with another type and deleted, as the windows do it; best: every combination of recommended types in both orders of the beams, also built one by one as single
    /// connections; all: any type that is not greyed, until every pair of types beside each other has been built. sizes: the same with other
    /// sections of the columns and beams (from=8: starts with the 8th set). Same places (sections, angles, slopes, heights) are tried once. Every run is rolled back; the results go to "combo.log" beside the log.
    /// </summary>
    public static partial class ComboTest
    {
        sealed class Place { public List<(Element col, Element beam)> G; public string Name, Key; }

        /// <summary>Set by a category for the mode "roof": places made of the sections of a place, away from the model.</summary>
        public static Func<Document, List<(Element col, Element beam)>, IEnumerable<(string name, Func<List<(Element col, Element beam)>> make)>> Made;

        static string TypeName(Element e) => (e as FamilyInstance)?.Symbol?.Name ?? e.Name;
        static string Code(IConnectionType t) => Registry.Code(t.Kind) ?? t.Kind;

        static double Angle(Element col, Element beam, out double slope, out double z)
        {
            var bb = col.get_BoundingBox(null); var m = (bb.Min + bb.Max) / 2; var l = ((LocationCurve)beam.Location).Curve;
            var ends = new[] { l.GetEndPoint(0), l.GetEndPoint(1) }.OrderBy(q => new XYZ(q.X - m.X, q.Y - m.Y, 0).GetLength()).ToList();
            var d = (ends[1] - ends[0]).Normalize(); slope = Math.Asin(d.Z) * 180 / Math.PI; z = U.Mm(ends[0].Z);
            double turn = ((col as FamilyInstance)?.GetTransform().BasisX is XYZ x && Math.Abs(x.Z) < 0.5 ? Math.Atan2(x.Y, x.X) : 0) * 180 / Math.PI;
            return ((Math.Atan2(d.Y, d.X) * 180 / Math.PI - turn) % 360 + 360) % 360;
        }

        static Place Describe(List<(Element col, Element beam)> g)
        {
            var b = g.Select(x => { var a = Angle(x.col, x.beam, out var s, out var z); return (id: Ids.Value(x.beam.Id), type: TypeName(x.beam), a, s, z); }).ToList(); double top = b.Max(x => x.z);
            string One((long id, string type, double a, double s, double z) x, bool id) => $"{(id ? x.id + " " : "")}{x.type} at {U.F(Math.Round(x.a))}°, slope {U.F(Math.Round(x.s, 1))}°, {U.F(Math.Round(x.z - top))}";
            return new Place { G = g, Name = $"column {Ids.Value(g[0].col.Id)} {TypeName(g[0].col)}: " + string.Join("; ", b.Select(x => One(x, true))), Key = TypeName(g[0].col) + "|" + string.Join("|", b.OrderBy(x => x.a).Select(x => One(x, false))) };
        }

        public static void Run(UIApplication ui, string arg)
        {
            var doc = ui.ActiveUIDocument.Document; var a = arg.Split(' ').Where(x => x != "").ToList(); string mode = a.FirstOrDefault(x => !x.Contains("=") && x != "sizes" && x != "flip") ?? "best"; bool sizes = a.Contains("sizes");
            string Opt(string k) => a.FirstOrDefault(x => x.StartsWith(k + "=", StringComparison.Ordinal))?.Substring(k.Length + 1);
            double limit = double.TryParse(Opt("min"), out var lm) ? lm : 20; var ids = Opt("ids")?.Split(',');
            var file = Path.Combine(Path.GetDirectoryName(Log.PathName), "combo.log"); var stop = Path.Combine(Path.GetDirectoryName(Log.PathName), "ook-stop.txt"); if (File.Exists(stop)) File.Delete(stop);
            void Say(string s) => File.AppendAllText(file, DateTime.Now.ToString("HH:mm:ss ") + s + Environment.NewLine);
            var time = System.Diagnostics.Stopwatch.StartNew(); int pass = 0, fail = 0; bool quiet = Flow.Quiet; Flow.Quiet = true; SelfTest.IgnoreSelection = true; SelfTest.RunNo++;
            Say("=== ComboTest " + arg); if (a.Contains("flip")) Flow.Adjust = p => { if (p.S("capI", null) != null) p.Set("capI", !p.B("capI")); };
            using (new Unattended(ui))
            using (var win = new UI.ProgressWindow((int)(limit * 60), "Ook self test"))
                try
                {
                    var places = new List<Place>(); var seen = new HashSet<string>();
                    foreach (var p in SelfTest.FindPairs(ui).Where(x => !Pairs.Connected(doc).Contains(Pairs.Key(x.col.Id, x.beam.Id))).GroupBy(x => x.col.Id).SelectMany(SelfTest.Storeys).Select(Describe).OrderByDescending(p => p.G.Count))
                    {
                        bool twice = !seen.Add(p.Key); Say($"PLACE {p.G.Count} beam(s), {p.Name}{(twice ? " (the same as another place)" : "")}");
                        if (p.G.Count > 1 && !twice && (ids == null || ids.Contains(Ids.Value(p.G[0].col.Id).ToString()))) places.Add(p);
                    }
                    bool Over() => win.StopRequested || File.Exists(stop) || time.Elapsed.TotalMinutes > limit;
                    // the families are loaded once per run: every rolled back build loaded them anew, 1800 times in 80 minutes, until Revit closed (2026-12-23)
                    if (mode != "places")
                        using (var fam = new TransactionGroup(doc, "Ook families"))
                        {
                            fam.Start(); Families.FamilyService.PrepareStandard(doc, true); Families.CutterFamily.Ensure(doc);
                            var made = new HashSet<string>();
                            foreach (var p in places)
                            {
                                if (Over()) { Say("NOT DONE " + p.Name); continue; }
                                Say("--- " + p.Name);
                                if (mode == "roof")
                                {
                                    // two places of one column have the same sections: every made place once
                                    if (Made != null) foreach (var (name, make) in Made(doc, p.G).Where(x => made.Add(Ids.Value(p.G[0].col.Id) + " " + x.name)).ToList())
                                    {
                                        if (Over()) { Say("NOT DONE " + name); continue; }
                                        using (var tg = new TransactionGroup(doc, "Ook roof"))
                                        {
                                            tg.Start(); List<(Element, Element)> g = null;
                                            using (var t = new Transaction(doc, "members")) { SelfTest.Quiet(t); t.Start(); try { g = make(); if (t.Commit() != TransactionStatus.Committed) g = null; } catch (Exception ex) { Say($"SKIP {name}: {ex.Message}"); Log.Write(ex.ToString()); g = null; if (t.HasStarted() && !t.HasEnded()) t.RollBack(); } }
                                            if (g != null) { Say("-- " + name); Combos(doc, g, "common", "", Say, Over, win, time, ref pass, ref fail); }
                                            tg.RollBack();
                                        }
                                    }
                                    continue;
                                }
                                if (!sizes) { Combos(doc, p.G, mode, "", Say, Over, win, time, ref pass, ref fail); continue; }
                                int no = 0;
                                foreach (var (name, change) in Sizes(doc, p.G))
                                {
                                    if (++no < (int.TryParse(Opt("from"), out var fr) ? fr : 1)) continue;
                                    if (Over()) { Say("NOT DONE " + name); continue; }
                                    using (var tg = new TransactionGroup(doc, "Ook sizes"))
                                    {
                                        tg.Start(); bool ok;
                                        using (var t = new Transaction(doc, "sizes")) { SelfTest.Quiet(t); t.Start(); try { change(); ok = t.Commit() == TransactionStatus.Committed; } catch (Exception ex) { ok = false; Say($"SKIP {name}: {ex.Message}"); if (t.HasStarted() && !t.HasEnded()) t.RollBack(); } }
                                        if (ok) Combos(doc, p.G.Select(x => (doc.GetElement(x.col.Id), doc.GetElement(x.beam.Id))).ToList(), mode, name + ": ", Say, Over, win, time, ref pass, ref fail);
                                        tg.RollBack();
                                    }
                                }
                            }
                            fam.RollBack();
                        }
                }
                catch (Exception ex) { Say("BROKEN: " + ex); }
                finally { Flow.Quiet = quiet; Flow.Adjust = null; SelfTest.IgnoreSelection = false; Flow.Warnings.Clear(); Flow.BatchNotes.Clear(); }
            Say($"=== DONE ComboTest {arg}: {pass} pass, {fail} fail, {time.Elapsed.TotalMinutes:0.0} min"); Log.Write($"ComboTest {arg}: {pass} pass, {fail} fail");
        }

        /// <summary>Other sections for a place: the smallest, the middle and the largest type of the families of its members, mixed too.</summary>
        static IEnumerable<(string, Action)> Sizes(Document doc, List<(Element col, Element beam)> g)
        {
            List<ElementId> Types(Element e, int[] marks)
            {
                var fi = (FamilyInstance)e; double Vol(FamilySymbol s) => s.LookupParameter("h")?.AsDouble() ?? s.LookupParameter("d")?.AsDouble() ?? 0;
                double Size(FamilySymbol s) { var n = System.Text.RegularExpressions.Regex.Match(s.Name, @"\d+([.,]\d+)?"); double v = n.Success ? double.Parse(n.Value.Replace(',', '.'), System.Globalization.CultureInfo.InvariantCulture) : 0; return v < 101 ? v * 10 : v; }
                var all = fi.Symbol.Family.GetFamilySymbolIds().Select(doc.GetElement).OfType<FamilySymbol>().Where(s => Size(s) >= 140 && Size(s) <= 620).OrderBy(Size).ThenBy(Vol).ToList();
                return all.Count == 0 ? new List<ElementId>() : marks.Select(m => all.OrderBy(s => Math.Abs(Size(s) - m)).First().Id).ToList();
            }
            void Set(Element e, ElementId t) { if (((FamilyInstance)e).Symbol.Id != t) { if (doc.GetElement(t) is FamilySymbol s && !s.IsActive) s.Activate(); e.ChangeTypeId(t); } }
            string N(ElementId t) => doc.GetElement(t).Name;
            var col = g[0].col; var beams = g.Select(x => x.beam).ToList(); var cs = Types(col, new[] { 200, 300, 400 }); var bs = beams.Select(b => Types(b, new[] { 200, 300, 450, 600 })).ToList();
            if (cs.Count == 0 || bs.Any(b => b.Count == 0)) yield break;
            foreach (var (c, pick) in new (int, Func<int, int>)[] { (0, i => 0), (0, i => i % 2), (1, i => 1), (1, i => i % 2), (1, i => 2 - i % 3), (2, i => 2), (2, i => 3 - 3 * (i % 2)), (2, i => 3 - i % 4) })
                yield return ($"column {N(cs[c])}, beams {string.Join(" + ", bs.Select((b, i) => N(b[pick(i)])))}", () => { Set(col, cs[c]); for (int i = 0; i < beams.Count; i++) Set(beams[i], bs[i][pick(i)]); doc.Regenerate(); });
        }

        internal static List<Dictionary<IConnectionType, object>> Analyse(Document doc, IEnumerable<IList<Element>> sets, Func<string, bool> wanted = null)
        {
            using (Geometry.Measure.Scope(doc)) {   // the members are measured once for all types, as when the window opens
            var types = Registry.Types.Values.Where(t => t.Kind.StartsWith("BeamColumn.", StringComparison.Ordinal) && wanted?.Invoke(Registry.Code(t.Kind) ?? "") != false).ToList();
            return sets.Select(m =>
            {
                var d = new Dictionary<IConnectionType, object>();
                foreach (var t in types) try { d[t] = t.Analyze(doc, m); } catch (OokException) { }
                return d;
            }).ToList();
            }
        }

        static Flow.Pick Choose(Document doc, IConnectionType type, object ctx, IList<Element> m)
        {
            var p = AutoSize.Defaults(type, doc, ctx); p.Remove(Templates.Key);
            var rule = new ConnTemplate { Kind = type.Kind, Name = "", Values = new ParamSet(p), Auto = new HashSet<string>(type.Fields(doc, ctx).Where(f => f.Kind == FieldKind.Number || f.Kind == FieldKind.Choice).Select(f => f.Key)) };
            return new Flow.Pick { Type = type, P = p, Beams = Flow.BeamsOf(type, ctx, m).ToList(), Set = true, Rule = rule };
        }

        /// <summary>Types offered for beam i beside the picks and what is built, as the window shows them.</summary>
        static List<IConnectionType> Offered(Document doc, int i, Flow.Pick[] picks, List<Dictionary<IConnectionType, object>> ctxs, List<IList<Element>> sets, List<(IConnectionType, object, ParamSet)> built, bool best)
        {
            var why = new Dictionary<IConnectionType, string>(); var notes = new Dictionary<IConnectionType, string>();
            foreach (var kv in ctxs[i]) { Flow.TellBeside(doc, kv.Key, kv.Value, Flow.Others(picks, ctxs, Flow.BeamsOf(kv.Key, kv.Value, sets[i]), built), why, notes); Flow.TellTakesOver(kv.Key, kv.Value, sets[i], picks, notes); }
            var fits = ctxs[i].Keys.Where(t => !why.ContainsKey(t)).ToList();
            if (!best) return fits;
            var rec = Registry.Recommend?.Invoke(fits.Where(t => !notes.ContainsKey(t)).ToList(), t => ctxs[i][t]) ?? new Dictionary<string, string>();
            return fits.Where(t => rec.ContainsKey(t.Kind)).ToList();
        }

        static void Combos(Document doc, List<(Element col, Element beam)> g, string mode, string head, Action<string> say, Func<bool> over, UI.ProgressWindow win, System.Diagnostics.Stopwatch time, ref int pass, ref int fail)
        {
            bool best = mode != "all"; var pairs = new HashSet<string>(); int ok = 0, bad = 0;
            void Tell(bool good, string what, string text)
            {
                if (good) ok++; else bad++;
                say($"{(good ? "PASS" : "FAIL")} {head}{what}{text}"); win.Report((int)time.Elapsed.TotalSeconds, $"✔ {ok}   ✖ {bad}   {head}{what}");
            }
            foreach (bool turned in new[] { false, true })
            {
                var sets = (turned ? Enumerable.Reverse(g) : g).Select(x => (IList<Element>)new List<Element> { x.col, x.beam }).ToList(); var keys = sets.Select(m => Pairs.Key(m[0].Id, m[1].Id)).ToList();
                var ctxs = Analyse(doc, sets); var none = new List<(IConnectionType, object, ParamSet)>();
                if (!turned) for (int i = 0; i < sets.Count; i++) say($"  {head}beam {Ids.Value(sets[i][1].Id)}: {ctxs[i].Count} type(s) {string.Join(" ", ctxs[i].Keys.Select(Code))}");
                // set together: walks the tree of choices; a branch with nothing new in it is left out
                int idle = 0; var full = new HashSet<string>(); int leaves = 0;
                while (mode != "common" && mode != "edit" && !over() && idle < 3 && leaves < 400)
                {
                    var picks = new Flow.Pick[sets.Count]; var names = new List<string>(); bool stuck = false; int fresh = 0; var set = new List<(int, string)>();
                    for (int i = 0; i < sets.Count; i++)
                    {
                        if (picks.Any(p => p != null && p.Beams.Contains(keys[i]))) continue;
                        var list = Offered(doc, i, picks, ctxs, sets, none, best); if (list.Count == 0) { names.Add("-"); stuck = true; continue; }
                        string pre = string.Join(">", names);
                        // recommended: every combination; all types: the type with the most pairs not built yet
                        int New(IConnectionType t) => set.Count(x => !pairs.Contains($"{turned}{x.Item1}{x.Item2}|{i}{Code(t)}")) * 2 + (pairs.Contains($"{i}{Code(t)}") ? 0 : 1);
                        var type = best ? list.FirstOrDefault(t => !full.Contains(pre + ">" + Code(t))) ?? list[0] : list.OrderByDescending(New).First();
                        foreach (var x in set) if (pairs.Add($"{turned}{x.Item1}{x.Item2}|{i}{Code(type)}")) fresh++;
                        pairs.Add($"{i}{Code(type)}");
                        picks[i] = Choose(doc, type, ctxs[i][type], sets[i]); for (int k = 0; k < i; k++) if (picks[k] != null && picks[k].Beams.Intersect(picks[i].Beams).Any()) picks[k] = null; // as in the window: the type for several beams takes over
                        names.Add(Code(type)); set.Add((i, Code(type)));
                        if (best) { counts[pre] = list.Count; }
                    }
                    string what = string.Join(" + ", names) + (turned ? " (other order)" : ""); leaves++;
                    // the tree is closed from its leaves up
                    if (best)
                    {
                        if (full.Contains(string.Join(">", names).Insert(0, names.Count > 1 ? "" : ">"))) break;
                        for (int k = names.Count; k > 0; k--)
                        {
                            string pre = string.Join(">", names.Take(k - 1)); full.Add(pre + ">" + names[k - 1]);
                            if (counts.TryGetValue(pre, out var c) && full.Count(x => x.StartsWith(pre + ">", StringComparison.Ordinal) && x.Substring(pre.Length + 1).IndexOf('>') < 0) < c) break;
                            if (k == 1) idle = 99;   // everything below the first beam is done
                        }
                    }
                    else if (fresh == 0) { idle++; continue; }
                    else idle = 0;
                    using (var tg = new TransactionGroup(doc, "Ook combo"))
                    {
                        tg.Start(); Flow.Warnings.Clear(); Flow.FitBeside(doc, picks, ctxs, none);
                        var todo = Enumerable.Range(0, sets.Count).Where(i => picks[i] != null).Select(i => (sets[i], picks[i])).ToList(); var was = new HashSet<string>(ConnectionStore.All(doc).Select(r => r.Id));
                        Log.Write("Combo: " + head + what); var (wrong, _, failed) = Flow.BuildEach(doc, todo);
                        var text = Judge(doc, was, wrong.Values.SelectMany(x => x).ToList(), best, out bool good);
                        Tell(good && !(best && stuck), what, text + (stuck ? "; a beam has no type left" : "")); tg.RollBack();
                    }
                }
                counts.Clear();
                if (!best || over()) continue;
                if (!turned && Registry.Common != null)
                {
                    // the common nodes, beams in the order of CreateEach
                    var o = Enumerable.Range(0, sets.Count).OrderBy(i => Registry.Turn?.Invoke(ctxs[i].Values) ?? 0).ToList(); var ks = o.Select(i => sets[i]).ToList(); var cs = o.Select(i => ctxs[i]).ToList();
                    var state = ks.SelectMany(m => m).GroupBy(e => e.Id).ToDictionary(x => x.Key, x => SelfTest.MemberState(x.First()));
                    foreach (var plan in Registry.Common(doc, ks, cs))
                    {
                        if (over()) break;
                        var (picks, why) = Flow.Compose(doc, plan, ks, cs, none); string what = Code(plan.Node);
                        if (picks == null) { say($"  {head}{what} grey: {why}"); continue; }
                        what += " (" + string.Join(" + ", picks.Where(p => p != null).Select(p => Code(p.Type))) + ")";
                        using (var tg = new TransactionGroup(doc, "Ook combo"))
                        {
                            tg.Start(); Flow.Warnings.Clear(); var was = new HashSet<string>(ConnectionStore.All(doc).Select(r => r.Id)); Log.Write("Combo: " + head + what);
                            var (wrong, _, _) = Flow.BuildEach(doc, Enumerable.Range(0, ks.Count).Where(i => picks[i] != null).Select(i => (ks[i], picks[i])).ToList());
                            if (picks.Where(p => p != null).Select(p => string.Join(" ", new[] { "cap", "capF", "capS", "capD", "capI" }.Where(k => p.P.B(k))) is string top && top != "" ? Code(p.Type) + " " + top : null).Where(x => x != null).ToList() is var tops && tops.Count > 0) say("    column top: " + string.Join("; ", tops));
                            foreach (var w in Flow.BatchNotes.Distinct()) say("    note: " + w.Replace("\n", " "));
                            var text = Judge(doc, was, wrong.Values.SelectMany(x => x).ToList(), true, out bool good); Tell(good, what, text);
                            if (mode == "edit") foreach (var (step, fine, note) in Changes(doc, was, ks, state)) Tell(fine, what + ", " + step, note);
                            tg.RollBack();
                        }
                    }
                    if (mode == "common" || mode == "edit") break;
                }
                // one by one, as single connections: the next beam sees what is built (trimmed beams, holes, shared stiffeners)
                foreach (bool rigid in new[] { false, true })
                    using (var tg = new TransactionGroup(doc, "Ook combo"))
                    {
                        tg.Start(); Flow.Warnings.Clear(); var names = new List<string>(); var errs = new List<string>(); var was = new HashSet<string>(ConnectionStore.All(doc).Select(r => r.Id)); bool stuck = false;
                        for (int i = 0; i < sets.Count && !over(); i++)
                        {
                            if (ConnectionStore.All(doc).Any(r => !was.Contains(r.Id) && r.Members[0] == sets[i][0].Id && r.Members.Contains(sets[i][1].Id))) continue;
                            var m = new List<IList<Element>> { sets[i].Select(e => doc.GetElement(e.Id)).ToList() }; var cx = Analyse(doc, m); var list = Offered(doc, 0, new Flow.Pick[1], cx, m, Flow.Built(doc, sets[i][0].Id), true);
                            if (list.Count == 0) { names.Add("-"); stuck = true; continue; }
                            Flow.Warnings.Clear(); var type = (rigid ? list.FirstOrDefault(Registry.IsRigid) : null) ?? list[0]; names.Add(Code(type));
                            var (wrong, _, _) = Flow.BuildEach(doc, new List<(IList<Element>, Flow.Pick)> { (m[0], Choose(doc, type, cx[0][type], m[0])) }); errs.AddRange(wrong.Values.SelectMany(x => x));
                        }
                        var text = Judge(doc, was, errs, true, out bool good); Tell(good && !stuck, "one by one " + string.Join(", ", names) + (turned ? " (other order)" : ""), text + (stuck ? "; a beam has no type left" : "")); tg.RollBack();
                    }
            }
            pass += ok; fail += bad; say($"  {head}{ok} pass, {bad} fail");
        }
        /// <summary>Recommended types: how many choices a branch of the tree has.</summary>
        static readonly Dictionary<string, int> counts = new Dictionary<string, int>();

        /// <summary>What is wrong after a build: overlaps, connections not built, red checks (recommended types only: other types tell before the build),
        /// and the geometry checks of the Self Test.</summary>
        /// <summary>Mode "edit" (Pavel 2026-12-24: never tried by hand): every connection of a common node is changed, replaced and deleted, one after another,
        /// through the same calls as the windows. After each step the other connections have to be whole; at the end the members are as before.</summary>
        static IEnumerable<(string step, bool good, string note)> Changes(Document doc, HashSet<string> was, List<IList<Element>> sets, Dictionary<ElementId, string> state)
        {
            List<ConnectionRecord> Mine() => ConnectionStore.All(doc).Where(r => !was.Contains(r.Id)).ToList();
            (string, bool, string) Look(string step, List<string> errs) { var text = Judge(doc, was, errs, false, out bool good); return (step, good, text); }
            string Gone(List<ElementId> parts, ConnectionRecord now) => parts.Any(id => doc.GetElement(id) != null && now?.Parts.Contains(id) != true) ? "parts of the old connection are left" : null;
            foreach (var id in Mine().Select(r => r.Id).ToList())
            {
                // changed: other bolts, everything else follows
                var r = ConnectionStore.Load(doc, id); if (r == null) { yield return ("change", false, " => the connection is lost: " + id); continue; }
                var type = Registry.Types[r.Kind]; string code = Code(type); int count = Mine().Count; var errs = new List<string>(); string did = "";
                var old = r.Parts.ToList(); Flow.Warnings.Clear();
                try
                {
                    var members = r.Members.Select(doc.GetElement).ToList(); var ctx = Flow.AnalyzeBeside(doc, type, members, id); var fields = type.Fields(doc, ctx);
                    var bolt = fields.FirstOrDefault(f => f.Kind == FieldKind.Choice && f.Options.Count > 1 && f.Options.All(o => o.StartsWith("M", StringComparison.Ordinal)));
                    var rule = new ConnTemplate { Kind = type.Kind, Name = "", Values = new ParamSet(r.Params), Auto = new HashSet<string>(fields.Where(f => f.Kind == FieldKind.Number).Select(f => f.Key)) };
                    ParamSet p = null;
                    if (bolt != null)
                    {
                        int at = bolt.Options.IndexOf(r.Params.S(bolt.Key));
                        foreach (int k in new[] { at - 1, at + 1 }.Where(k => k >= 0 && k < bolt.Options.Count))
                        {
                            rule.Values[bolt.Key] = bolt.Options[k]; var q = AutoSize.Resolve(rule, type, doc, ctx);
                            if (Check.Blocking(type.Evaluate(ctx, q), q) == null) { p = q; did = $"{r.Params.S(bolt.Key)} → {bolt.Options[k]}"; break; }
                        }
                    }
                    if (p == null) { p = new ParamSet(r.Params); did = "rebuilt with the same sizes"; }
                    var now = Flow.Run(doc, type, members, p, r, type.Title); Neighbours.Refresh(doc);
                    if (now.Id != id) errs.Add("the connection has got another id"); if (Gone(old, now) is string g) errs.Add(g);
                    if (Mine().Count != count) errs.Add($"{Mine().Count} connections instead of {count}");
                }
                catch (Exception ex) { errs.Add(ex.Message); Log.Write("Combo edit: " + ex); }
                yield return Look($"{code} changed ({did})", errs);
            }
            foreach (var id in Mine().Select(r => r.Id).ToList())
            {
                // replaced: with the first other type that suits
                var r = ConnectionStore.Load(doc, id); if (r == null) { yield return ("replace", false, " => the connection is lost: " + id); continue; }
                string code = Code(Registry.Types[r.Kind]); var errs = new List<string>(); string did = "no other type suits"; int count = Mine().Count; var old = r.Parts.ToList();
                try
                {
                    var fits = Flow.Instead(doc, r, r.Members.Select(doc.GetElement).ToList()).fits; Flow.Warnings.Clear();
                    foreach (var t in fits.Keys)
                    {
                        var p = AutoSize.Defaults(t, doc, fits[t]); if (Check.Blocking(t.Evaluate(fits[t], p), p) != null) continue;
                        var (done, skipped, _) = Manager.ReplaceRecords(doc, new List<ConnectionRecord> { r }, t, null);
                        if (done != 1) { errs.Add("not replaced with " + Code(t) + ": " + string.Join("; ", skipped)); did = Code(t); break; }
                        did = "→ " + Code(t); if (Gone(old, null) is string g) errs.Add(g); if (Mine().Count != count) errs.Add($"{Mine().Count} connections instead of {count}"); break;
                    }
                }
                catch (Exception ex) { errs.Add(ex.Message); Log.Write("Combo replace: " + ex); }
                yield return Look($"{code} replaced ({did})", errs);
            }
            while (Mine().FirstOrDefault() is ConnectionRecord last)
            {
                string code = Code(Registry.Types[last.Kind]); var errs = new List<string>(); int count = Mine().Count; var old = last.Parts.ToList();
                try
                {
                    errs.AddRange(Manager.RemoveRecords(doc, new List<ConnectionRecord> { last }).failed); if (Gone(old, null) is string g) errs.Add(g);
                    if (Mine().Count != count - 1) errs.Add($"{Mine().Count} connections instead of {count - 1}");
                }
                catch (Exception ex) { errs.Add(ex.Message); Log.Write("Combo delete: " + ex); }
                bool stuck = Mine().Any(r => r.Id == last.Id); yield return Look(code + " deleted", errs); if (stuck) yield break;
            }
            var changed = sets.SelectMany(m => m).Select(e => e.Id).Distinct().Where(id => !SelfTest.SameState(state[id], SelfTest.MemberState(doc.GetElement(id)))).ToList();
            yield return ("all deleted, members as before", changed.Count == 0, changed.Count == 0 ? "" : " => " + string.Join("; ", changed.Select(id => $"{Ids.Value(id)}: {state[id]} became {SelfTest.MemberState(doc.GetElement(id))}")));
        }

        static string Judge(Document doc, HashSet<string> was, List<string> wrong, bool best, out bool good)
        {
            var recs = ConnectionStore.All(doc).Where(r => !was.Contains(r.Id)).ToList(); var errs = new List<string>(wrong); var red = new List<string>();
            foreach (var r in recs)
            {
                string code = Registry.Code(r.Kind);
                try { errs.AddRange(SelfTest.Verify(doc, r, code)); } catch (Exception ex) { errs.Add(code + ": " + ex.Message); }
                try
                {
                    if (Status.Of(r) != Severity.Error) continue;
                    red.Add(code + " red: " + r.State.S("status.notes"));
                }
                catch (Exception ex) { errs.Add(code + ": " + ex.Message); }
            }
            good = errs.Count == 0 && (!best || red.Count == 0);
            var all = errs.Concat(red).Select(x => x.Replace("\n", " ")).Distinct().ToList();
            return all.Count == 0 ? "" : " => " + string.Join(" | ", all.Take(5)) + (all.Count > 5 ? $" | +{all.Count - 5}" : "");
        }
    }
}
