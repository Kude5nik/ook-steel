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

        public static Dictionary<string, string> Of(IEnumerable<IConnectionType> fits, Func<IConnectionType, object> ctxOf)
        {
            var res = new Dictionary<string, string>(); var all = fits.ToDictionary(t => t.Kind.Substring(t.Kind.IndexOf('.') + 1));
            BeamColumnCtx C(string kind) => all.TryGetValue(kind, out var t) ? ctxOf(t) as BeamColumnCtx : null;
            int Takes(string kind) => Flow.Covered.TryGetValue("BeamColumn." + kind, out var n) ? n : 0;   // mass placement only
            void First(params (string kind, bool ok, string why)[] list)
            {
                foreach (var (kind, ok, why) in list)
                    if (ok && all.TryGetValue(kind, out var t)) { res[t.Kind] = why; return; }
            }
            const string tube = "welded to the tube in the shop, no bolts into the closed section", shop = "all welds to the tube are made in the shop, only bolts on site",
                bolted = "welds in the shop, only bolts on site", many = "one connection for all beams at this level, welds to the tube in the shop",
                cap = "the beam lies on the cap plate, few parts and easy erection";
            double depth = C("FinPlate")?.hb ?? 0; bool round = C("FinPlate")?.Round == true;
            var box = C("FinPlateTube") ?? C("FinPlateThrough"); double slim = box == null ? 0 : box.ColFaceB / box.ColFaceTf;
            First(   // pinned
                ("FinPlate", round, tube),
                ("EndPlateFull", depth > FinDepth, "deep beam, the plate over the full depth keeps its end from twisting (SCI P358)"),
                ("FinPlate", true, "one plate and one line of bolts, the easiest to erect"),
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
