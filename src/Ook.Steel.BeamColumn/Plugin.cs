using System.Collections.Generic;
using System.Linq;
using Ook.Steel.Core;
using Ook.Steel.Core.UI;

namespace Ook.Steel.BeamColumn
{
    public class Plugin : IOokPlugin
    {
        /// <summary>Slope limits shown on the cards; the same values as in the Require calls and MaxSlope of the subtypes.</summary>
        static readonly Dictionary<string, double> MaxSlope = new Dictionary<string, double> {
            ["FinPlate"] = 45, ["FinPlateWeb"] = 45, ["FinPlateTube"] = 45, ["FinPlateThrough"] = 45,
            ["EndPlate"] = Sloped.Max, ["EndPlateWeb"] = Sloped.Max, ["EndPlateFull"] = Sloped.Max, ["EndPlateFullWeb"] = Sloped.Max, ["EndPlateTube"] = Sloped.Max, ["Seat"] = Sloped.Max,
            ["ExtendedEndPlate"] = Sloped.Max, ["FlushEndPlate"] = Sloped.Max, ["HaunchedEndPlate"] = Sloped.Max, ["TwoSidedExtended"] = Sloped.Max,
            ["Welded"] = Sloped.Max, ["StubSplice"] = Sloped.Max, ["TubeStubSplice"] = Sloped.Max, ["RoundStubSplice"] = Sloped.Max,
            ["CapThrough"] = 45, ["CapEnd"] = 45, ["CapTwoEnds"] = 45, ["CapRidge"] = 30, ["CapRigid"] = 45, ["CapEaves"] = 15 };

        static (double max, double slope, bool? up) SlopeOf(string kind, object ctx)
        {
            MaxSlope.TryGetValue(kind.Substring(kind.IndexOf('.') + 1), out var max);
            if (ctx is CapCtx t) return (max, t.S.Count == 1 ? System.Math.Abs(t.S[0].SlopeDeg) : 0, null);
            if (!(ctx is BeamColumnCtx c)) return (max, 0, null);
            if (kind == "BeamColumn.Seat" && c.Round) max = 0;   // P3 on a round tube: horizontal beams only
            return (max, c.SlopeDeg, -c.O.DotProduct(c.Up) > 0);
        }

        /// <summary>Directions of the slopes that a card shows; places that differ in them are drawn level.</summary>
        static string SlopesOf(object ctx)
        {
            string One(BeamColumnCtx c) => c.SlopeDeg < 0.5 ? "0" : c.O.DotProduct(c.Up) > 0 ? "-" : "+";
            return ctx is BeamColumnCtx b ? One(b) : ctx is TwoSidedCtx d ? One(d.C1) + One(d.C2)
                : ctx is TubeMultiCtx m ? string.Concat(m.C.Select(One)) : ctx is CapCtx t ? string.Concat(t.S.Select(x => System.Math.Abs(x.SlopeDeg) < 0.5 ? "0" : x.SlopeDeg > 0 ? "+" : "-")) : "";
        }

        /// <summary>What the isometric card shows of the picked members.</summary>
        static Sketch CardOf(string kind, object ctx, bool many)
        {
            var v = new IsoView(); string node = kind.Substring(kind.IndexOf('.') + 1);
            MemberKind Col(BeamColumnCtx c) => c.Round ? MemberKind.ColumnRoundTube : c.Box ? MemberKind.ColumnSquareTube : MemberKind.ColumnI;
            double Rise(BeamColumnCtx c) => many ? 0 : -c.O.DotProduct(c.Up) > 0 ? c.SlopeDeg : -c.SlopeDeg;   // + = up from the column
            var side = ctx as BeamColumnCtx ?? (ctx as TwoSidedCtx)?.C1 ?? (ctx as TubeMultiCtx)?.C.OrderByDescending(c => Between.Z(c, c.Pc) + c.yTop).First();   // the highest beam decides on the column top
            if (ctx is TwoSidedCtx pair && Between.Z(pair.C2, pair.C2.Pc) + pair.C2.yTop > Between.Z(pair.C1, pair.C1.Pc) + pair.C1.yTop + 5) side = pair.C2;
            if (side != null && !node.StartsWith("Cap", System.StringComparison.Ordinal))
                try { (v.Top, v.Level, v.Far) = Capped.Ends(side, IsoCards.HasCap(node)); }
                catch (OokException) { }   // the card is only a picture: a column that cannot be read shows running on
            if (many) v.Far = null;   // the beams are drawn level
            if (ctx is BeamColumnCtx b) { v.Col = Col(b); v.Channel = b.Channel; v.Slopes = new[] { Rise(b) }; v.Yaw = many || b.Round || b.SkewDeg < 0.5 ? 0 : b.N.CrossProduct(-b.Oh).DotProduct(b.Up) > 0 ? b.SkewDeg : -b.SkewDeg; }
            else if (ctx is CommonView k) v.Common = k;
            else if (ctx is TwoSidedCtx d) v.Slopes = new[] { Rise(d.C1), Rise(d.C2) };
            else if (ctx is TubeMultiCtx m)
                v.Yaws = m.C.Select(c => System.Math.Atan2(-c.Oh.Y, -c.Oh.X) * 180 / System.Math.PI).ToArray();
            else if (ctx is CapCtx t)
            {
                v.Col = Col(t.C); v.Channel = t.C.Channel; v.Cross = t.Cross;
                if (t.S.Count > 0) { v.Slopes = t.S.Select(x => many ? 0 : x.SlopeDeg).ToArray(); v.End = t.S.Count == 1 && !double.IsNaN(t.S[0].EndS); }
            }
            return IsoCards.Card(node, v);
        }

        /// <summary>Picture of a type or common node for "All connection types" in the chosen position; way: 0 level, 1 at an angle in plan, 2 rising, 3 falling from
        /// the column. no: why the type cannot stand like that (its usual picture then); note: what the picture does not show.</summary>
        static (Sketch card, string no, string note) SampleOf(string kind, bool top, int way)
        {
            const string onTop = "Only at the column top", level = "Horizontal beams only", square = "Only beams square to the column";
            string node = kind.Substring(kind.IndexOf('.') + 1); bool cap = node.StartsWith("Cap", System.StringComparison.Ordinal), multi = node.EndsWith("Multi", System.StringComparison.Ordinal);
            (Sketch, string, string) No(string why) => (Registry.Picture(Registry.Types.TryGetValue(kind, out var t) ? t : CommonNodes.All.First(k => k.Kind == kind)), why, null);
            if (CommonNodes.All.Any(k => k.Kind == kind))
            {
                bool over = node == "K5" || node == "K5s", tube = node == "K6"; if (over && !top) return No(onTop);
                if (way == 1 && !tube && node != "K1" && node != "K3" && !over) return No(square);
                var c = new CommonView { Top = top, Lower = over, Ends = node == "K5s", Tube = tube, Round = tube, Yaws = tube && way == 1 ? Uneven : null, Roof = tube || way < 2 ? 0 : way == 2 ? 2 : 1 };
                return (IsoCards.Card(node, new IsoView { Common = c }), null, way == 1 && !tube ? "The secondary beams can stand at an angle in plan; the picture shows them square" : way >= 2 && tube ? "The beams can slope; the picture shows them level" : null);
            }
            if (cap && !top) return No(onTop);
            bool round = node.StartsWith("Round", System.StringComparison.Ordinal), fin = node == "FinPlate" || node == "FinPlateWeb" || node == "FinPlateTube";
            if (way == 1 && !fin && !round) return No(square);
            MaxSlope.TryGetValue(node, out var max); if (way >= 2 && max < 0.6) return No(level);
            double s = way == 2 ? 10 : way == 3 ? -10 : 0;
            var v = new IsoView { Slopes = node.StartsWith("TwoSided", System.StringComparison.Ordinal) || node == "CapTwoEnds" || node == "CapRidge" ? new[] { s, s } : new[] { s }, Yaw = way == 1 && fin ? 30 : 0, Top = top, Yaws = multi && way == 1 ? Uneven : null };
            return (IsoCards.Card(node, v), null, way == 1 && round && !multi ? "A round tube takes the beam from any side" : null);
        }
        static readonly double[] Uneven = { 0, -65, -150, 120 };

        /// <summary>From which beam depth on a failed check passes, everything else as it is: the lower flange is moved down step by step.</summary>
        static double? Deeper(Autodesk.Revit.DB.Document doc, IConnectionType type, object ctx, Check check)
        {
            if (!(ctx is BeamColumnCtx c) || c.Over || Registry.IsRigid(type)) return null;
            string rule = AutoSize.Rule(check); var clock = System.Diagnostics.Stopwatch.StartNew();
            for (double h = System.Math.Ceiling((c.hb + 1) / 20) * 20; h <= System.Math.Max(2 * c.hb, 400) && clock.ElapsedMilliseconds < 3000; h += 20)
                try
                {
                    var deep = c.WithBottom(c.yBot - (h - c.hb), c.tfBot);
                    var bad = type.Evaluate(deep, AutoSize.Defaults(type, doc, deep)).Where(k => k.Level >= Severity.Warning).ToList();
                    if (!bad.Any(k => k.Level == Severity.Error || AutoSize.Rule(k) == rule)) return h;
                }
                catch (OokException) { return null; }
            return null;
        }

        public static readonly IConnectionType[] Types = { new Capped(new FinPlateToFlange()), new Capped(new FinPlateToWeb()), new Capped(new EndPlateToFlange()), new Capped(new EndPlateToWeb()), new Capped(new EndPlateFullDepth()), new Capped(new EndPlateFullDepthToWeb()), new Capped(new SeatToFlange()), new Capped(new SeatToWeb()), new Capped(new BearingSeat()), new Capped(new FinPlateToTube()), new Capped(new FinPlateThroughTube()), new Capped(new SeatToTube()), new Capped(new AngleCleatsToFlange()), new Capped(new AngleCleatsToWeb()), new Capped(new AngleCleatsToTube()), new Capped(new SeatAnglesToFlange()), new Capped(new SeatAnglesToWeb()), new Capped(new SeatAnglesToTube()), new Capped(new EndPlateToTube()), new CapThrough(), new CapEnd(), new CapTwoEnds(), new CapRidge(), new CapBearing(), new CapRigid(), new CapEaves(), new ExtendedEndPlate(), new FlushEndPlate(), new HaunchedEndPlate(), new StubSplice(), new TwoSidedExtended(), new TwoSidedWebEndPlates(), new WeldedBeam(), new FlangePlates(), new FlangePlatesToWeb(), new FlangePlatesWelded(), new ExternalDiaphragms(), new WeldedBeamTube(), new StubSpliceTube(), new ExternalRingRound(), new WeldedBeamRound(), new StubSpliceRound(), new ExternalDiaphragmsMulti(), new WeldedBeamTubeMulti(), new StubSpliceTubeMulti(), new ExternalRingRoundMulti(), new WeldedBeamRoundMulti(), new StubSpliceRoundMulti() };
        public void Register()
        {
            foreach (var t in Types) Registry.Add(t);
            // found by the pair test 2026-12-22 (docs/DECISIONS.md, table "Nodes for 2-4 beams")
            foreach (var (k, text) in new[] {
                ("TwoSidedExtended", "Two opposite beams, also of different depth (then the column gets more stiffeners)."),
                ("TwoSidedWebEndPlates", "Two opposite beams, tops at one level, webs in one line. Beams of different depth: the plates suit the shallower one."),
                ("TubeExternalDiaphragmsMulti", "One beam per side of the tube, tops at one level, all beams of one depth."),
                ("TubeThroughDiaphragmsMulti", "One beam per side of the tube, tops at one level. Beams of different depth are allowed."),
                ("TubeStubSpliceMulti", "One beam per side of the tube, tops at one level. Beams of different depth are allowed."),
                ("RoundExternalRingMulti", "Beams at least 90° apart in plan: closer ones make the ring too wide. Tops at one level, all beams of one depth."),
                ("RoundThroughDiaphragmsMulti", "Up to 6 beams at any angle in plan, at least 45° between beams. Tops at one level, beams of different depth are allowed."),
                ("RoundStubSpliceMulti", "Up to 6 beams at any angle in plan, at least 45° between beams. Tops at one level, beams of different depth are allowed.") })
                Registry.Limits["BeamColumn." + k] = text;
            SelfTest.Extra.Clear();
            SelfTest.Extra.AddRange(new IConnectionType[] { new CappedTest(new FinPlateToFlange()), new CappedTest(new EndPlateFullDepth()), new CappedTest(new FinPlateToTube()),
                new SlopedTest(new FinPlateToFlange(), false, 12, -40), new SlopedTest(new FinPlateToWeb(), true, 25, -12), new SlopedTest(new FinPlateToTube(), false, 25, -12), new SlopedTest(new FinPlateThroughTube(), false, 25, -12),
                new SlopedTest(new EndPlateToFlange(), false, 29, -29), new SlopedTest(new EndPlateToWeb(), true, 12, -29, 29), new SlopedTest(new EndPlateFullDepth(), false, 29, -29), new SlopedTest(new EndPlateFullDepthToWeb(), true, 12, -29, 29),
                new SlopedTest(new SeatToFlange(), false, 12, -12, 29, -29), new SlopedTest(new WeldedBeam(), false, 12, -12, 29, -29), new SlopedTest(new ExtendedEndPlate(), false, 29, -29), new SlopedTest(new FlushEndPlate(), false, 29, -29),
                new SlopedTest(new HaunchedEndPlate(), false, 29, -29), new SlopedTest(new StubSplice(), false, 12, -12, 29, -29), new SlopedTest(new StubSpliceTube(), false, 12, -12, 29, -29), new SlopedTest(new StubSpliceRound(), false, 12, -12, 29, -29) });
            Loader.ArgCommands["SelfTestPairs"] = PairTest.Run; Loader.ArgCommands["GallerySamples"] = (ui, _) => PairTest.Samples(ui); Loader.ArgCommands["Gallery"] = Gallery.Run; Loader.ArgCommands["JointTest"] = JointTest.Run; ComboTest.Made = RoofTest.Places;
            foreach (var kv in new Dictionary<string, string> {
                ["BeamColumn.FinPlate"] = "P1", ["BeamColumn.FinPlateWeb"] = "P1w", ["BeamColumn.EndPlate"] = "P2", ["BeamColumn.EndPlateWeb"] = "P2w",
                ["BeamColumn.Seat"] = "P3", ["BeamColumn.SeatWeb"] = "P3w", ["BeamColumn.BearingSeat"] = "P6", ["BeamColumn.EndPlateFull"] = "P7", ["BeamColumn.EndPlateFullWeb"] = "P7w",
                ["BeamColumn.FinPlateTube"] = "H1", ["BeamColumn.FinPlateThrough"] = "H2", ["BeamColumn.SeatTube"] = "H3",
                ["BeamColumn.AngleCleats"] = "P4", ["BeamColumn.AngleCleatsWeb"] = "P4w", ["BeamColumn.AngleCleatsTube"] = "H4",
                ["BeamColumn.SeatAngles"] = "P5", ["BeamColumn.SeatAnglesWeb"] = "P5w", ["BeamColumn.SeatAnglesTube"] = "H5", ["BeamColumn.EndPlateTube"] = "H6",
                ["BeamColumn.CapThrough"] = "T1", ["BeamColumn.CapEnd"] = "T2", ["BeamColumn.CapTwoEnds"] = "T3", ["BeamColumn.CapBearing"] = "T4", ["BeamColumn.CapRigid"] = "T5", ["BeamColumn.CapEaves"] = "T6", ["BeamColumn.CapRidge"] = "T7",
                ["BeamColumn.ExtendedEndPlate"] = "R1", ["BeamColumn.FlushEndPlate"] = "R2", ["BeamColumn.HaunchedEndPlate"] = "R5", ["BeamColumn.StubSplice"] = "R6", ["BeamColumn.TwoSidedExtended"] = "D1", ["BeamColumn.TwoSidedWebEndPlates"] = "D2", ["BeamColumn.Welded"] = "R3",
                ["BeamColumn.FlangePlates"] = "R4", ["BeamColumn.FlangePlatesWeb"] = "R4w", ["BeamColumn.FlangePlatesWelded"] = "R7",
                ["BeamColumn.TubeExternalDiaphragms"] = "S1", ["BeamColumn.TubeThroughDiaphragms"] = "S2", ["BeamColumn.TubeStubSplice"] = "S3",
                ["BeamColumn.RoundExternalRing"] = "C1", ["BeamColumn.RoundThroughDiaphragms"] = "C2", ["BeamColumn.RoundStubSplice"] = "C3",
                ["BeamColumn.TubeExternalDiaphragmsMulti"] = "S1m", ["BeamColumn.TubeThroughDiaphragmsMulti"] = "S2m", ["BeamColumn.TubeStubSpliceMulti"] = "S3m",
                ["BeamColumn.RoundExternalRingMulti"] = "C1m", ["BeamColumn.RoundThroughDiaphragmsMulti"] = "C2m", ["BeamColumn.RoundStubSpliceMulti"] = "C3m" })
                Registry.Codes[kv.Key] = kv.Value;
            BeamColumnCtx One(object ctx) => ctx as BeamColumnCtx ?? (ctx as TwoSidedCtx)?.C1 ?? (ctx as TubeMultiCtx)?.C1;
            Registry.BeforeBuild = (doc, ctx, rec) => (One(ctx) is BeamColumnCtx c && ColumnTop.Free(doc, c, rec)) |
                ColumnCopes.Take(doc, doc.GetElement(rec.Members[0]), Registry.Types[rec.Kind] is IAllMembers a ? a.AllMembers(ctx).Skip(1).Select(b => b.Id) : rec.Members.Skip(1), rec);
            Registry.TopShort = (doc, ctx, rec) => One(ctx) is BeamColumnCtx c ? ColumnTop.Short(doc, c, rec) : 0;
            Registry.Lengthen = (doc, ctx, rec, mm) => ColumnTop.Lengthen(doc, One(ctx), rec, mm);
            Registry.OnTop.UnionWith(new[] { "CapThrough", "CapEnd", "CapTwoEnds", "CapBearing", "CapRigid", "CapRidge" }.Select(k => "BeamColumn." + k));
            Registry.Slope = SlopeOf; Registry.Card = CardOf; Registry.Sample = SampleOf; Registry.CommonNodes.AddRange(CommonNodes.All); Registry.Slopes = SlopesOf; Registry.Recommend = Recommend.Of;
            Registry.Titled = (kind, ctx) => !(ctx is BeamColumnCtx c) || !c.Round ? null : kind == "BeamColumn.FinPlate" ? "Fin plate to round tube" : kind == "BeamColumn.Seat" ? "Seat to round tube" : null;
            Registry.Advice = Beside.Advice; Registry.Beside = Between.Tell; Registry.SameBeside = (t, ctx) => t.Kind.StartsWith("BeamColumn.FinPlate", System.StringComparison.Ordinal) && ctx is BeamColumnCtx r && (r.Round || r.Box); Registry.Turn = Between.Turn; Registry.Common = CommonNodes.Of; Registry.Deeper = Deeper;
            foreach (var k in CommonNodes.All) Registry.Codes[k.Kind] = k.Kind.Substring(k.Kind.IndexOf('.') + 1);
            // seats, site welding and flange plates are more usual in the US, rings and through diaphragms in Japan (docs/DECISIONS.md, v108)
            foreach (var k in new[] { "Seat", "SeatWeb", "SeatTube", "SeatAngles", "SeatAnglesWeb", "SeatAnglesTube", "FlangePlates", "FlangePlatesWelded", "Welded",
                "TubeExternalDiaphragms", "TubeThroughDiaphragms", "RoundExternalRing", "RoundThroughDiaphragms",
                "TubeExternalDiaphragmsMulti", "TubeThroughDiaphragmsMulti", "RoundExternalRingMulti", "RoundThroughDiaphragmsMulti" }) Registry.Rare.Add("BeamColumn." + k);
            // the standard pictures are drawn ahead, so that the subtype window opens at once
            System.Threading.Tasks.Task.Run(() => { foreach (var t in Types) Registry.Picture(t); });
            Loader.Commands["BeamColumn"] = ui => Flow.Create(ui, "Beam to Column", Types, Pairs.ColumnBeam);
        }
    }
}
