using System.IO; using System.Text; using Ook.Steel.Core.UI;
var sb = new StringBuilder();
void Add((string c, string t, Sketch s)[] list) { foreach (var (c, t, s) in list) sb.Append($"<figure data-class=\"{c}\">{s.ToSvg(330)}<figcaption>{t}</figcaption></figure>\n"); }
if (args.Length > 1 && args[1] == "dims")
{
    foreach (var (n, set) in new[] { ("П1", Ook.Steel.BeamColumn.DimSketches.FinPlate(false)), ("П2", Ook.Steel.BeamColumn.DimSketches.EndPlate(false, false)), ("П7", Ook.Steel.BeamColumn.DimSketches.EndPlate(false, true)), ("Ж1", Ook.Steel.BeamColumn.DimSketches.ExtendedEndPlate(false, false)), ("Ж2", Ook.Steel.BeamColumn.DimSketches.ExtendedEndPlate(true, false)), ("Ж5", Ook.Steel.BeamColumn.DimSketches.ExtendedEndPlate(false, true)), ("Ж6", Ook.Steel.BeamColumn.DimSketches.StubSplice()), ("П3", Ook.Steel.BeamColumn.DimSketches.Seat(false)), ("ПТ1", Ook.Steel.BeamColumn.DimSketches.FinPlate(false, 1)), ("ПТ2", Ook.Steel.BeamColumn.DimSketches.FinPlate(false, 2)), ("ПТ3", Ook.Steel.BeamColumn.DimSketches.Seat(false, true)), ("П6", Ook.Steel.BeamColumn.DimSketches.BearingSeat()), ("Ж3", Ook.Steel.BeamColumn.DimSketches.Welded()), ("Ж4", Ook.Steel.BeamColumn.DimSketches.FlangePlates(false, false)), ("Ж7", Ook.Steel.BeamColumn.DimSketches.FlangePlates(false, true)), ("ЖТ1", Ook.Steel.BeamColumn.DimSketches.FlangePlates(false, false, true)), ("ЖТ2", Ook.Steel.BeamColumn.DimSketches.Welded(true)), ("ЖТ3", Ook.Steel.BeamColumn.DimSketches.StubSplice(true)), ("ЖК1", Ook.Steel.BeamColumn.DimSketches.FlangePlates(false, false, true, true)), ("ЖК2", Ook.Steel.BeamColumn.DimSketches.Welded(true, true)), ("ЖК3", Ook.Steel.BeamColumn.DimSketches.StubSplice(true, true)), ("П4", Ook.Steel.BeamColumn.DimSketches.AngleCleats(false, false)), ("П4с", Ook.Steel.BeamColumn.DimSketches.AngleCleats(true, false)), ("ПТ4", Ook.Steel.BeamColumn.DimSketches.AngleCleats(false, true)), ("П5", Ook.Steel.BeamColumn.DimSketches.SeatAngles(false, false)), ("ПТ5", Ook.Steel.BeamColumn.DimSketches.SeatAngles(false, true)) })
        foreach (var (v, sk) in set)
        {
            sb.Append($"<figure>{sk.ToSvg(520)}<figcaption>{n} {v}</figcaption></figure>\n");
            if (args.Length > 2) foreach (var k in sk.DimKeys) sb.Append($"<figure>{sk.ToSvg(520, k)}<figcaption>{n} {v}: {k}</figcaption></figure>\n");
        }
}
else if (args.Length > 1 && args[1] == "angledims") { foreach (var (n, set) in new[] { ("П4", Ook.Steel.BeamColumn.DimSketches.AngleCleats(false, false)), ("П4с", Ook.Steel.BeamColumn.DimSketches.AngleCleats(true, false)), ("ПТ4", Ook.Steel.BeamColumn.DimSketches.AngleCleats(false, true)), ("П5", Ook.Steel.BeamColumn.DimSketches.SeatAngles(false, false)), ("П5с", Ook.Steel.BeamColumn.DimSketches.SeatAngles(true, false)), ("ПТ5", Ook.Steel.BeamColumn.DimSketches.SeatAngles(false, true)) }) foreach (var (v, sk) in set) sb.Append($"<figure>{sk.ToSvg(520)}<figcaption>{n} {v}</figcaption></figure>\n"); }
else if (args.Length > 1 && args[1] == "counts")
{
    // bolt rows that follow the typed number (dimensions window)
    foreach (var (n, set, key) in new[] { ("П1", Ook.Steel.BeamColumn.DimSketches.FinPlate(false), "rows"), ("П7", Ook.Steel.BeamColumn.DimSketches.EndPlate(false, true), "rows"),
        ("П4", Ook.Steel.BeamColumn.DimSketches.AngleCleats(false, false), "rows"), ("Ж1", Ook.Steel.BeamColumn.DimSketches.ExtendedEndPlate(false, false), "mid"),
        ("П3с", Ook.Steel.BeamColumn.DimSketches.Seat(false, false, true), "ns") })
        foreach (var c in new[] { 1, 2, 5, 8 })
        {
            var (v, sk) = set[0];
            sb.Append($"<figure>{sk.WithCounts(k => k == key ? c : (int?)null).ToSvg(330)}<figcaption>{n} {v}: {key}={c}</figcaption></figure>\n");
            if (set.Count > 1 && key != "ns") sb.Append($"<figure>{set[1].sketch.WithCounts(k => k == key ? c : (int?)null).ToSvg(330)}<figcaption>{n} {set[1].name}: {key}={c}</figcaption></figure>\n");
        }
}
else if (args.Length > 1 && args[1] == "angles") { Add(AngleProposals.All); Add(AngleProposals.Plans); }
else if (args.Length > 1 && args[1] == "channels") { Add(ChannelSheet.All); Add(ChannelSheet.Dims); }
else if (args.Length > 1 && args[1] == "caps") {
    var ks = new[] { MemberKind.ColumnI, MemberKind.ColumnSquareTube, MemberKind.ColumnRoundTube };
    foreach (var k in ks) { Add(new[] { ("O1", "О1 " + k, Ook.Steel.BeamColumn.CapSketches.Through(k)), ("O2", "О2 " + k, Ook.Steel.BeamColumn.CapSketches.EndOne(k)), ("O3", "О3 " + k, Ook.Steel.BeamColumn.CapSketches.EndTwo(k)), ("O5", "О5 " + k, Ook.Steel.BeamColumn.CapSketches.Rigid(k)), ("O6", "О6 " + k, k == ks[0] ? Ook.Steel.BeamColumn.CapSketches.Eaves(0.1) : Ook.Steel.BeamColumn.CapSketches.EavesTube(k)) }); }
    Add(new[] { ("O4", "О4", Ook.Steel.BeamColumn.CapSketches.BearingRibs()) });
    foreach (var k in ks) foreach (int n in new[] { 1, 2, 3, 5 }) foreach (var (v, sk) in Ook.Steel.BeamColumn.CapSketches.Dims(n, k)) Add(new[] { ("d", $"О{n} {k} {v}", sk) });
    foreach (var (v, sk) in Ook.Steel.BeamColumn.CapSketches.Dims(4, ks[0])) Add(new[] { ("d", "О4 " + v, sk) });
    foreach (var (v, sk) in Ook.Steel.BeamColumn.CapSketches.DimsEaves(Ook.Steel.BeamColumn.DimSketches.ExtendedEndPlate(true, true))) Add(new[] { ("d", "О6 " + v, sk) });
    var top = Ook.Steel.BeamColumn.CapSketches.DimsTop(); Add(new[] { ("d", top.Item1, top.Item2) });
}
else if (args.Length > 1 && args[1] == "iso") Add(IsoSheet.All);
else if (args.Length > 1 && args[1] == "isov") Add(IsoSheet.Variants);
else if (args.Length > 1 && args[1] == "slopes") Add(SlopeProposals.All);
else if (args.Length > 1 && args[1] == "extra2") Add(TubeProposals.Extra2);
else if (args.Length > 1 && args[1] == "extra") Add(TubeProposals.Extra);
else if (args.Length > 1 && args[1] == "round") Add(TubeProposals.Round);
else if (args.Length > 1 && args[1] == "tube") Add(TubeProposals.All);
else if (args.Length > 1 && args[1] == "nowelds") { Sketch.ShowWelds = false; Add(Previews.All); }
else Add(Previews.All);
File.WriteAllText(args[0], sb.ToString());
