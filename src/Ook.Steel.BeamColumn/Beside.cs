using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Several beam-column connections at one place of a column (Pavel 2026-12-23): which single types have one for all beams,
    /// and what to advise when two connections overlap.</summary>
    static class Beside
    {
        const string Cat = "BeamColumn.";
        static string Short(string kind) => kind.StartsWith(Cat, StringComparison.Ordinal) ? kind.Substring(Cat.Length) : kind;

        /// <summary>The subtype for several beams made of the same joints; null when there is none.</summary>
        static string ForMany(string kind)
        {
            switch (Short(kind))
            {
                case "ExtendedEndPlate": return Cat + "TwoSidedExtended";
                case "EndPlateWeb": return Cat + "TwoSidedWebEndPlates";
                case "TubeExternalDiaphragms": case "TubeThroughDiaphragms": case "TubeStubSplice":
                case "RoundExternalRing": case "RoundThroughDiaphragms": case "RoundStubSplice": return kind + "Multi";
                default: return null;
            }
        }

        /// <summary>Connections beside the new one that one subtype for all their beams can replace. Tubes: 2–4 beams (C2m, C3m: up to 6), on a round tube at
        /// any angle (three at 120°); I columns: two opposite beams.</summary>
        public static (IConnectionType type, List<ConnectionRecord> others, List<Element> members)? Join(Document doc, IConnectionType type, IList<Element> members)
        {
            string many = ForMany(type.Kind);
            if (many == null || members.Count != 2 || !Registry.Types.TryGetValue(many, out var better)) return null;
            var all = members.ToList(); var others = new List<ConnectionRecord>();
            foreach (var r in ConnectionStore.All(doc).Where(r => (r.Kind == type.Kind || r.Kind == many) && r.Members.Count > 1 && r.Members[0] == members[0].Id))
            {
                var beams = r.Members.Skip(1).Select(doc.GetElement).ToList();
                if (beams.Any(b => b == null || all.Any(x => x.Id == b.Id))) continue;
                var set = all.Concat(beams).ToList();
                try
                {
                    // another storey, another side: the subtype itself refuses them
                    var ctx = better.Analyze(doc, set);
                    if (ctx is TwoSidedCtx t)
                    {
                        if (set.Count != 3 || Math.Abs(U.Mm((t.C2.Pc - t.C1.Pc).DotProduct(t.C1.Up))) > 300 || Math.Abs(t.C2.BeamLineOnColA - t.C1.BeamLineOnColA) > 300) continue;
                        // common bolts (D2) need the same level and web line: its checks tell
                        if (better.Evaluate(ctx, better.Defaults(doc, ctx)).Any(c => c.Level == Severity.Error)) continue;
                    }
                }
                catch (OokException) { continue; }
                catch (Exception ex) { Log.Write("Join: " + ex.Message); continue; }
                all = set; others.Add(r);
            }
            return others.Count == 0 ? ((IConnectionType, List<ConnectionRecord>, List<Element>)?)null : (better, others, all);
        }

        /// <summary>Joints between the column flanges: the beam runs up to the web.</summary>
        static readonly HashSet<string> Web = new HashSet<string> { "EndPlateWeb", "EndPlateFullWeb", "SeatWeb", "SeatAnglesWeb", "AngleCleatsWeb", "TwoSidedWebEndPlates" };
        internal static bool AtWeb(string kind) => Web.Contains(Short(kind));
        static bool Diaphragms(string k) => k.StartsWith("Tube", StringComparison.Ordinal) || k.StartsWith("Round", StringComparison.Ordinal);

        /// <summary>What to do, the best way first; correcting by hand is the last one.</summary>
        public static List<string> Advice(ConnectionRecord mine, ConnectionRecord other, IEnumerable<string> pairs)
        {
            string a = Short(mine.Kind), b = Short(other.Kind); var res = new List<string>(); var parts = pairs.ToList();
            bool ribs = parts.Any(p => p.Contains("stiffener"));
            if (Diaphragms(a) || Diaphragms(b))
                res.Add((a + b).Contains("Round")
                    ? "Delete the separate connections at this level and build one for all beams: C1m, C2m or C3m (beams at any angle in plan, up to 6 with C2m and C3m)."
                    : "Delete the separate connections at this level and build one for all beams: S1m, S2m or S3m (2 to 4 beams, one on each side of the tube).");
            if (a == "FinPlateThrough" || b == "FinPlateThrough")
                res.Add("Take H1 instead of H2: its plate is welded to the face of the tube and does not pass through it.");
            if (Web.Contains(a) || Web.Contains(b))
                res.Add("Take P1w for the beam at the column web: this beam ends outside the column flanges and does not meet the stiffeners or bolts between them.");
            if (a == "FlangePlatesWeb" || b == "FlangePlatesWeb")
                res.Add("Switch off the column stiffeners of the connection on the column flange: with beams of one depth the flange plates of R4w do their work.");
            else if (ribs && !Web.Contains(a) && !Web.Contains(b))
                res.Add("Beams of different depth: bring the lower stiffeners to one level with the haunch of R5, or switch the stiffeners of one connection off and check the column by calculation.");
            if (parts.Any(p => p.Contains("beam / beam")))
                res.Add("The beams themselves meet: shorten one of them, or give it a joint that ends farther from the column (P1w, R6, S3m, C3m).");
            if ((a == "EndPlateTube" || b == "EndPlateTube") && parts.Any(p => p.Contains("bolt / bolt")))
                res.Add("The ends of the blind bolts meet inside the tube: move the plate of one connection up or down by half a bolt pitch, or take H1 for one of the beams.");
            res.Add("Change the sizes of one of the connections (Edit Connection): plate height and width, bolt rows, thickness.");
            res.Add("If no other type fits, keep the connection and correct the parts by hand.");
            return res;
        }
    }
}
