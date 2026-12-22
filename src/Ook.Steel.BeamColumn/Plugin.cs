using System.Collections.Generic;
using Ook.Steel.Core;

namespace Ook.Steel.BeamColumn
{
    public class Plugin : IOokPlugin
    {
        public static readonly IConnectionType[] Types = { new Capped(new FinPlateToFlange()), new Capped(new FinPlateToWeb()), new Capped(new EndPlateToFlange()), new Capped(new EndPlateToWeb()), new Capped(new EndPlateFullDepth()), new Capped(new EndPlateFullDepthToWeb()), new Capped(new SeatToFlange()), new Capped(new SeatToWeb()), new Capped(new BearingSeat()), new Capped(new FinPlateToTube()), new Capped(new FinPlateThroughTube()), new Capped(new SeatToTube()), new Capped(new AngleCleatsToFlange()), new Capped(new AngleCleatsToWeb()), new Capped(new AngleCleatsToTube()), new Capped(new SeatAnglesToFlange()), new Capped(new SeatAnglesToWeb()), new Capped(new SeatAnglesToTube()), new CapThrough(), new CapEnd(), new CapTwoEnds(), new CapBearing(), new CapRigid(), new CapEaves(), new ExtendedEndPlate(), new FlushEndPlate(), new HaunchedEndPlate(), new StubSplice(), new TwoSidedExtended(), new TwoSidedWebEndPlates(), new WeldedBeam(), new FlangePlates(), new FlangePlatesToWeb(), new FlangePlatesWelded(), new ExternalDiaphragms(), new WeldedBeamTube(), new StubSpliceTube(), new ExternalRingRound(), new WeldedBeamRound(), new StubSpliceRound(), new ExternalDiaphragmsMulti(), new WeldedBeamTubeMulti(), new StubSpliceTubeMulti(), new ExternalRingRoundMulti(), new WeldedBeamRoundMulti(), new StubSpliceRoundMulti() };
        public void Register()
        {
            foreach (var t in Types) Registry.Add(t);
            SelfTest.Extra.Clear();
            SelfTest.Extra.AddRange(new IConnectionType[] { new CappedTest(new FinPlateToFlange()), new CappedTest(new EndPlateFullDepth()), new CappedTest(new FinPlateToTube()),
                new SlopedTest(new FinPlateToFlange(), false, 12, -40), new SlopedTest(new FinPlateToWeb(), true, 25, -12), new SlopedTest(new FinPlateToTube(), false, 25, -12), new SlopedTest(new FinPlateThroughTube(), false, 25, -12),
                new SlopedTest(new EndPlateToFlange(), false, 29, -29), new SlopedTest(new EndPlateToWeb(), true, 12, -29, 29), new SlopedTest(new EndPlateFullDepth(), false, 29, -29), new SlopedTest(new EndPlateFullDepthToWeb(), true, 12, -29, 29),
                new SlopedTest(new SeatToFlange(), false, 12, -12, 29, -29), new SlopedTest(new WeldedBeam(), false, 12, -12, 29, -29), new SlopedTest(new ExtendedEndPlate(), false, 29, -29), new SlopedTest(new FlushEndPlate(), false, 29, -29),
                new SlopedTest(new HaunchedEndPlate(), false, 29, -29), new SlopedTest(new StubSplice(), false, 12, -12, 29, -29), new SlopedTest(new StubSpliceTube(), false, 12, -12, 29, -29), new SlopedTest(new StubSpliceRound(), false, 12, -12, 29, -29) });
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
            Loader.Commands["BeamColumn"] = ui => Flow.Create(ui, "Beam to Column", Types, Pairs.ColumnBeam);
        }
    }
}
