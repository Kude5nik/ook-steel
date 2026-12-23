using System.Collections.Generic;
using System.Linq;
using Ook.Steel.BeamColumn;
using Ook.Steel.Core.UI;

/// <summary>Every picture of the dimensions window, for checking the labels.</summary>
static class DimSheet
{
    public static IEnumerable<(string node, string view, Sketch s)> All()
    {
        var sets = new List<(string, IList<(string name, Sketch sketch)>)> {
            ("P1", DimSketches.FinPlate(false)), ("P1w", DimSketches.FinPlate(true)), ("H1", DimSketches.FinPlate(false, 1)), ("H2", DimSketches.FinPlate(false, 2)),
            ("P2", DimSketches.EndPlate(false, false)), ("P2w", DimSketches.EndPlate(true, false)), ("H6", DimSketches.EndPlate(false, false, false, true)), ("P7", DimSketches.EndPlate(false, true)), ("P7w", DimSketches.EndPlate(true, true)),
            ("P3", DimSketches.Seat(false)), ("P3w", DimSketches.Seat(true)), ("H3", DimSketches.Seat(false, true)), ("P6", DimSketches.BearingSeat()),
            ("P4", DimSketches.AngleCleats(false, false)), ("P4w", DimSketches.AngleCleats(true, false)), ("H4", DimSketches.AngleCleats(false, true)),
            ("P5", DimSketches.SeatAngles(false, false)), ("P5w", DimSketches.SeatAngles(true, false)), ("H5", DimSketches.SeatAngles(false, true)),
            ("R1", DimSketches.WithSeat(DimSketches.ExtendedEndPlate(false, false))), ("R2", DimSketches.WithSeat(DimSketches.ExtendedEndPlate(true, false))), ("R5", DimSketches.WithSeat(DimSketches.ExtendedEndPlate(false, true))),
            ("R3", DimSketches.Welded()), ("R4", DimSketches.FlangePlates(false, false)), ("R4w", DimSketches.FlangePlates(true, false)), ("R7", DimSketches.FlangePlates(false, true)), ("R6", DimSketches.StubSplice()),
            ("S1", DimSketches.FlangePlates(false, false, true)), ("S2", DimSketches.Welded(true)), ("S3", DimSketches.StubSplice(true)),
            ("C1", DimSketches.FlangePlates(false, false, true, true)), ("C2", DimSketches.Welded(true, true)), ("C3", DimSketches.StubSplice(true, true)),
            ("T6", CapSketches.DimsEaves(DimSketches.WithSeat(DimSketches.ExtendedEndPlate(true, true)))) };
        foreach (var k in new[] { MemberKind.ColumnI, MemberKind.ColumnSquareTube, MemberKind.ColumnRoundTube })
            foreach (int n in new[] { 1, 2, 3, 5 }) sets.Add(($"T{n} {k}", CapSketches.Dims(n, k)));
        sets.Add(("T4", CapSketches.Dims(4, MemberKind.ColumnI)));
        foreach (var (n, set) in sets) foreach (var (v, s) in set) yield return (n, v, s);
        var top = CapSketches.DimsTop(); yield return ("cap plate", top.Item1, top.Item2);
        foreach (var (c, t, s) in ChannelSheet.Dims) yield return (c, t, s);
    }
}
