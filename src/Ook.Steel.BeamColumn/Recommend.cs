using System;
using System.Collections.Generic;
using System.Linq;
using Ook.Steel.Core;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Subtypes marked "Recommended" in the subtype window (Pavel 2026-12-23): one pinned and one rigid at most (and a cap plate where the beam can also lie on the column), chosen by usual
    /// practice (SCI P358 for pinned joints, shop welding and site bolting for rigid ones). The window lists them first.</summary>
    static class Recommend
    {
        /// <summary>Deepest beam for a fin plate by SCI P358 (UB 610), above it the full depth end plate holds the beam end better.</summary>
        const double FinDepth = 615;

        const int Never = 1000;

        /// <summary>Remarks of the checks on the default sizes; Never: this type cannot be recommended for these members.</summary>
        static int Remarks(IConnectionType t, object ctx)
        {
            var doc = (ctx as BeamColumnCtx ?? (ctx as TwoSidedCtx)?.C1 ?? (ctx as TubeMultiCtx)?.C1 ?? (ctx as CapCtx)?.C)?.Column?.Document; if (doc == null) return 0;
            try
            {
                var bad = t.Evaluate(ctx, AutoSize.Defaults(t, doc, ctx)).Where(c => c.Level >= Severity.Warning).ToList();
                // a plate that hangs over the column, or diaphragms where other beams stand: another joint is needed, not other sizes
                if (bad.Any(c => c.Level == Severity.Error || c.Text.Contains("Plate within the column flange width") || c.Text.Contains("Plate within the tube width") || c.Text.StartsWith("Other beams frame into", StringComparison.Ordinal))) return Never;
                // P1w always has the bolts far from the web: a known remark, no reason for another type
                return bad.Count(c => c.Text.Contains("Not met") && !c.Text.Contains("Bolt line from the weld"));
            }
            catch (OokException) { return Never; }
        }

        public static Dictionary<string, string> Of(IEnumerable<IConnectionType> fits, Func<IConnectionType, object> ctxOf)
        {
            var res = new Dictionary<string, string>(); var all = fits.ToDictionary(t => t.Kind.Substring(t.Kind.IndexOf('.') + 1));
            BeamColumnCtx C(string kind) => all.TryGetValue(kind, out var t) ? ctxOf(t) as BeamColumnCtx : null;
            int Takes(string kind) => Flow.Covered.TryGetValue("BeamColumn." + kind, out var n) ? n : 0;   // mass placement only
            void First(params (string kind, bool ok, string why)[] list)
            {
                // the first one whose default sizes pass the checks for these members; when none does, the one with the fewest remarks (Pavel 2026-12-24)
                IConnectionType best = null; string text = null; int least = Never;
                foreach (var (kind, ok, why) in list)
                {
                    if (!ok || !all.TryGetValue(kind, out var t)) continue;
                    int n = Remarks(t, ctxOf(t)); if (n < least) { best = t; text = why; least = n; }
                    if (n == 0) break;
                }
                if (best != null) res[best.Kind] = text;
            }
            const string tube = "welded to the tube in the shop, no bolts into the closed section", shop = "all welds to the tube are made in the shop, only bolts on site",
                bolted = "welds in the shop, only bolts on site", many = "one connection for all beams at this level, welds to the tube in the shop",
                cap = "the beam lies on the cap plate, few parts and easy erection",
                deep = "deep beam, the plate over the full depth keeps its end from twisting (SCI P358)";
            // common nodes (Pavel 2026-12-24): only those that Flow.Compose could size for the selected beams come here
            string common = new[] { "K5", "K5s", "K1", "K2" }.FirstOrDefault(all.ContainsKey), stiff = new[] { "K3", "K4" }.FirstOrDefault(all.ContainsKey);
            var texts = new Dictionary<string, string> {
                ["K5"] = all.TryGetValue("K5", out var k5) && ctxOf(k5) is CommonView kv && kv.Joined ? "the usual ridge: beams bolted together over the column, purlins pass over them" : cap,
                ["K5s"] = cap, ["K1"] = "no bolts through the column, the easiest to erect", ["K2"] = bolted,
                ["K3"] = "the usual frame: rigid main beams, pinned secondary ones", ["K4"] = "rigid in both directions" };
            foreach (var k in new[] { common, stiff }) if (k != null) res[all[k].Kind] = texts[k];
            if (common != null || stiff != null) return res;
            if (all.TryGetValue("K6", out var k6))
            {
                res[k6.Kind] = tube;
                First(("TubeStubSpliceMulti", true, many), ("RoundStubSpliceMulti", true, many));
                return res;
            }
            double depth = C("FinPlate")?.hb ?? 0; bool round = C("FinPlate")?.Round == true;
            var box = C("FinPlateTube") ?? C("FinPlateThrough"); double slim = box == null ? 0 : box.ColFaceB / box.ColFaceTf;
            First(   // pinned
                ("FinPlate", round, tube),
                ("EndPlateFull", depth > FinDepth, deep),
                ("FinPlate", true, "one plate and one line of bolts, the easiest to erect"),
                ("EndPlate", true, bolted),
                ("EndPlateFullWeb", (C("EndPlateFullWeb")?.hb ?? 0) > FinDepth, deep),
                // one beam at the web: the end plate has the shorter lever arm and needs no stiffening (SCI P358; Pavel 2026-12-24); beams on both sides would share bolts
                ("EndPlateWeb", C("EndPlateWeb") is BeamColumnCtx w && !Between.Opposite(w.Column.Document, w), bolted),
                ("FinPlateWeb", true, "the bolts are outside the column flanges and easy to reach"),
                ("FinPlateThrough", slim > 35, $"the tube wall is slender (b0/t0 = {U.F(slim)} > 35), the plate passes through both walls"),
                ("FinPlateTube", true, tube),
                ("CapThrough", true, cap), ("CapTwoEnds", true, cap), ("CapEnd", true, cap));
            if (!res.Keys.Any(Registry.OnTop.Contains)) First(("CapThrough", true, cap), ("CapTwoEnds", true, cap), ("CapEnd", true, cap)); // the beam can also lie on the column
            First(   // rigid
                // beams on both flanges: one connection for the two, unless it takes fewer of the selected beams
                ("TwoSidedExtended", Takes("TwoSidedExtended") >= Takes("ExtendedEndPlate"), "one connection for both beams, common column stiffeners"),
                ("ExtendedEndPlate", true, bolted), ("TwoSidedExtended", true, bolted),
                ("FlangePlatesWeb", true, "the usual rigid joint to a column web"),
                ("TubeStubSpliceMulti", true, many), ("RoundStubSpliceMulti", true, many), ("TubeStubSplice", true, shop), ("RoundStubSplice", true, shop),
                ("CapRigid", true, "bolts on both sides of the column carry the moment"));
            return res;
        }
    }
}
