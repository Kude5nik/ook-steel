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
        int Bad(List<Check> l) => l.Sum(c => _known != null && _known.Contains(Rule(c)) ? 0 : c.Level == Severity.Error ? 1000 : c.Level == Severity.Warning ? 1 : 0);

        /// <summary>"Fix" next to a failed check: the nearest sizes with which this check passes and nothing new fails. The values marked Auto
        /// move first, then also those typed by hand. Null when sizes alone cannot do it.</summary>
        public ParamSet Repair(ParamSet now, string text, ICollection<string> auto)
        {
            var failed = Eval(now, out _).Where(c => c.Level >= Severity.Warning).ToList();
            var one = failed.FirstOrDefault(c => c.Text == text); if (one == null) return null;
            string rule = Rule(one);
            _known = new HashSet<string>(failed.Select(Rule).Where(r => r != rule));
            try
            {
                foreach (var free in new[] { auto, _fields.Where(f => f.Kind == FieldKind.Number || f.Kind == FieldKind.Choice).Select(f => f.Key).ToList() })
                {
                    var q = Tune(now, free);
                    if (Bad(Eval(q, out var after)) == 0) return after;
                }
                return null;
            }
            finally { _known = null; }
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

        class State { public ParamSet P; public int Bad; public double Cost; public List<Check> Checks; }

        static bool IsCount(FieldDef f) => f.Kind == FieldKind.Number && f.Unit == "";
        static bool IsLeg(FieldDef f) => f.Key.StartsWith("kf", StringComparison.Ordinal);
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
        public ParamSet Tune(ParamSet start, ICollection<string> free)
        {
            var l0 = Eval(start, out var a0);
            var best = new State { P = a0, Bad = Bad(l0), Cost = 0, Checks = l0 };
            if (best.Bad == 0) return best.P;
            var movable = _fields.Where(f => f.Inner == null && free.Contains(f.Key) && (f.Kind == FieldKind.Number || f.Kind == FieldKind.Choice)).ToList();
            var open = new List<State> { best }; var seen = new HashSet<string>();
            string Id(ParamSet p) => string.Join("|", movable.Select(f => p.S(f.Key)));
            seen.Add(Id(best.P));
            var time = System.Diagnostics.Stopwatch.StartNew();
            for (int round = 0; round < 14 && open.Count > 0 && best.Bad > 0 && time.ElapsedMilliseconds < MaxMs; round++)
            {
                var s = open.OrderBy(x => x.Bad).ThenBy(x => x.Cost).First(); open.Remove(s);
                var failing = new HashSet<string>(s.Checks.Where(c => c.Level >= Severity.Warning).Select(c => c.Text));
                foreach (var f in movable)
                {
                    var moves = Moves(f, s.P).OrderBy(m => m.cost).ToList();
                    // a field matters only when a failing check follows it
                    bool matters = false;
                    foreach (var probe in f.Kind == FieldKind.Choice ? moves.Take(2) : IsCount(f) || IsLeg(f) ? moves.Take(2) : moves.Skip(6).Take(2).Concat(moves.Where(m => U.TryParse(m.v, out var w) && Math.Abs(Math.Abs(w - s.P.D(f.Key)) - 20) < 1e-6)))
                    {
                        var t = new ParamSet(s.P) { [f.Key] = probe.v };
                        var texts = new HashSet<string>(Eval(t, out _).Where(c => c.Level >= Severity.Warning).Select(c => c.Text));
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
                        if (n.Bad < best.Bad || (n.Bad == best.Bad && n.Cost < best.Cost - 1e-9)) best = n;
                        if (n.Bad <= s.Bad + 1) open.Add(n);
                    }
                }
                // keep the search narrow
                if (open.Count > 40) open = open.OrderBy(x => x.Bad).ThenBy(x => x.Cost).Take(40).ToList();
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
            for (int n = count == null ? 0 : 1; n <= (count == null ? 0 : 14); n++)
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
        /// Reason: the check that stops it at each end.</summary>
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
                var time = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < 80 && s > 10 && time.ElapsedMilliseconds < MaxMs; i++, s += 5 * dir)
                    if (Fit(p, size, s, free, out int bad) != null && bad <= ok) last = s;
                    else if (Fit(p, size, s + 5 * dir, free, out bad) != null && bad <= ok) { }   // a single gap between two bolt patterns
                    else break;
                return (last, Why(last + 5 * dir));
            }
            var (lo, w1) = Go(-1); var (hi, w2) = Go(1);
            return (lo, hi, w1, w2);
        }
        public static string Rule(Check c) => new string(c.Text.Where(ch => !char.IsDigit(ch) && ch != '.' && ch != '-').ToArray());
    }
}
