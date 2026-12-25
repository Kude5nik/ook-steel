using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>Developer command "FixTest [min=10] [places=2] [types=P1,R1]" (Pavel 2026-12-25: the button Fix found too little). For every type at
    /// the places of the model each size is spoiled in turn, up and down, and Fix has to bring the check back. Reads only, nothing is built. Log: fix.log.
    /// With "odd": every field gets what a user can type or pick, also nonsense (nothing, letters, 0, -50, 100000) and every option and tick: no crash,
    /// no hang, and a number without sense never leaves the button Create on. With "usual": which types cannot be built, or miss a norm, with the sizes the plugin itself gives.</summary>
    public static class FixTest
    {
        public static void Run(UIApplication ui, string arg)
        {
            var doc = ui.ActiveUIDocument.Document; var a = arg.Split(' ');
            string Opt(string k) => a.FirstOrDefault(x => x.StartsWith(k + "=", StringComparison.Ordinal))?.Substring(k.Length + 1);
            double limit = double.TryParse(Opt("min"), out var lm) ? lm : 10; int most = int.TryParse(Opt("places"), out var pl) ? pl : 2; var only = Opt("types")?.Split(',');
            var folder = Path.GetDirectoryName(Log.PathName); var file = Path.Combine(folder, "fix.log"); var stop = Path.Combine(folder, "ook-stop.txt"); if (File.Exists(stop)) File.Delete(stop);
            void Say(string s) => File.AppendAllText(file, DateTime.Now.ToString("HH:mm:ss ") + s + Environment.NewLine);
            var time = System.Diagnostics.Stopwatch.StartNew(); var done = new Dictionary<string, int>(); int all = 0, fixedNow = 0; long slow = 0;
            bool Over() => time.Elapsed.TotalMinutes > limit || File.Exists(stop);
            Say("=== FixTest " + arg);
            foreach (var g in SelfTest.FindPairs(ui).GroupBy(x => x.col.Id).SelectMany(SelfTest.Storeys))
            {
                if (Over()) break;
                foreach (var m in g.Select(x => (IList<Element>)new List<Element> { x.col, x.beam }).Concat(g.Count > 1 ? new[] { (IList<Element>)new[] { g[0].col }.Concat(g.Select(x => x.beam)).ToList() } : new IList<Element>[0]))
                    foreach (var t in Registry.Types.Values)
                    {
                        var code = Registry.Code(t.Kind) ?? t.Kind; done.TryGetValue(code, out var n);
                        if (Over() || n >= most || only != null && !only.Contains(code)) continue;
                        try
                        {
                            var ctx = t.Analyze(doc, m); done[code] = n + 1; if (a.Contains("usual"))
                            {
                                var l = t.Evaluate(ctx, AutoSize.Defaults(t, doc, ctx)).Where(c => Plain.Of(c) == Meaning.Build || Plain.Of(c) == Meaning.Norm).ToList(); all++; if (l.Count == 0) fixedNow++;
                                foreach (var c in l) Say($"USUAL {code} {string.Join("+", m.Select(e => e.Id + " " + e.Name))}: {Plain.Of(c)}: {c.Text}"); continue;
                            }
                            if (a.Contains("odd")) { Odd(t, code, doc, ctx, Say, ref all, ref fixedNow, ref slow); continue; }
                            One(t, code, doc, ctx, Over, Say, ref all, ref fixedNow, ref slow);
                        }
                        catch (OokException) { }
                        catch (Exception ex) { Say($"BROKEN {code}: {ex}"); }
                    }
            }
            var text = $"FixTest: {fixedNow} of {all} brought back, {done.Count} types, longest {slow} ms, {time.Elapsed.TotalMinutes:0.0} min"; Say("=== DONE " + text); Log.Write(text);
        }

        static void Odd(IConnectionType t, string code, Document doc, object ctx, Action<string> say, ref int all, ref int good, ref long slow)
        {
            var fields = t.Fields(doc, ctx); var usual = AutoSize.Defaults(t, doc, ctx); int mine = 0, ok = 0;
            bool open = Check.Blocking(t.Evaluate(ctx, new ParamSet(usual)), usual) == null;
            foreach (var f in fields.Where(f => f.Kind != FieldKind.Info && f.Applies(fields, usual)))
            {
                if (f.Kind == FieldKind.Choice && !f.Options.Contains(usual.S(f.Key))) say($"NO OPTION {code}: {f.Key} = {usual.S(f.Key)}");
                var tries = f.Kind == FieldKind.Bool ? new[] { usual.B(f.Key) ? "0" : "1" } : f.Kind == FieldKind.Choice ? f.Options.ToArray() : new[] { "", "abc", "0", "-50", "0.4", "7.3", "100000" };
                foreach (var v in tries)
                {
                    all++; mine++; var p = new ParamSet(usual) { [f.Key] = v }; var clock = System.Diagnostics.Stopwatch.StartNew(); string wrong = null; List<Check> l = null;
                    try { l = t.Evaluate(ctx, p); } catch (OokException ex) { wrong = f.Kind == FieldKind.Number ? null : "refused: " + ex.Message; } catch (Exception ex) { wrong = "CRASH " + ex.GetType().Name + " " + ex.StackTrace?.Split('\n').FirstOrDefault()?.Trim(); }
                    long ms = clock.ElapsedMilliseconds; slow = Math.Max(slow, ms); if (ms > 500) wrong = $"slow, {ms} ms";
                    if (l != null && f.Kind == FieldKind.Number && f.Inner == null && open && f.Slip(v, usual.D(f.Key)) == null && (v == "" || v == "abc" || v == "-50" || v == "100000") && l.All(c => c.Level != Severity.Error)) wrong = "taken as " + p.S(f.Key) + (l.Any(c => c.Level == Severity.Warning) ? ", only a warning" : "");
                    if (l != null && l.Any(c => c.Text.Contains("NaN") || c.Text.Contains("∞") || c.Text.Contains("Infinity"))) wrong = "NaN: " + l.First(c => c.Text.Contains("NaN") || c.Text.Contains("∞") || c.Text.Contains("Infinity")).Text;
                    if (f.Kind == FieldKind.Number && f.Slip(usual.S(f.Key), usual.D(f.Key)) is string no) wrong = $"the usual {usual.S(f.Key)} {no}";
                    if (wrong == null) { good++; ok++; } else say($"ODD {code}: {f.Key} ({f.Label}) = \"{v}\": {wrong}");
                }
            }
            say($"{code}: {ok} of {mine}");
        }

        static void One(IConnectionType t, string code, Document doc, object ctx, Func<bool> over, Action<string> say, ref int all, ref int good, ref long slow)
        {
            var fields = t.Fields(doc, ctx); var usual = AutoSize.Defaults(t, doc, ctx); int mine = 0, ok = 0;
            var size = new AutoSize(fields, p => t.Evaluate(ctx, p));
            var known = new HashSet<string>(t.Evaluate(ctx, new ParamSet(usual)).Where(c => c.Level >= Severity.Warning).Select(AutoSize.Rule));
            foreach (var f in fields.Where(f => f.Inner == null && f.Kind == FieldKind.Number && f.Applies(fields, usual)))
                foreach (double k in new[] { 0.4, 2.2 })
                {
                    if (over()) return;
                    double was = usual.D(f.Key); if (was <= 0) continue;
                    var p = new ParamSet(usual); p.Set(f.Key, Math.Max(1, Math.Round(was * k)));
                    List<Check> bad; try { bad = t.Evaluate(ctx, new ParamSet(p)).Where(c => c.Level >= Severity.Warning && !known.Contains(AutoSize.Rule(c))).ToList(); } catch (OokException) { continue; }
                    foreach (var c in bad.Take(1))
                    {
                        all++; mine++; var clock = System.Diagnostics.Stopwatch.StartNew(); var auto = fields.Where(x => x.Key != f.Key).Select(x => x.Key).ToList();
                        // the other failures of the spoiled set are left as known, as in the window: each has a Fix of its own
                        var sets = size.Repair(p, c.Text, auto, out _); slow = Math.Max(slow, clock.ElapsedMilliseconds);
                        bool back = sets.Count > 0 && sets.All(s => t.Evaluate(ctx, new ParamSet(s)).All(x => x.Level < Severity.Warning || AutoSize.Rule(x) != AutoSize.Rule(c)));
                        if (back) { good++; ok++; } else say($"NOT FIXED {code}: {f.Key} {U.F(was)} -> {p.S(f.Key)}: {c.Text}");
                    }
                }
            say($"{code}: {ok} of {mine}");
        }
    }
}
