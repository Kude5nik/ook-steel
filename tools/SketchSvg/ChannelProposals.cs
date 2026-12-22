using Ook.Steel.Core.UI;
using Ook.Steel.BeamColumn;
using Col = Ook.Steel.BeamColumn.ChannelSketches.Col;
// Sheet of the channel beam pictures (the sketches themselves are in the plugin: ChannelSketches.cs, DimSketches.cs).
static class ChannelSheet
{
    public static (string, string, Sketch)[] All => new (string, string, Sketch)[]
    {
        ("P1", "П1", ChannelSketches.Fin(Col.Flange)), ("P1s", "П1с", ChannelSketches.Fin(Col.Web)), ("PT1", "ПТ1", ChannelSketches.Fin(Col.Tube)), ("P1r", "П1, круглая труба", ChannelSketches.Fin(Col.Round)),
        ("P2", "П2", ChannelSketches.End(Col.Flange, false)), ("P2s", "П2с", ChannelSketches.End(Col.Web, false)),
        ("P7", "П7", ChannelSketches.End(Col.Flange, true)), ("P7s", "П7с", ChannelSketches.End(Col.Web, true)),
        ("P3", "П3", ChannelSketches.Seat(Col.Flange)), ("P3s", "П3с", ChannelSketches.Seat(Col.Web)), ("PT3", "ПТ3", ChannelSketches.Seat(Col.Tube)), ("P3r", "П3, круглая труба", ChannelSketches.Seat(Col.Round)),
    };
    public static (string, string, Sketch)[] Dims
    {
        get
        {
            var l = new System.Collections.Generic.List<(string, string, Sketch)>();
            foreach (var (n, set) in new[] { ("П1", DimSketches.FinPlate(false, 0, false, true)), ("П2", DimSketches.EndPlate(false, false, true)), ("П7с", DimSketches.EndPlate(true, true, true)), ("П3", DimSketches.Seat(false, false, true)), ("ПТ3", DimSketches.Seat(false, true, true)) })
                foreach (var (v, sk) in set) l.Add((n + v, n + " " + v, sk));
            return l.ToArray();
        }
    }
}
