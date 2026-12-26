using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Automatic sizes shared by every subtype (Pavel 2026-12-22): values marked Auto are moved by the smallest steps until the
    /// detailing checks pass, and bolts are placed to suit a plate size typed by hand. Works only through the fields and the
    /// checks of a subtype, so a new subtype gets it without code of its own.
    /// </summary>
    public class AutoSize
    {
        readonly Func<ParamSet, List<Check>> _evaluate;
        readonly List<FieldDef> _fields;
        /// <summary>Number of evaluations done (for the log).</summary>
        public int Count { get; private set; }
        /// <summary>Longest search, so that the window never hangs; the best set found so far is used.</summary>
        const int MaxMs = 2500;

        public AutoSize(List<FieldDef> fields, Func<ParamSet, List<Check>> evaluate) { _fields = fields; _evaluate = evaluate; }

        /// <summary>Defaults of a subtype for these members, tuned until its checks pass where sizes can do it.</summary>
        public static ParamSet Defaults(IConnectionType type, Document doc, object ctx)
        {
            var p = type.Defaults(doc, ctx);
            try
            {
                var fields = type.Fields(doc, ctx); var time = System.Diagnostics.Stopwatch.StartNew();
                var a = new AutoSize(fields, v => type.Evaluate(ctx, v));
                var q = a.Tune(p, new HashSet<string>(fields.Where(f => f.Kind == FieldKind.Number || f.Kind == FieldKind.Choice).Select(f => f.Key)));
                var changed = fields.Where(f => f.Inner == null && f.Kind != FieldKind.Info && p.S(f.Key) != q.S(f.Key)).Select(f => $"{f.Key} {p.S(f.Key)}→{q.S(f.Key)}").ToList();
                if (changed.Count > 0) Log.Write($"Auto sizes {type.Kind}: " + string.Join("; ", changed) + $" ({a.Count} checks, {time.ElapsedMilliseconds} ms)");
                return q;
            }
            catch (Exception ex) when (!(ex is OokException)) { Log.Write("Auto sizes: " + ex); return p; }
        }

        /// <summary>Parameters of a connection that follows a template (or the window): its fixed values, the rest fitted to these members.</summary>
        public static ParamSet Resolve(ConnTemplate t, IConnectionType type, Document doc, object ctx)
        {
            var def = Defaults(type, doc, ctx);
            var fields = type.Fields(doc, ctx);
            var p = new AutoSize(fields, v => type.Evaluate(ctx, v)).Solve(def, t.Values, t.Auto);
            p[Templates.Key] = t.Name;
            return p;
        }

        /// <summary>Fixed values as given, Auto values from the defaults and then fitted to the fixed ones: a fixed plate size sets its bolts,
        /// and the checks move what is left. Always starts from the defaults, so the result does not depend on the order of typing.</summary>
        public ParamSet Solve(ParamSet defaults, ParamSet values, ICollection<string> auto)
        {
            var p = new ParamSet(defaults); var free = new HashSet<string>(auto);
            foreach (var f in _fields.Where(f => f.Kind != FieldKind.Info && f.Inner == null))
                if (!auto.Contains(f.Key) && values.ContainsKey(f.Key)) p[f.Key] = values[f.Key];
            var locked = new HashSet<string>();
            // sizes that follow from typed bolts: the plate stays centred
            foreach (var f in _fields.Where(f => f.Inner != null && f.Centre != null && auto.Contains(f.Centre)))
            {
                double s0 = Size(defaults, f), s1 = Size(p, f);
                if (Math.Abs(s1 - s0) > 1e-6) Recentre(p, f, s0, s1);
            }
            foreach (var f in _fields.Where(f => f.Inner != null && !auto.Contains(f.Key) && U.TryParse(values.S(f.Key), out _)))
            {
                var q = Fit(p, f, values.D(f.Key), free, out _);
                if (q == null) continue;
                p = q;
                foreach (var k in f.Inner) locked.Add(k);
                // other values that are part of this size too (the gap to the column in a plate width): moved for the sake of a check
                // they would change the size that was typed (Pavel 2026-12-23: 145 typed, 252 came out)
                double s0 = Size(p, f);
                foreach (var g in _fields.Where(x => x.Kind == FieldKind.Number && x.Inner == null && free.Contains(x.Key) && !locked.Contains(x.Key)))
                {
                    var t = new ParamSet(p); t.Set(g.Key, IsCount(g) ? p.D(g.Key) + 1 : p.D(g.Key) + 10);
                    if (Math.Abs(Size(t, f) - s0) > 0.6) locked.Add(g.Key);
                }
            }
            free.ExceptWith(locked);
            return Tune(p, free);
        }

        // ---------- checks as a measure ----------

        List<Check> Eval(ParamSet p, out ParamSet after)
        {
            Count++; after = new ParamSet(p);
            return _evaluate(after);
        }
        /// <summary>Rules that already fail and are not being repaired (Repair): they do not count.</summary>
        HashSet<string> _known;
        int Bad(List<Check> l) => l.Sum(c => _known != null && _known.Contains(Rule(c)) ? 0 : c.Level == Severity.Error ? 1000 : c.Level == Severity.Warning || _exact && c.Slack ? 1 : 0);

        /// <summary>The usual values for these members: Fix also tries to put a changed value back.</summary>
        public Func<ParamSet> Usual;

        /// <summary>"Fix" next to a failed check (Pavel 2026-12-25: it found too little, a leg typed as 20 where 9.6 is allowed was called impossible):
        /// up to three sets of sizes with which this check passes and nothing new fails, the smallest change first. Three ways are searched: small steps
        /// from the present sizes, every value of every single field, and every bolt size with every plate thickness, its distances following the bolt.
        /// Values marked Auto cost less to move than those typed by hand. None found: clash = what fails instead once this check passes.</summary>
        public List<ParamSet> Repair(ParamSet now, string text, ICollection<string> auto, out List<Check> clash)
        {
            clash = null; var none = new List<ParamSet>();
            var failed = Eval(now, out var start).Where(c => c.Level >= Severity.Warning).ToList();
            var one = failed.FirstOrDefault(c => c.Text == text); if (one == null) return none;
            string rule = Rule(one);
            _known = new HashSet<string>(failed.Select(Rule).Where(r => r != rule));
            var time = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var all = _fields.Where(f => f.Inner == null && (f.Kind == FieldKind.Number || f.Kind == FieldKind.Choice) && f.Applies(_fields, now)).ToList();
                var keys = all.Select(f => f.Key).ToList(); var good = new List<State>(); var near = new List<State>(); var seen = new HashSet<string>();
                string Id(ParamSet p) => string.Join("|", all.Select(f => p.S(f.Key)));
                void Try(ParamSet p)
                {
                    if (!seen.Add(Id(p))) return;
                    List<Check> l; ParamSet after;
                    try { l = Eval(p, out after); } catch (OokException) { return; }
                    var s = new State { P = after, Bad = Bad(l), Checks = l, Cost = Way(start, after, all, auto) };
                    if (s.Bad == 0) good.Add(s); else if (!l.Any(c => c.Level >= Severity.Warning && Rule(c) == rule)) near.Add(s);
                }
                foreach (var free in new[] { auto, keys }) Try(Tune(now, free, 600));
                if (Usual?.Invoke() is ParamSet usual) foreach (var f in all.Where(f => usual.ContainsKey(f.Key))) Try(Put(now, f, usual[f.Key], keys));
                // a plate that grows stays centred, or keeps its place: the one that fits between the flanges counts
                foreach (var f in all) foreach (var v in Values(f, now, text)) { Try(Put(now, f, v, keys)); Try(new ParamSet(now) { [f.Key] = v }); }
                var bolts = all.Where(IsBolt).ToList(); var plates = all.Where(IsThickness).ToList();
                foreach (var b in bolts)
                    foreach (var m in b.Options)
                    {
                        double d0 = Diameter(now.S(b.Key)), d1 = Diameter(m); if (d0 <= 0 || d1 <= 0) continue;
                        // the distances grow and shrink with the bolt
                        var scaled = new ParamSet(now) { [b.Key] = m };
                        if (d0 != d1) foreach (var f in all.Where(IsDistance)) scaled.Set(f.Key, U.Ceil5(now.D(f.Key) * d1 / d0));
                        foreach (var q in new[] { new ParamSet(now) { [b.Key] = m }, scaled })
                        {
                            Try(q);
                            foreach (var t in plates) foreach (var v in t.Options) if (time.ElapsedMilliseconds < MaxMs) Try(new ParamSet(q) { [t.Key] = v });
                        }
                    }
                // sets with which this check passes but another one fails: small steps from there
                foreach (var s in near.OrderBy(s => s.Bad).ThenBy(s => s.Cost).Take(16).ToList())
                {
                    if (time.ElapsedMilliseconds > 2 * MaxMs) break;
                    Try(Tune(s.P, keys, 250));
                }
                if (good.Count == 0)
                {
                    var best = near.OrderBy(s => s.Bad).ThenBy(s => s.Cost).FirstOrDefault();
                    clash = best?.Checks.Where(c => c.Level >= Severity.Warning && !_known.Contains(Rule(c))).OrderByDescending(c => c.Level).ToList();
                    return none;
                }
                // one set for each group of fields that change; a set that changes more fields than another one, those included, says nothing new
                var res = new List<State>();
                foreach (var s in good.OrderBy(s => s.Cost))
                {
                    var c = Changed(s.P); if (c.Count == 0 || res.Any(r => !Changed(r.P).Except(c).Any())) continue;
                    res.Add(s); if (res.Count == 3) break;
                }
                List<string> Changed(ParamSet p) => all.Where(f => !Same(start.S(f.Key), p.S(f.Key))).Select(f => f.Key).ToList();
                return res.Select(s => s.P).ToList();
            }
            finally { Log.Write($"Fix: {text}: {Count} checks, {time.ElapsedMilliseconds} ms"); _known = null; }
        }
        static bool Same(string a, string b) => U.TryParse(a, out var x) && U.TryParse(b, out var y) ? Math.Abs(x - y) < 0.0051 : (a ?? "") == (b ?? "");
        static bool IsBolt(FieldDef f) => f.Kind == FieldKind.Choice && f.Options.Count > 0 && f.Options.All(o => Diameter(o) > 0);
        static bool IsThickness(FieldDef f) => f.Kind == FieldKind.Choice && f.Options.Count > 0 && f.Options.All(o => U.TryParse(o, out _));
        static double Diameter(string m) => m != null && m.StartsWith("M", StringComparison.Ordinal) && U.TryParse(m.Substring(1), out var d) ? d : 0;
        /// <summary>Bolt pitch, gauge and edge distances by their letters on the sketch (p1, p2, g, e1, e2, eb, ex, mx…).</summary>
        static bool IsDistance(FieldDef f) => f.Kind == FieldKind.Number && !IsCount(f) && !IsLeg(f) && f.Sym.Length > 0 && f.Sym.Length <= 3 && (f.Sym == "g" ? f.Key.StartsWith("p", StringComparison.Ordinal) : "epm".IndexOf(f.Sym[0]) >= 0) && f.Sym != "pr";
        /// <summary>One value put in; a plate that grows or shrinks stays centred.</summary>
        ParamSet Put(ParamSet s, FieldDef f, string v, ICollection<string> free)
        {
            var t = new ParamSet(s) { [f.Key] = v };
            foreach (var size in _fields.Where(x => x.Inner != null && x.Centre != null && x.Centre != f.Key && x.Inner.Contains(f.Key) && free.Contains(x.Centre)))
                try { Recentre(t, size, Size(s, size), Size(t, size)); } catch (OokException) { }
            return t;
        }
        /// <summary>All values worth trying for one field: every option, bolt numbers up to 14, legs up to 25, lengths in 5 mm steps and the numbers of the failed check.</summary>
        static IEnumerable<string> Values(FieldDef f, ParamSet p, string text)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (f.Kind == FieldKind.Choice) return IsBolt(f) || IsThickness(f) ? f.Options : Enumerable.Empty<string>();
            if (IsCount(f)) return Enumerable.Range(Math.Min(1, p.I(f.Key)), 15).Select(i => i.ToString(inv));
            if (IsLeg(f)) return Enumerable.Range(3, 23).Select(i => i.ToString(inv));
            double v = p.D(f.Key), top = Math.Max(2 * v, v + 150), step = top > 1000 ? U.Ceil5(top / 200) : 5;
            var l = Enumerable.Range(1, (int)(top / step)).Select(i => i * step).Where(x => Math.Abs(x - v) > 1e-6);
            if (!IsPitch(f)) l = l.Concat(Plain.Numbers(text).SelectMany(x => new[] { Math.Ceiling(x), Math.Floor(x) }).Where(x => x > 0 && x <= Math.Max(top, 1500)));
            return l.Distinct().Select(x => x.ToString("R", inv));
        }
        /// <summary>How far a set is from the present one: the same measure as for the small steps; a value typed by hand counts one more.</summary>
        static double Way(ParamSet a, ParamSet b, List<FieldDef> fields, ICollection<string> auto)
        {
            double sum = 0;
            foreach (var f in fields)
            {
                if (Same(a.S(f.Key), b.S(f.Key))) continue;
                if (!auto.Contains(f.Key)) sum += 1;
                if (f.Kind == FieldKind.Choice) sum += (IsBolt(f) ? 2 : 0.4) * Math.Abs(f.Options.IndexOf(a.S(f.Key)) - f.Options.IndexOf(b.S(f.Key)));
                else { double x = a.D(f.Key), y = Math.Abs(b.D(f.Key) - x); sum += IsCount(f) ? 0.3 * y : IsLeg(f) ? 0.1 * y : y / Math.Max(x, 25); }
            }
            return sum;
        }
        /// <summary>The fields that a failed check follows, the one that helps most first (at most three): each is moved a little and the check is read again.</summary>
        public List<string> Causes(ParamSet now, Check check)
        {
            string topic = Plain.Topic(check.Text);
            double Miss(ParamSet p) => Eval(p, out _).Where(c => c.Level >= Severity.Warning && Plain.Topic(c.Text) == topic).Select(Plain.Miss).DefaultIfEmpty(0).Max();
            double start = Miss(now); var res = new List<(string key, double gain)>();
            foreach (var f in _fields.Where(f => f.Inner == null && f.Kind != FieldKind.Info && f.Applies(_fields, now)))
            {
                IEnumerable<string> tries;
                if (f.Kind == FieldKind.Bool) tries = new[] { now.B(f.Key) ? "0" : "1" };
                else if (f.Kind == FieldKind.Choice || IsCount(f) || IsLeg(f)) tries = Moves(f, now).OrderBy(m => m.cost).Take(2).Select(m => m.v);
                else { double v = now.D(f.Key), d = Math.Max(5, v * 0.15); tries = new[] { v + d, v - d }.Where(x => x >= 0).Select(x => x.ToString("R", System.Globalization.CultureInfo.InvariantCulture)); }
                double best = 0;
                foreach (var v in tries.ToList())
                    try { best = Math.Max(best, start - Miss(new ParamSet(now) { [f.Key] = v })); } catch (OokException) { }
                // a tick removes the part: only when no size helps
                if (best > 1e-6) res.Add((f.Key, f.Kind == FieldKind.Bool ? best / 1000 : best));
            }
            if (res.Count == 0) return new List<string>();
            double top = res.Max(r => r.gain);
            return res.Where(r => r.gain >= 0.3 * top).OrderByDescending(r => r.gain).Take(3).Select(r => r.key).ToList();
        }
        double Size(ParamSet p, FieldDef f) { Eval(p, out var a); return a.D(f.Key); }
        static void Recentre(ParamSet p, FieldDef f, double before, double after) =>
            p.Set(f.Centre, Math.Round((p.D(f.Centre) - (after - before) / 2) * 2) / 2);

        // ---------- smallest change that passes ----------

        class State { public ParamSet P; public int Bad; public double Cost; public List<Check> Checks; public double By => _by ?? (_by = Math.Round(Checks.Sum(c => c.By), 2)).Value; double? _by; }

        static bool IsCount(FieldDef f) => f.Kind == FieldKind.Number && f.Unit == "";
        static bool IsLeg(FieldDef f) => f.Kind == FieldKind.Number && (f.Key.StartsWith("kf", StringComparison.Ordinal) || f.Label.StartsWith("Weld leg", StringComparison.Ordinal));
        /// <summary>Distance between bolts (EN letters p1, p2): kept in 5 mm steps, never 33.33 (Pavel 2026-12-23).</summary>
        static bool IsPitch(FieldDef f) => f.Kind == FieldKind.Number && (f.Sym == "p1" || f.Sym == "p2");
        static bool On5(double v) => Math.Abs(v / 5 - Math.Round(v / 5)) < 1e-6;
        /// <summary>Steps from v to the multiples of 5 around it.</summary>
        static IEnumerable<double> To5(double v) => Enumerable.Range(-12, 37).Select(i => (Math.Round(v / 5) + i) * 5 - v);

        /// <summary>Other values of a field, near ones first: (value, how much it costs to go there).</summary>
        static IEnumerable<(string v, double cost)> Moves(FieldDef f, ParamSet p)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (f.Kind == FieldKind.Choice)
            {
                bool bolt = f.Options.Count > 0 && f.Options.All(o => o.StartsWith("M", StringComparison.Ordinal) && o.Length > 1 && char.IsDigit(o[1]));
                if (!bolt && !f.Options.All(o => U.TryParse(o, out _))) yield break;   // only thicknesses and bolt sizes
                int i = f.Options.IndexOf(p.S(f.Key)); if (i < 0) yield break;
                for (int s = 1; s <= 3; s++)
                    foreach (int j in new[] { i + s, i - s })
                        if (j >= 0 && j < f.Options.Count) yield return (f.Options[j], (bolt ? 2 : 0.4) * s);
                yield break;
            }
            double v = p.D(f.Key);
            if (IsCount(f)) { for (int s = 1; s <= 3; s++) { yield return (((int)v + s).ToString(inv), 0.3 * s); if (v - s >= 0) yield return (((int)v - s).ToString(inv), 0.3 * s); } yield break; }
            if (IsLeg(f)) { for (int s = 1; s <= 4; s++) { yield return ((v + s).ToString(inv), 0.1 * s); if (v - s >= 3) yield return ((v - s).ToString(inv), 0.1 * s); } yield break; }
            double scale = Math.Max(v, 25);
            if (IsPitch(f))
            {
                foreach (double s in To5(v).Where(s => Math.Abs(s) > 1e-6 && v + s > 0).OrderBy(Math.Abs).Take(24)) yield return ((v + s).ToString("R", inv), Math.Abs(s) / scale);
                yield break;
            }
            foreach (double s in new double[] { 1, 2, 3, 5, 10, 15, 20, 25, 30, 40, 50, 60, 80, 100 })
                foreach (double w in new[] { v + s, v - s })
                    if (w > 0) yield return (w.ToString("R", inv), s / scale + (Math.Abs(w % 5) > 1e-6 && Math.Abs(v % 5) < 1e-6 ? 0.08 : 0));
        }

        /// <summary>Moves the free values by the smallest steps until the checks pass; values that are not free never change. When a check
        /// cannot be met by sizes, the set with the fewest violations is returned.</summary>
        public ParamSet Tune(ParamSet start, ICollection<string> free, int maxMs = MaxMs)
        {
            var p = Search(start, free, maxMs); var end = Eval(p, out _);
            // a plate over the column edge: a smaller bolt can need a narrower plate, several sizes away from the present ones (P5 with a beam at the edge, 2026-12-25)
            if (end.Any(c => c.Over) && _fields.FirstOrDefault(f => IsBolt(f) && free.Contains(f.Key)) is FieldDef bolt)
                foreach (var m in bolt.Options.TakeWhile(o => o != p.S(bolt.Key)).Reverse().ToList())
                {
                    var q = Search(new ParamSet(p) { [bolt.Key] = m }, free, Math.Min(maxMs, 400)); var l = Eval(q, out _);
                    if (Bad(l) < Bad(end)) { p = q; end = l; }
                    if (!end.Any(c => c.Over)) break;
                }
            if (!end.Any(c => c.Slack)) return p;
            // a plate up to 2 mm over the column edge passes, but where a length can do it the plate ends at the edge (Pavel 2026-12-25)
            _exact = true;
            try
            {
                var q = Search(p, _fields.Where(f => f.Kind == FieldKind.Number && !IsCount(f) && !IsLeg(f) && free.Contains(f.Key)).Select(f => f.Key).ToList(), Math.Min(maxMs, 600));
                _exact = false; return Bad(Eval(q, out _)) <= Bad(Eval(p, out _)) ? q : p;
            }
            finally { _exact = false; }
        }
        /// <summary>Checks met only by the slack of 2 mm count as failed.</summary>
        bool _exact;
        bool Fails(Check c) => c.Level >= Severity.Warning || _exact && c.Slack;

        ParamSet Search(ParamSet start, ICollection<string> free, int maxMs)
        {
            var l0 = Eval(start, out var a0);
            var best = new State { P = a0, Bad = Bad(l0), Cost = 0, Checks = l0 };
            if (best.Bad == 0) return best.P;
            var movable = _fields.Where(f => f.Inner == null && free.Contains(f.Key) && (f.Kind == FieldKind.Number || f.Kind == FieldKind.Choice)).ToList();
            var open = new List<State> { best }; var seen = new HashSet<string>();
            string Id(ParamSet p) => string.Join("|", movable.Select(f => p.S(f.Key)));
            seen.Add(Id(best.P));
            var time = System.Diagnostics.Stopwatch.StartNew();
            // 14 rounds always, up to 50 while it is quick: D1 beside R4w stopped one step short (Pavel 2026-12-25)
            for (int round = 0; round < (time.ElapsedMilliseconds < 300 ? 50 : 14) && open.Count > 0 && best.Bad > 0 && time.ElapsedMilliseconds < maxMs; round++)
            {
                var s = open.OrderBy(x => x.Bad).ThenBy(x => x.By).ThenBy(x => x.Cost).First(); open.Remove(s);
                var failing = new HashSet<string>(s.Checks.Where(Fails).Select(c => c.Text));
                foreach (var f in movable)
                {
                    var moves = Moves(f, s.P).OrderBy(m => m.cost).ToList();
                    // a field matters only when a failing check follows it
                    bool matters = false;
                    foreach (var probe in f.Kind == FieldKind.Choice ? moves.Take(2) : IsCount(f) || IsLeg(f) ? moves.Take(2) : moves.Skip(6).Take(2).Concat(moves.Where(m => U.TryParse(m.v, out var w) && Math.Abs(Math.Abs(w - s.P.D(f.Key)) - 20) < 1e-6)))
                    {
                        var t = new ParamSet(s.P) { [f.Key] = probe.v };
                        var texts = new HashSet<string>(Eval(t, out _).Where(Fails).Select(c => c.Text));
                        if (failing.Any(x => !texts.Contains(x))) { matters = true; break; }
                    }
                    if (!matters) continue;
                    foreach (var (v, cost) in moves)
                    {
                        var t = new ParamSet(s.P) { [f.Key] = v };
                        // a plate that grows or shrinks stays centred
                        foreach (var size in _fields.Where(x => x.Inner != null && x.Centre != null && x.Centre != f.Key && x.Inner.Contains(f.Key) && free.Contains(x.Centre)))
                            Recentre(t, size, s.P.D(size.Key), Size(t, size));
                        if (!seen.Add(Id(t))) continue;
                        var l = Eval(t, out var after);
                        var n = new State { P = after, Bad = Bad(l), Cost = s.Cost + cost, Checks = l };
                        if (n.Bad < best.Bad || n.Bad == best.Bad && (n.By < best.By - 1e-6 || n.By < best.By + 1e-6 && n.Cost < best.Cost - 1e-9)) best = n;
                        if (n.Bad <= s.Bad + 1) open.Add(n);
                    }
                }
                // keep the search narrow
                if (open.Count > 40) open = open.OrderBy(x => x.Bad).ThenBy(x => x.By).ThenBy(x => x.Cost).Take(40).ToList();
            }
            return best.P;
        }

        // ---------- plate size typed, bolts placed to suit ----------

        /// <summary>Bolt rows, pitches and edge distances that give the plate size "target", as close to the present ones as the checks allow.
        /// Only values in "free" (ticked Auto) move, one set by hand stays; pitches go in 5 mm steps and the edges take the rest (Pavel 2026-12-23).
        /// bad: violations of the result. Null when the size cannot be reached at all.</summary>
        public ParamSet Fit(ParamSet p, FieldDef size, double target, ICollection<string> free, out int bad)
        {
            bad = int.MaxValue;
            var inner = size.Inner.Select(k => _fields.FirstOrDefault(f => f.Key == k)).Where(f => f != null && f.Kind == FieldKind.Number && free.Contains(f.Key)).ToList();
            var count = inner.FirstOrDefault(IsCount); var lens = inner.Where(f => !IsCount(f)).ToList();
            if (inner.Count == 0) return null;
            double s0 = Size(p, size);
            var cand = new List<(ParamSet p, double cost)>();
            int n0 = count == null ? 0 : p.I(count.Key);
            int most = Math.Max(14, Math.Min(60, (int)(target / 60) + 2));   // a long plate takes more rows
            for (int n = count == null ? 0 : 1; n <= (count == null ? 0 : most); n++)
            {
                var b = new ParamSet(p); if (count != null) b.Set(count.Key, n);
                // the size is a sum of the lengths: measure how often each one counts
                double sb = Size(b, size);
                var a = lens.Select(f => { var t = new ParamSet(b); t.Set(f.Key, b.D(f.Key) + 100); return Math.Round((Size(t, size) - sb) / 100 * 2) / 2; }).ToArray();
                double rest = target - sb;
                void Add(params (int i, double d)[] ch)
                {
                    var t = new ParamSet(b); double cost = count == null ? 0 : 0.02 * Math.Abs(n - n0);
                    foreach (var (i, d) in ch)
                    {
                        double v0 = b.D(lens[i].Key), v = Math.Round((v0 + d) * 100) / 100; if (v <= 0) return;
                        t.Set(lens[i].Key, v); cost += Math.Pow(d / Math.Max(v0, 10), 2) + (Math.Abs(v - Math.Round(v)) > 1e-6 ? 0.02 : 0) + (On5(v) ? 0 : IsPitch(lens[i]) ? 0.5 : 0.01);
                    }
                    if (size.Centre != null && free.Contains(size.Centre)) Recentre(t, size, s0, target);
                    cand.Add((t, cost));
                }
                if (Math.Abs(rest) < 0.5) Add();
                for (int i = 0; i < lens.Count; i++)
                {
                    if (a[i] == 0) continue;
                    Add((i, rest / a[i]));
                    for (int j = 0; j < lens.Count; j++)
                        if (j != i && a[j] != 0)
                            foreach (double e in IsPitch(lens[j]) ? To5(b.D(lens[j].Key)) : Enumerable.Range(-40, 101).Select(x => (double)x))
                                if (e != 0) Add((j, e), (i, (rest - a[j] * e) / a[i]));
                }
            }
            ParamSet best = null; int tried = 0;
            foreach (var (t, _) in cand.OrderBy(x => x.cost))
            {
                if (++tried > 80) break;
                var l = Eval(t, out var after);
                if (Math.Abs(after.D(size.Key) - target) > 1) continue;
                int v = Bad(l);
                if (v < bad) { bad = v; best = after; if (v == 0) break; }
            }
            return best;
        }

        /// <summary>Limits of a plate size: how far it can go from the present value while the bolts still fit and nothing new fails.
        /// Reason: the check that stops it at each end. An end where nothing stops it is open (infinite; Pavel 2026-12-26: 760 was only the last
        /// length the search had tried), and so is one that the search did not reach in time.</summary>
        public (double lo, double hi, string loWhy, string hiWhy) Range(ParamSet p, FieldDef size, ICollection<string> free)
        {
            double s0 = Size(p, size); var l0 = Eval(p, out _); int ok = Bad(l0);
            var known = new HashSet<string>(l0.Where(c => c.Level >= Severity.Warning).Select(Rule));
            string Why(double s)
            {
                var q = Fit(p, size, s, free, out _); if (q == null) return null;
                return Eval(q, out _).Where(c => c.Level >= Severity.Warning && !known.Contains(Rule(c))).OrderByDescending(c => c.Level).FirstOrDefault()?.Text;
            }
            (double, string) Go(int dir)
            {
                double last = s0, s = dir > 0 ? Math.Floor(s0 / 5) * 5 + 5 : Math.Ceiling(s0 / 5) * 5 - 5;
                var time = System.Diagnostics.Stopwatch.StartNew(); bool stopped = false;
                for (int i = 0; i < 80 && s > 10 && time.ElapsedMilliseconds < MaxMs; i++, s += 5 * dir)
                    if (Fit(p, size, s, free, out int bad) != null && bad <= ok) last = s;
                    else if (Fit(p, size, s + 5 * dir, free, out bad) != null && bad <= ok) { }   // a single gap between two bolt patterns
                    else { stopped = true; break; }
                if (!stopped) return (dir > 0 ? double.PositiveInfinity : 0, null);
                return (last, Why(last + 5 * dir));
            }
            var (lo, w1) = Go(-1); var (hi, w2) = Go(1);
            return (lo, hi, w1, w2);
        }
        public static string Rule(Check c) => new string(c.Text.Where(ch => !char.IsDigit(ch) && ch != '.' && ch != '-').ToArray());
    }
}
