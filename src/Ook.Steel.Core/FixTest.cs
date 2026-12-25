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
    /// the places of the model each size is spoiled in turn, up and down, and Fix has to bring the check back. Reads only, nothing is built. Log: fix.log.</summary>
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
                            var ctx = t.Analyze(doc, m); done[code] = n + 1;
                            One(t, code, doc, ctx, Over, Say, ref all, ref fixedNow, ref slow);
                        }
                        catch (OokException) { }
                        catch (Exception ex) { Say($"BROKEN {code}: {ex}"); }
                    }
            }
            var text = $"FixTest: {fixedNow} of {all} brought back, {done.Count} types, longest {slow} ms, {time.Elapsed.TotalMinutes:0.0} min"; Say("=== DONE " + text); Log.Write(text);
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
