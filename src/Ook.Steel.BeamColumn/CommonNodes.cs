using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>K1–K5 (Pavel 2026-12-24): common nodes of an I column with main beams at its flanges and secondary beams at its web, for 2 to 4 beams.
    /// The most frequent place of a frame: the beams differ in depth and level and share the space between the column flanges.</summary>
    static class CommonNodes
    {
        static CommonNode Node(string code, string title, string text) => new CommonNode("BeamColumn." + code, title, text, () => IsoCards.Card(code));
        internal static readonly CommonNode
            K1 = Node("K1", "Fin plates for all beams", "Pinned. Main beams on fin plates at the column flanges, secondary beams on a long fin plate at the web, bolts outside the flanges."),
            K2 = Node("K2", "End plates for all beams", "Pinned. End plates bolted to the column flanges and to its web; two secondary beams share the bolts through the web."),
            K3 = Node("K3", "Rigid main beams, secondary beams on a stiffened fin plate", "Rigid for the main beams (extended end plates), pinned for the secondary ones: their fin plate runs from column stiffener to column stiffener and is welded to them and to the web."),
            K4 = Node("K4", "Rigid in both directions", "Rigid for all beams. Main beams with extended end plates; the flange plates of the secondary beams are the column stiffeners of the main ones, their web plate runs between them."),
            K5 = Node("K5", "Main beam on the column, secondary beams below", "Pinned on the column. The main beam lies on its cap plate (two beams are joined there by end plates), the secondary beams end at the column web below it on fin plates."),
            K5s = Node("K5s", "Two main beams with a gap on the column, secondary beams below", "Pinned. The main beams end on the column with a gap, each on its half of the cap plate, the secondary beams end at the column web below it on fin plates."),
            K6 = Node("K6", "Fin plates for all beams (tube column)", "Pinned. 2 to 6 beams round a tube, each on its own fin plate welded to the tube in the shop. The beams may differ in depth and level.");
        internal static readonly CommonNode[] All = { K1, K2, K3, K4, K5, K5s, K6 };

        static IConnectionType T(string kind) => Registry.Types["BeamColumn." + kind];

        public static List<CommonPlan> Of(Document doc, IList<IList<Element>> sets, IList<Dictionary<IConnectionType, object>> ctxs)
        {
            var none = new List<CommonPlan>(); int n = sets.Count; if (n < 2) return none;
            // where each beam stands: at a flange, at the web, on the column
            var side = new BeamColumnCtx[n]; var over = new bool[n];
            for (int i = 0; i < n; i++)
            {
                side[i] = ctxs[i].Values.OfType<BeamColumnCtx>().FirstOrDefault(c => !c.Over);
                over[i] = ctxs[i].Keys.Any(t => Registry.OnTop.Contains(t.Kind));
                if (side[i] == null && !over[i]) return none;
            }
            var any = side.FirstOrDefault(c => c != null) ?? ctxs.SelectMany(c => c.Values).OfType<CapCtx>().Select(c => c.C).FirstOrDefault();
            if (any == null) return none;
            if (any.Round || any.Box) return side.All(c => c != null) ? new List<CommonPlan> { OnTube(doc, sets, ctxs, side) } : none;
            var web = Enumerable.Range(0, n).Where(i => side[i] != null && !side[i].ToFlange).ToList();
            var main = Enumerable.Range(0, n).Where(i => side[i] != null && side[i].ToFlange).ToList();
            // the highest main beam comes first: its connection gets the cap plate
            main = main.OrderByDescending(i => Math.Round(Between.Z(side[i], side[i].Pc) + side[i].yTop)).ToList();
            var on = Enumerable.Range(0, n).Where(i => over[i] && !web.Contains(i)).ToList();
            if (web.Count == 0 || main.Count + on.Count == 0) return none;

            string crowd = null;
            foreach (var g in new[] { main, web })
                if (g.Count > 2 || g.Count == 2 && side[g[0]].N.DotProduct(side[g[1]].N) > 0) crowd = "Two beams stand at the same side of the column: only one beam per side.";
            string noMain = web.Count + main.Count < n ? "A beam lies on the column: take K5." : null;
            var view = View(side, main, web, main.Count == 0); var lies = on.Count == 0 ? view : ViewOn(side, main, web, on, on.Select(i => ctxs[i].Values.OfType<CapCtx>().Select(c => c.S[0].M).DefaultIfEmpty(0).First()).ToList());   // K5: the beams on the column
            bool Has(int i, string kind) => ctxs[i].Keys.Any(t => t.Kind == "BeamColumn." + kind);
            CommonPlan New(CommonNode k, string why = null) => new CommonPlan { Node = k, View = view, Why = crowd ?? why };
            // adds the first type of the list that suits the beam
            bool Put(CommonPlan p, int i, ParamSet set, params string[] kinds)
            {
                var k = kinds.FirstOrDefault(x => Has(i, x));
                if (k != null) { p.Add(i, T(k), set); return true; }
                if (p.Why == null) p.Why = $"{Registry.Code("BeamColumn." + kinds[0])} does not suit beam {Ids.Value(sets[i][1].Id)}: {Why(doc, T(kinds[0]), sets[i])}";
                return false;
            }
            bool Pair(List<int> g, string kind) => g.Count == 2 && ctxs[g[0]].Keys.FirstOrDefault(t => t.Kind == "BeamColumn." + kind) is IConnectionType t2 && t2 is IAllMembers a && a.AllMembers(ctxs[g[0]][t2]).Any(e => e.Id == sets[g[1]][1].Id);

            var k1 = New(K1, noMain); if (k1.Why == null) { foreach (int i in main) Put(k1, i, null, "FinPlate"); foreach (int i in web) Put(k1, i, null, "FinPlateWeb"); }

            var k2 = New(K2, noMain);
            if (k2.Why == null)
            {
                foreach (int i in main) Put(k2, i, null, "EndPlate");
                if (web.Count == 1) Put(k2, web[0], null, "EndPlateWeb");
                else if (Pair(web, "TwoSidedWebEndPlates")) k2.Add(web[0], T("TwoSidedWebEndPlates"));
                else k2.Why = "The two beams at the column web cannot share their bolts: their tops or webs are not in line. Take K1 or K3.";
            }

            var k3 = New(K3, noMain);
            if (k3.Why == null)
            {
                if (Pair(main, "TwoSidedExtended")) k3.Add(main[0], T("TwoSidedExtended")); else foreach (int i in main) Put(k3, i, null, "ExtendedEndPlate");
                foreach (int i in web) Put(k3, i, null, "FinPlateWeb");
            }

            var k4 = New(K4, noMain);
            if (k4.Why == null)
            {
                var skip = Shared(doc, side, main, web, ctxs);
                if (Pair(main, "TwoSidedExtended")) k4.Add(main[0], T("TwoSidedExtended"), skip); else foreach (int i in main) Put(k4, i, skip, "ExtendedEndPlate");
                var opposite = Facing(doc, web, ctxs); foreach (int i in web) Put(k4, i, opposite, "FlangePlatesWeb");
                if (k4.Why != null && web.Any(i => side[i].SlopeDeg > 0.5)) k4.Why += " Take K3: its fin plate also holds a sloped beam.";
            }

            var k5 = New(K5, on.Count == 0 ? "The main beams end at the side of the column: K5 needs a beam that lies on the column." : on.Count > 2 || on.Count + web.Count < n ? "Only one line of main beams can lie on the column."
                : web.Select(i => Between.MeetsMain(ctxs[on[0]].Values.OfType<CapCtx>().First(), side[i], "K5")).FirstOrDefault(w => w != null));
            k5.View = lies;
            if (k5.Why == null)
            {
                if (on.Count == 1) Put(k5, on[0], null, "CapThrough", "CapEnd");
                else if (Pair(on, "CapRidge")) k5.Add(on[0], T("CapRidge"));
                else k5.Why = "The two main beams do not meet on the column: " + Why(doc, T("CapRidge"), sets[on[0]]);
                foreach (int i in web) Put(k5, i, null, "FinPlateWeb");
            }
            var res = new List<CommonPlan> { k1, k2, k3, k4, k5 }; if (on.Count != 2) return res;
            // two beams meet on the column (Pavel 2026-12-24, ridge): joined by end plates, or each on its half of the cap plate
            k5.View = lies.On(true); var k5s = New(K5s, on.Count + web.Count < n ? k5.Why : Pair(on, "CapTwoEnds") ? null : "The two main beams do not meet on the column: " + Why(doc, T("CapTwoEnds"), sets[on[0]])); k5s.View = lies.On(false);
            if (k5s.Why == null) { k5s.Add(on[0], T("CapTwoEnds")); foreach (int i in web) Put(k5s, i, null, "FinPlateWeb"); }
            res.Add(k5s); return res;
        }

        /// <summary>K6 (Pavel 2026-12-24): a fin plate for every beam round a tube, one step for all.</summary>
        static CommonPlan OnTube(Document doc, IList<IList<Element>> sets, IList<Dictionary<IConnectionType, object>> ctxs, BeamColumnCtx[] side)
        {
            var c0 = side[0]; var v = new CommonView { Tube = true, Round = c0.Round, Yaws = side.Select(c => Math.Atan2(-c.Oh.Y, -c.Oh.X) * 180 / Math.PI).ToArray(), Slopes = side.Select(c => c.SlopeDeg < 0.5 ? 0 : -c.O.DotProduct(c.Up) > 0 ? c.SlopeDeg : -c.SlopeDeg).ToArray(), Top = Capped.AtTop(side) };
            var plan = new CommonPlan { Node = K6, View = v }; var t = T(c0.Round ? "FinPlate" : "FinPlateTube");
            // the highest beam first: its connection gets the cap plate
            foreach (int i in Enumerable.Range(0, side.Length).OrderByDescending(k => Math.Round(Between.Z(side[k], side[k].Pc) + side[k].yTop)))
            {
                if (ctxs[i].ContainsKey(t)) plan.Add(i, t);
                else if (plan.Why == null) plan.Why = $"{Registry.Code(t.Kind)} does not suit beam {Ids.Value(sets[i][1].Id)}: {Why(doc, t, sets[i])}";
                for (int j = 0; j < i; j++)
                {
                    BeamColumnCtx a = side[i], b = side[j]; double za = Between.Z(a, a.Pc), zb = Between.Z(b, b.Pc);
                    if (za + a.yBot > zb + b.yTop || zb + b.yBot > za + a.yTop) continue;   // one above the other
                    if (a.N.DotProduct(b.N) > (a.Round ? 0.9 : 0.7) && plan.Why == null)    // round: less than about 25° between them
                        plan.Why = $"Beams {Ids.Value(sets[j][1].Id)}, {Ids.Value(sets[i][1].Id)}: " + (a.Round ? "too close to each other in plan." : "both at one side of the tube at the same height.");
                }
            }
            return plan;
        }

        static string Why(Document doc, IConnectionType t, IList<Element> m)
        {
            try { t.Analyze(doc, m); return "?"; } catch (OokException ex) { return ex.Message; }
        }

        /// <summary>K4: stiffeners of the main beams whose place the flange plates of the secondary beams take, and the column top: a cap plate when the
        /// secondary beam lies low enough for it; at one height with the main beams the upper flange plates close the column top themselves.</summary>
        static ParamSet Shared(Document doc, BeamColumnCtx[] side, List<int> main, List<int> web, IList<Dictionary<IConnectionType, object>> ctxs)
        {
            var set = new ParamSet(); if (main.Count == 0) return set;
            var r4 = T("FlangePlatesWeb"); var plates = new List<ColumnPlate>();
            foreach (int i in web)
                if (ctxs[i].TryGetValue(r4, out var cx) && r4 is FlangePlates f) { var c = (BeamColumnCtx)cx; plates.AddRange(f.ColumnPlates(c, AutoSize.Defaults(r4, doc, c))); }
            if (plates.Count == 0) return set;
            var m0 = side[main[0]]; var m = m0.Plumb(0); double z = Between.Z(m, m.Pc), top = z + m.yTop; bool through = InclinedRib.Suits(doc, m0);
            var ups = plates.Where(r => r.OfBeam).GroupBy(r => r.Side).Select(g => g.Max(r => r.Hi)).ToList(); var t = CapCtx.Of(m0);
            if (Capped.AtColumnTop(doc, t))
            {
                double under = top - Math.Max(12, m.tfTop) - 5 - (through ? Math.Tan(m0.SlopeDeg * Math.PI / 180) * t.CD : 0);
                if (ups.All(h => h <= under - 60)) set.Set("capS", true);
                else if (!through && ups.All(h => Math.Abs(h - top) <= 35)) { set.Set("capS", true); set.Set("capNo", true); set.Set("capOwn", false); set.Set("skipTop", true); }
            }
            if (through) return set;   // these stiffeners follow the slope
            bool Near(double level) => plates.Any(r => r.Hi + 25 > level && r.Lo - 25 < level);
            if (Near(z + m.yTop - m.tfTop / 2)) set.Set("skipTop", true);
            if (Near(z + m.yBot + m.tfBot / 2)) set.Set("skipBot", true);
            return set;
        }

        /// <summary>Two beams at the column web with their flanges at one height: the flange plates of each stand where the column stiffeners of the other would, and
        /// do their work. Null: no such pair.</summary>
        static ParamSet Facing(Document doc, List<int> web, IList<Dictionary<IConnectionType, object>> ctxs)
        {
            if (web.Count != 2 || !(T("FlangePlatesWeb") is FlangePlates f)) return null;
            var l = web.Select(i => ctxs[i].TryGetValue(f, out var cx) ? f.ColumnPlates((BeamColumnCtx)cx, AutoSize.Defaults(f, doc, cx)).Where(r => r.OfBeam).ToList() : null).ToList();
            if (l.Any(x => x == null) || !Between.InPlace(l[0], l[1]) || !Between.InPlace(l[1], l[0])) return null;
            var set = new ParamSet(); set.Set("stiff", false); set.Set("stiffBy", true); return set;
        }

        /// <summary>K5: the picture shows a ridge when both beams fall from the column, no other slopes.</summary>
        static CommonView ViewOn(BeamColumnCtx[] side, List<int> main, List<int> web, List<int> on, List<double> slopes)
        {
            var v = View(side, new List<int>(), web, true); v.Mains = main.Count + on.Count; v.Lower = false;
            v.Roof = on.Count == 2 && slopes.All(m => m < -0.008) ? 1 : 0; return v;
        }

        /// <summary>K1 to K4: main beams at the sides of the column, also when they could lie on it (Pavel 2026-12-25). onlyOn: they can only lie on it.</summary>
        static CommonView View(BeamColumnCtx[] side, List<int> main, List<int> web, bool onlyOn)
        {
            var v = new CommonView { Mains = onlyOn ? 2 : main.Count, Seconds = web.Count, Top = onlyOn };
            var w = side[web[0]]; v.Channel = w.Channel; v.Falls = w.SlopeDeg < 0.5 ? 0 : w.O.DotProduct(w.Up) > 0 ? 1 : -1; double Top(BeamColumnCtx c) => Between.Z(c, c.Pc) + c.yTop;
            var ms = main.Select(i => side[i]).ToList(); if (ms.Count == 0) return v;
            v.Lower = Top(w) < ms.Max(Top) - 30;
            v.Top = Capped.AtTop(ms);
            var rise = ms.Select(c => c.SlopeDeg < 0.5 ? 0 : -c.O.DotProduct(c.Up) > 0 ? 1 : -1).ToList();
            v.Roof = rise.All(r => r == 0) ? 0 : rise.Count == 2 && rise[0] * rise[1] < 0 ? 2 : rise.Count == 1 ? 2 : rise.All(r => r < 0) ? 1 : 0;
            return v;
        }
    }
}
