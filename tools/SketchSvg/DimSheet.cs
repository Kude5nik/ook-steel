using System;
using System.Collections.Generic;
using System.Linq;
using Ook.Steel.BeamColumn;
using Ook.Steel.Core.UI;

/// <summary>Every picture of the dimensions window, for checking the labels.</summary>
static class DimSheet
{
    /// <summary>The column ends at the beam: the views as the ticks of the dimensions window change them.</summary>
    public static IEnumerable<(string node, string view, Sketch s)> Tops()
    {
        Func<string, int?> On(params string[] keys) => k => k == "below" || keys.Contains(k) ? 1 : k.StartsWith("cap") ? 0 : (int?)null;
        foreach (var rise in new[] { 0.0, 5, -5 }) foreach (var rigid in new[] { false, true })
            foreach (var on in new[] { new string[0], new[] { rigid ? "capS" : "capF" }, new[] { rigid ? "capS" : "capF", "capI" } })
                foreach (var far in on.Contains("capI") ? new int?[] { null, -1, 0, 1 } : new int?[] { null })
                { var (n, s) = CapSketches.DimsTop(rise, rigid, far); yield return ("cap plate " + rise + " " + string.Join(" ", on) + (far == null ? "" : " / " + far), n, s.WithCounts(On(on))); }
        foreach (var (k, v) in new (string, Func<IList<(string name, Sketch sketch)>>)[] { ("FinPlate", () => DimSketches.FinPlate(false)), ("EndPlate", () => DimSketches.EndPlate(false, false)), ("EndPlateFull", () => DimSketches.EndPlate(false, true)), ("EndPlateTube", () => DimSketches.EndPlate(false, false, false, true)), ("Seat", () => DimSketches.Seat(false)), ("BearingSeat", () => DimSketches.BearingSeat()), ("AngleCleats", () => DimSketches.AngleCleats(false, false)) })
            foreach (var on in new[] { new[] { "cap" }, new[] { "cap", "capF" } })
                foreach (var (n, s) in CapSketches.Topped("BeamColumn." + k, v()).Where(x => x.Item1 == "Side" || x.Item1 == "Front")) yield return (k + " " + string.Join(" ", on), n, s.WithCounts(On(on)));
        foreach (var on in new[] { new string[0], new[] { "capS" } }) foreach (var (n, s) in DimSketches.ExtendedEndPlate(false, false)) yield return ("R1 " + string.Join(" ", on), n, s.WithCounts(On(on)));
        foreach (var (k, v) in new[] { ("S1", DimSketches.FlangePlates(false, false, true)), ("S2", DimSketches.Welded(true)), ("S3", DimSketches.StubSplice(true)), ("C1", DimSketches.FlangePlates(false, false, true, true)), ("C2", DimSketches.Welded(true, true)), ("C3", DimSketches.StubSplice(true, true)) })
            foreach (var (n, s) in v.Where(x => x.Item1 != "On the plate" && !x.Item1.StartsWith("Web"))) yield return (k + " capD", n, s.WithCounts(On("capD")));
    }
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
            foreach (int n in new[] { 1, 2, 3, 5, 7 }) sets.Add(($"T{n} {k}", CapSketches.Dims(n, k)));
        sets.Add(("T4", CapSketches.Dims(4, MemberKind.ColumnI)));
        foreach (var (n, set) in sets) foreach (var (v, s) in set) yield return (n, v, s);
        foreach (var top in Tops()) yield return top;
        foreach (var (c, t, s) in ChannelSheet.Dims) yield return (c, t, s);
    }
}
