using System.Linq; using System.IO; using System.Text; using Ook.Steel.Core.UI;
var sb = new StringBuilder();
void Add((string c, string t, Sketch s)[] list) { foreach (var (c, t, s) in list) sb.Append($"<figure data-class=\"{c}\">{s.ToSvg(330)}<figcaption>{t}</figcaption></figure>\n"); }
if (args.Length > 1 && args[1] == "dims")
{
    foreach (var (n, set) in new[] { ("P1", Ook.Steel.BeamColumn.DimSketches.FinPlate(false)), ("P2", Ook.Steel.BeamColumn.DimSketches.EndPlate(false, false)), ("P7", Ook.Steel.BeamColumn.DimSketches.EndPlate(false, true)), ("R1", Ook.Steel.BeamColumn.DimSketches.ExtendedEndPlate(false, false)), ("R2", Ook.Steel.BeamColumn.DimSketches.ExtendedEndPlate(true, false)), ("R5", Ook.Steel.BeamColumn.DimSketches.ExtendedEndPlate(false, true)), ("R6", Ook.Steel.BeamColumn.DimSketches.StubSplice()), ("P3", Ook.Steel.BeamColumn.DimSketches.Seat(false)), ("H1", Ook.Steel.BeamColumn.DimSketches.FinPlate(false, 1)), ("H2", Ook.Steel.BeamColumn.DimSketches.FinPlate(false, 2)), ("H3", Ook.Steel.BeamColumn.DimSketches.Seat(false, true)), ("P6", Ook.Steel.BeamColumn.DimSketches.BearingSeat()), ("R3", Ook.Steel.BeamColumn.DimSketches.Welded()), ("R4", Ook.Steel.BeamColumn.DimSketches.FlangePlates(false, false)), ("R7", Ook.Steel.BeamColumn.DimSketches.FlangePlates(false, true)), ("S1", Ook.Steel.BeamColumn.DimSketches.FlangePlates(false, false, true)), ("S2", Ook.Steel.BeamColumn.DimSketches.Welded(true)), ("S3", Ook.Steel.BeamColumn.DimSketches.StubSplice(true)), ("C1", Ook.Steel.BeamColumn.DimSketches.FlangePlates(false, false, true, true)), ("C2", Ook.Steel.BeamColumn.DimSketches.Welded(true, true)), ("C3", Ook.Steel.BeamColumn.DimSketches.StubSplice(true, true)), ("P4", Ook.Steel.BeamColumn.DimSketches.AngleCleats(false, false)), ("P4w", Ook.Steel.BeamColumn.DimSketches.AngleCleats(true, false)), ("H4", Ook.Steel.BeamColumn.DimSketches.AngleCleats(false, true)), ("P5", Ook.Steel.BeamColumn.DimSketches.SeatAngles(false, false)), ("H5", Ook.Steel.BeamColumn.DimSketches.SeatAngles(false, true)) })
        foreach (var (v, sk) in set)
        {
            sb.Append($"<figure>{sk.ToSvg(520)}<figcaption>{n} {v}</figcaption></figure>\n");
            if (args.Length > 2) foreach (var k in sk.DimKeys) sb.Append($"<figure>{sk.ToSvg(520, k)}<figcaption>{n} {v}: {k}</figcaption></figure>\n");
        }
}
else if (args.Length > 1 && args[1] == "sizes")
{
    // every dimension picture with sizes on it: labels must not touch (exit code 1 otherwise)
    var test = new System.Collections.Generic.Dictionary<string, string> { ["bolt"] = "M20", ["fbolt"] = "M20", ["rows"] = "4", ["mid"] = "2", ["below"] = "1", ["frows"] = "3", ["ns"] = "2" };
    string Val(string k) => test.TryGetValue(k, out var v) ? v : k.StartsWith("k") ? "10" : k.StartsWith("t") ? "12" : "147.5";
    int bad = 0;
    // numbers of the plates as in the window: only where a node has two or more
    var order = new[] { "flange", "main", "bear", "joint", "sweb", "dia", "bstiff", "gus", "ribs", "hweb", "seat" };
    var plates = DimSheet.All().GroupBy(x => x.node).ToDictionary(g => g.Key, g => order.Where(o => g.Any(x => x.s.Plates.Contains(o))).ToList());
    foreach (var (n, v, sk0) in DimSheet.All())
        foreach (int rows in new[] { 0, 1, 2, 6, -1 })
        {
            System.Func<string, int?> no = id => plates[n].Count > 1 ? plates[n].IndexOf(id) + 1 : (int?)null;
            // -1: the ticks turned round
            var sk = rows == 0 ? sk0 : rows < 0 ? sk0.WithCounts(k => new[] { "stiff", "top", "welds", "gus", "erection", "taper" }.Contains(k) ? 0 : k == "ribs" || k == "fc" ? 1 : (int?)null) : sk0.WithCounts(k => rows);
            foreach (var act in new string[] { null }.Concat(sk.DimKeys))
            {
                var (t, o) = sk.LabelProblems(act, Val, no);
                if (t > 0 || (o > 0 && rows == 0 && act == null)) System.Console.WriteLine($"{n} {v} rows {rows} active {act}: touching {t}, sizes left out {o}");
                if (t > 0) bad++;
            }
            if (rows == 0 || rows < 0) sb.Append($"<figure>{sk.ToSvg(520, sk.DimKeys.FirstOrDefault(), Val, no)}<figcaption>{n} {v}{(rows < 0 ? " off" : "")}</figcaption></figure>\n");
        }
    System.Console.WriteLine($"label problems: {bad}"); if (bad > 0) System.Environment.ExitCode = 1;
}
else if (args.Length > 1 && args[1] == "angledims") { foreach (var (n, set) in new[] { ("P4", Ook.Steel.BeamColumn.DimSketches.AngleCleats(false, false)), ("P4w", Ook.Steel.BeamColumn.DimSketches.AngleCleats(true, false)), ("H4", Ook.Steel.BeamColumn.DimSketches.AngleCleats(false, true)), ("P5", Ook.Steel.BeamColumn.DimSketches.SeatAngles(false, false)), ("P5w", Ook.Steel.BeamColumn.DimSketches.SeatAngles(true, false)), ("H5", Ook.Steel.BeamColumn.DimSketches.SeatAngles(false, true)) }) foreach (var (v, sk) in set) sb.Append($"<figure>{sk.ToSvg(520)}<figcaption>{n} {v}</figcaption></figure>\n"); }
else if (args.Length > 1 && args[1] == "counts")
{
    // bolt rows that follow the typed number (dimensions window)
    foreach (var (n, set, key) in new[] { ("P1", Ook.Steel.BeamColumn.DimSketches.FinPlate(false), "rows"), ("P7", Ook.Steel.BeamColumn.DimSketches.EndPlate(false, true), "rows"),
        ("P4", Ook.Steel.BeamColumn.DimSketches.AngleCleats(false, false), "rows"), ("R1", Ook.Steel.BeamColumn.DimSketches.ExtendedEndPlate(false, false), "mid"),
        ("P3w", Ook.Steel.BeamColumn.DimSketches.Seat(false, false, true), "ns") })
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
    foreach (var k in ks) { Add(new[] { ("O1", "T1 " + k, Ook.Steel.BeamColumn.CapSketches.Through(k)), ("O2", "T2 " + k, Ook.Steel.BeamColumn.CapSketches.EndOne(k)), ("O3", "T3 " + k, Ook.Steel.BeamColumn.CapSketches.EndTwo(k)), ("O5", "T5 " + k, Ook.Steel.BeamColumn.CapSketches.Rigid(k)), ("O6", "T6 " + k, k == ks[0] ? Ook.Steel.BeamColumn.CapSketches.Eaves(0.1) : Ook.Steel.BeamColumn.CapSketches.EavesTube(k)) }); }
    Add(new[] { ("O4", "T4", Ook.Steel.BeamColumn.CapSketches.BearingRibs()) });
    foreach (var k in ks) foreach (int n in new[] { 1, 2, 3, 5 }) foreach (var (v, sk) in Ook.Steel.BeamColumn.CapSketches.Dims(n, k)) Add(new[] { ("d", $"T{n} {k} {v}", sk) });
    foreach (var (v, sk) in Ook.Steel.BeamColumn.CapSketches.Dims(4, ks[0])) Add(new[] { ("d", "T4 " + v, sk) });
    foreach (var (v, sk) in Ook.Steel.BeamColumn.CapSketches.DimsEaves(Ook.Steel.BeamColumn.DimSketches.ExtendedEndPlate(true, true))) Add(new[] { ("d", "T6 " + v, sk) });
    var top = Ook.Steel.BeamColumn.CapSketches.DimsTop(); Add(new[] { ("d", top.Item1, top.Item2) });
}
else if (args.Length > 1 && args[1] == "ridge") { foreach (var (v, sk) in Ook.Steel.BeamColumn.CapSketches.Dims(7, Ook.Steel.Core.UI.MemberKind.ColumnI)) sb.Append($"<figure>{sk.ToSvg(520)}<figcaption>T7 {v}</figcaption></figure>\n"); foreach (var kd in new[] { "CapThrough", "CapEnd", "CapTwoEnds" }) foreach (var (ch, cr) in new[] { (true, false), (false, true), (true, true) }) Add(new[] { ("x", $"{kd} {ch} {cr}", Ook.Steel.BeamColumn.IsoCards.Card(kd, new Ook.Steel.BeamColumn.IsoView { Channel = ch, Cross = cr, End = true })) }); foreach (var sl in new[] { 0.0, -5 }) Add(new[] { ("T7", "T7", Ook.Steel.BeamColumn.IsoCards.Card("CapRidge", new Ook.Steel.BeamColumn.IsoView { Slopes = new[] { sl, sl } })) }); foreach (var kd in new[] { "CapTwoEnds", "CapRidge" }) foreach (var sl in new[] { 12.0, -12 }) Add(new[] { ("x", $"{kd} in one line {sl}", Ook.Steel.BeamColumn.IsoCards.Card(kd, new Ook.Steel.BeamColumn.IsoView { Slopes = new[] { sl, -sl } })) }); }
else if (args.Length > 1 && args[1] == "h6") Add(new[] { ("H6", "H6", Ook.Steel.BeamColumn.IsoCards.Card("EndPlateTube")) });
else if (args.Length > 1 && args[1] == "iso") Add(IsoSheet.All);
else if (args.Length > 1 && args[1] == "isov") Add(IsoSheet.Variants);
else if (args.Length > 1 && args[1] == "fuzz") System.Environment.ExitCode = args.Length > 3 ? IsoSheet.Fuzz(int.Parse(args[2]), int.Parse(args[3])) : IsoSheet.Fuzz(0, 1);
else if (args.Length > 1 && args[1] == "poly") System.Environment.ExitCode = PolyTest.Run(sb);
else if (args.Length > 1 && args[1] == "over") Add(OverSheet.All);
else if (args.Length > 1 && args[1] == "icolumn") Add(IColumnProposals.All);
else if (args.Length > 1 && args[1] == "isecs") Add(IColumnProposals.Sloped);
else if (args.Length > 1 && args[1] == "itubes") Add(IColumnProposals.Tubes);
else if (args.Length > 1 && args[1] == "slopes") Add(SlopeProposals.All);
else if (args.Length > 1 && args[1] == "extra2") Add(TubeProposals.Extra2);
else if (args.Length > 1 && args[1] == "extra") Add(TubeProposals.Extra);
else if (args.Length > 1 && args[1] == "round") Add(TubeProposals.Round);
else if (args.Length > 1 && args[1] == "tube") Add(TubeProposals.All);
else if (args.Length > 1 && args[1] == "nowelds") { Sketch.ShowWelds = false; Add(Previews.All); }
else Add(Previews.All);
File.WriteAllText(args[0], sb.ToString());
