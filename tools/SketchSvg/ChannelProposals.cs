using Ook.Steel.Core.UI;
using Ook.Steel.BeamColumn;
using Col = Ook.Steel.BeamColumn.ChannelSketches.Col;
// Sheet of the channel beam pictures (the sketches themselves are in the plugin: ChannelSketches.cs, DimSketches.cs).
static class ChannelSheet
{
    public static (string, string, Sketch)[] All => new (string, string, Sketch)[]
    {
        ("P1", "P1", ChannelSketches.Fin(Col.Flange)), ("P1s", "P1w", ChannelSketches.Fin(Col.Web)), ("PT1", "H1", ChannelSketches.Fin(Col.Tube)), ("P1r", "P1, круглая труба", ChannelSketches.Fin(Col.Round)),
        ("P2", "P2", ChannelSketches.End(Col.Flange, false)), ("P2s", "P2w", ChannelSketches.End(Col.Web, false)),
        ("P7", "P7", ChannelSketches.End(Col.Flange, true)), ("P7s", "P7w", ChannelSketches.End(Col.Web, true)),
        ("P3", "P3", ChannelSketches.Seat(Col.Flange)), ("P3s", "P3w", ChannelSketches.Seat(Col.Web)), ("PT3", "H3", ChannelSketches.Seat(Col.Tube)), ("P3r", "P3, круглая труба", ChannelSketches.Seat(Col.Round)),
    };
    public static (string, string, Sketch)[] Dims
    {
        get
        {
            var l = new System.Collections.Generic.List<(string, string, Sketch)>();
            foreach (var (n, set) in new[] { ("P1", DimSketches.FinPlate(false, 0, false, true)), ("P2", DimSketches.EndPlate(false, false, true)), ("P7w", DimSketches.EndPlate(true, true, true)), ("P3", DimSketches.Seat(false, false, true)), ("H3", DimSketches.Seat(false, true, true)) })
                foreach (var (v, sk) in set) l.Add((n + v, n + " " + v, sk));
            return l.ToArray();
        }
    }
}
