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
            ["EndPlate"] = Sloped.Max, ["EndPlateWeb"] = Sloped.Max, ["EndPlateFull"] = Sloped.Max, ["EndPlateFullWeb"] = Sloped.Max, ["Seat"] = Sloped.Max,
            ["ExtendedEndPlate"] = Sloped.Max, ["FlushEndPlate"] = Sloped.Max, ["HaunchedEndPlate"] = Sloped.Max, ["TwoSidedExtended"] = Sloped.Max,
            ["Welded"] = Sloped.Max, ["StubSplice"] = Sloped.Max, ["TubeStubSplice"] = Sloped.Max, ["RoundStubSplice"] = Sloped.Max,
            ["CapThrough"] = 45, ["CapEnd"] = 45, ["CapTwoEnds"] = 45, ["CapRigid"] = 45, ["CapEaves"] = 15 };

        static (double max, double slope, bool? up) SlopeOf(string kind, object ctx)
        {
            MaxSlope.TryGetValue(kind.Substring(kind.IndexOf('.') + 1), out var max);
            if (ctx is CapCtx t) return (max, t.S.Count == 1 ? System.Math.Abs(t.S[0].SlopeDeg) : 0, null);
            if (!(ctx is BeamColumnCtx c)) return (max, 0, null);
            if (kind == "BeamColumn.Seat" && c.Round) max = 0;   // П3 on a round tube: horizontal beams only
            return (max, c.SlopeDeg, -c.O.DotProduct(c.Up) > 0);
        }

        /// <summary>What the isometric card shows of the picked members.</summary>
        static Sketch CardOf(string kind, object ctx, bool many)
        {
            var v = new IsoView();
            MemberKind Col(BeamColumnCtx c) => c.Round ? MemberKind.ColumnRoundTube : c.Box ? MemberKind.ColumnSquareTube : MemberKind.ColumnI;
            double Rise(BeamColumnCtx c) => many ? 0 : -c.O.DotProduct(c.Up) > 0 ? c.SlopeDeg : -c.SlopeDeg;   // + = up from the column
            if (ctx is BeamColumnCtx b) { v.Col = Col(b); v.Channel = b.Channel; v.Slopes = new[] { Rise(b) }; }
            else if (ctx is TwoSidedCtx d) v.Slopes = new[] { Rise(d.C1), Rise(d.C2) };
            else if (ctx is TubeMultiCtx m)
                v.Yaws = m.C.Select(c => System.Math.Atan2(-c.Oh.Y, -c.Oh.X) * 180 / System.Math.PI).ToArray();
            else if (ctx is CapCtx t)
            {
                v.Col = Col(t.C);
                if (t.S.Count > 0) { v.Slopes = t.S.Select(x => many ? 0 : x.SlopeDeg).ToArray(); v.End = t.S.Count == 1 && !double.IsNaN(t.S[0].EndS); }
            }
            return IsoCards.Card(kind.Substring(kind.IndexOf('.') + 1), v);
        }

        public static readonly IConnectionType[] Types = { new Capped(new FinPlateToFlange()), new Capped(new FinPlateToWeb()), new Capped(new EndPlateToFlange()), new Capped(new EndPlateToWeb()), new Capped(new EndPlateFullDepth()), new Capped(new EndPlateFullDepthToWeb()), new Capped(new SeatToFlange()), new Capped(new SeatToWeb()), new Capped(new BearingSeat()), new Capped(new FinPlateToTube()), new Capped(new FinPlateThroughTube()), new Capped(new SeatToTube()), new Capped(new AngleCleatsToFlange()), new Capped(new AngleCleatsToWeb()), new Capped(new AngleCleatsToTube()), new Capped(new SeatAnglesToFlange()), new Capped(new SeatAnglesToWeb()), new Capped(new SeatAnglesToTube()), new CapThrough(), new CapEnd(), new CapTwoEnds(), new CapBearing(), new CapRigid(), new CapEaves(), new ExtendedEndPlate(), new FlushEndPlate(), new HaunchedEndPlate(), new StubSplice(), new TwoSidedExtended(), new TwoSidedWebEndPlates(), new WeldedBeam(), new FlangePlates(), new FlangePlatesToWeb(), new FlangePlatesWelded(), new ExternalDiaphragms(), new WeldedBeamTube(), new StubSpliceTube(), new ExternalRingRound(), new WeldedBeamRound(), new StubSpliceRound(), new ExternalDiaphragmsMulti(), new WeldedBeamTubeMulti(), new StubSpliceTubeMulti(), new ExternalRingRoundMulti(), new WeldedBeamRoundMulti(), new StubSpliceRoundMulti() };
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
                ("RoundThroughDiaphragmsMulti", "Any angle in plan, at least 45° between beams. Tops at one level, beams of different depth are allowed."),
                ("RoundStubSpliceMulti", "Any angle in plan, at least 45° between beams. Tops at one level, beams of different depth are allowed.") })
                Registry.Limits["BeamColumn." + k] = text;
            SelfTest.Extra.Clear();
            SelfTest.Extra.AddRange(new IConnectionType[] { new CappedTest(new FinPlateToFlange()), new CappedTest(new EndPlateFullDepth()), new CappedTest(new FinPlateToTube()),
                new SlopedTest(new FinPlateToFlange(), false, 12, -40), new SlopedTest(new FinPlateToWeb(), true, 25, -12), new SlopedTest(new FinPlateToTube(), false, 25, -12), new SlopedTest(new FinPlateThroughTube(), false, 25, -12),
                new SlopedTest(new EndPlateToFlange(), false, 29, -29), new SlopedTest(new EndPlateToWeb(), true, 12, -29, 29), new SlopedTest(new EndPlateFullDepth(), false, 29, -29), new SlopedTest(new EndPlateFullDepthToWeb(), true, 12, -29, 29),
                new SlopedTest(new SeatToFlange(), false, 12, -12, 29, -29), new SlopedTest(new WeldedBeam(), false, 12, -12, 29, -29), new SlopedTest(new ExtendedEndPlate(), false, 29, -29), new SlopedTest(new FlushEndPlate(), false, 29, -29),
                new SlopedTest(new HaunchedEndPlate(), false, 29, -29), new SlopedTest(new StubSplice(), false, 12, -12, 29, -29), new SlopedTest(new StubSpliceTube(), false, 12, -12, 29, -29), new SlopedTest(new StubSpliceRound(), false, 12, -12, 29, -29) });
            Loader.ArgCommands["SelfTestPairs"] = PairTest.Run;
            foreach (var kv in new Dictionary<string, string> {
                ["BeamColumn.FinPlate"] = "П1", ["BeamColumn.FinPlateWeb"] = "П1с", ["BeamColumn.EndPlate"] = "П2", ["BeamColumn.EndPlateWeb"] = "П2с",
                ["BeamColumn.Seat"] = "П3", ["BeamColumn.SeatWeb"] = "П3с", ["BeamColumn.BearingSeat"] = "П6", ["BeamColumn.EndPlateFull"] = "П7", ["BeamColumn.EndPlateFullWeb"] = "П7с",
                ["BeamColumn.FinPlateTube"] = "ПТ1", ["BeamColumn.FinPlateThrough"] = "ПТ2", ["BeamColumn.SeatTube"] = "ПТ3",
                ["BeamColumn.AngleCleats"] = "П4", ["BeamColumn.AngleCleatsWeb"] = "П4с", ["BeamColumn.AngleCleatsTube"] = "ПТ4",
                ["BeamColumn.SeatAngles"] = "П5", ["BeamColumn.SeatAnglesWeb"] = "П5с", ["BeamColumn.SeatAnglesTube"] = "ПТ5",
                ["BeamColumn.CapThrough"] = "О1", ["BeamColumn.CapEnd"] = "О2", ["BeamColumn.CapTwoEnds"] = "О3", ["BeamColumn.CapBearing"] = "О4", ["BeamColumn.CapRigid"] = "О5", ["BeamColumn.CapEaves"] = "О6",
                ["BeamColumn.ExtendedEndPlate"] = "Ж1", ["BeamColumn.FlushEndPlate"] = "Ж2", ["BeamColumn.HaunchedEndPlate"] = "Ж5", ["BeamColumn.StubSplice"] = "Ж6", ["BeamColumn.TwoSidedExtended"] = "Д1", ["BeamColumn.TwoSidedWebEndPlates"] = "Д2", ["BeamColumn.Welded"] = "Ж3",
                ["BeamColumn.FlangePlates"] = "Ж4", ["BeamColumn.FlangePlatesWeb"] = "Ж4с", ["BeamColumn.FlangePlatesWelded"] = "Ж7",
                ["BeamColumn.TubeExternalDiaphragms"] = "ЖТ1", ["BeamColumn.TubeThroughDiaphragms"] = "ЖТ2", ["BeamColumn.TubeStubSplice"] = "ЖТ3",
                ["BeamColumn.RoundExternalRing"] = "ЖК1", ["BeamColumn.RoundThroughDiaphragms"] = "ЖК2", ["BeamColumn.RoundStubSplice"] = "ЖК3",
                ["BeamColumn.TubeExternalDiaphragmsMulti"] = "ЖТ1м", ["BeamColumn.TubeThroughDiaphragmsMulti"] = "ЖТ2м", ["BeamColumn.TubeStubSpliceMulti"] = "ЖТ3м",
                ["BeamColumn.RoundExternalRingMulti"] = "ЖК1м", ["BeamColumn.RoundThroughDiaphragmsMulti"] = "ЖК2м", ["BeamColumn.RoundStubSpliceMulti"] = "ЖК3м" })
                Registry.Codes[kv.Key] = kv.Value;
            Registry.Slope = SlopeOf; Registry.Card = CardOf; Registry.Recommend = Recommend.Of;
            // the standard pictures are drawn ahead, so that the subtype window opens at once
            System.Threading.Tasks.Task.Run(() => { foreach (var t in Types) Registry.Picture(t); });
            Loader.Commands["BeamColumn"] = ui => Flow.Create(ui, "Beam to Column", Types, Pairs.ColumnBeam);
        }
    }
}
