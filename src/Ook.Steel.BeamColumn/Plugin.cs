using Ook.Steel.Core;

namespace Ook.Steel.BeamColumn
{
    public class Plugin : IOokPlugin
    {
        public static readonly IConnectionType[] Types = { new FinPlateToFlange(), new FinPlateToWeb(), new EndPlateToFlange(), new EndPlateToWeb(), new EndPlateFullDepth(), new SeatToFlange(), new SeatToWeb(), new BearingSeat(), new ExtendedEndPlate(), new FlushEndPlate(), new WeldedBeam(), new FlangePlates(), new FlangePlatesToWeb(), new FlangePlatesWelded() };
        public void Register()
        {
            foreach (var t in Types) Registry.Add(t);
            Loader.Commands["BeamColumn"] = ui => Flow.Create(ui, "Beam to Column", Types);
        }
    }
}
