using System.Collections.Generic;
using Ook.Steel.Core;

namespace Ook.Steel.BeamColumn
{
    public class Plugin : IOokPlugin
    {
        public static readonly IConnectionType[] Types = { new FinPlateToFlange(), new FinPlateToWeb(), new EndPlateToFlange(), new EndPlateToWeb(), new EndPlateFullDepth(), new EndPlateFullDepthToWeb(), new SeatToFlange(), new SeatToWeb(), new BearingSeat(), new FinPlateToTube(), new FinPlateThroughTube(), new SeatToTube(), new AngleCleatsToFlange(), new AngleCleatsToWeb(), new AngleCleatsToTube(), new SeatAnglesToFlange(), new SeatAnglesToWeb(), new SeatAnglesToTube(), new ExtendedEndPlate(), new FlushEndPlate(), new HaunchedEndPlate(), new StubSplice(), new TwoSidedExtended(), new TwoSidedWebEndPlates(), new WeldedBeam(), new FlangePlates(), new FlangePlatesToWeb(), new FlangePlatesWelded(), new ExternalDiaphragms(), new WeldedBeamTube(), new StubSpliceTube(), new ExternalRingRound(), new WeldedBeamRound(), new StubSpliceRound(), new ExternalDiaphragmsMulti(), new WeldedBeamTubeMulti(), new StubSpliceTubeMulti(), new ExternalRingRoundMulti(), new WeldedBeamRoundMulti(), new StubSpliceRoundMulti() };
        public void Register()
        {
            foreach (var t in Types) Registry.Add(t);
            foreach (var kv in new Dictionary<string, string> {
                ["BeamColumn.FinPlate"] = "П1", ["BeamColumn.FinPlateWeb"] = "П1с", ["BeamColumn.EndPlate"] = "П2", ["BeamColumn.EndPlateWeb"] = "П2с",
                ["BeamColumn.Seat"] = "П3", ["BeamColumn.SeatWeb"] = "П3с", ["BeamColumn.BearingSeat"] = "П6", ["BeamColumn.EndPlateFull"] = "П7", ["BeamColumn.EndPlateFullWeb"] = "П7с",
                ["BeamColumn.FinPlateTube"] = "ПТ1", ["BeamColumn.FinPlateThrough"] = "ПТ2", ["BeamColumn.SeatTube"] = "ПТ3",
                ["BeamColumn.AngleCleats"] = "П4", ["BeamColumn.AngleCleatsWeb"] = "П4с", ["BeamColumn.AngleCleatsTube"] = "ПТ4",
                ["BeamColumn.SeatAngles"] = "П5", ["BeamColumn.SeatAnglesWeb"] = "П5с", ["BeamColumn.SeatAnglesTube"] = "ПТ5",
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
