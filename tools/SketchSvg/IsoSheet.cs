using System.Collections.Generic;
using System.Linq;
using Ook.Steel.BeamColumn;
using Ook.Steel.Core.UI;
/// <summary>All isometric cards (iso) and how they follow the picked members (isov).</summary>
static class IsoSheet
{
    static readonly Dictionary<string, string> Codes = new Dictionary<string, string> { ["FinPlate"] = "P1", ["FinPlateWeb"] = "P1w", ["EndPlate"] = "P2", ["EndPlateWeb"] = "P2w", ["Seat"] = "P3", ["SeatWeb"] = "P3w", ["AngleCleats"] = "P4", ["AngleCleatsWeb"] = "P4w", ["SeatAngles"] = "P5", ["SeatAnglesWeb"] = "P5w", ["BearingSeat"] = "P6", ["EndPlateFull"] = "P7", ["EndPlateFullWeb"] = "P7w", ["FinPlateTube"] = "H1", ["FinPlateThrough"] = "H2", ["SeatTube"] = "H3", ["AngleCleatsTube"] = "H4", ["SeatAnglesTube"] = "H5", ["EndPlateTube"] = "H6", ["ExtendedEndPlate"] = "R1", ["FlushEndPlate"] = "R2", ["Welded"] = "R3", ["FlangePlates"] = "R4", ["FlangePlatesWeb"] = "R4w", ["HaunchedEndPlate"] = "R5", ["StubSplice"] = "R6", ["FlangePlatesWelded"] = "R7", ["TwoSidedExtended"] = "D1", ["TwoSidedWebEndPlates"] = "D2", ["TubeExternalDiaphragms"] = "S1", ["TubeThroughDiaphragms"] = "S2", ["TubeStubSplice"] = "S3", ["RoundExternalRing"] = "C1", ["RoundThroughDiaphragms"] = "C2", ["RoundStubSplice"] = "C3", ["TubeExternalDiaphragmsMulti"] = "S1m", ["TubeThroughDiaphragmsMulti"] = "S2m", ["TubeStubSpliceMulti"] = "S3m", ["RoundExternalRingMulti"] = "C1m", ["RoundThroughDiaphragmsMulti"] = "C2m", ["RoundStubSpliceMulti"] = "C3m", ["CapThrough"] = "T1", ["CapEnd"] = "T2", ["CapTwoEnds"] = "T3", ["CapBearing"] = "T4", ["CapRigid"] = "T5", ["CapEaves"] = "T6", ["CapRidge"] = "T7" };
    /// <summary>Every card with every kind of members: none may fail (a face outside its own plane once closed Revit, 2026-12-25).</summary>
    public static int Fuzz(int part, int parts)
    {
        int n = 0, bad = 0; var tf = new[] { false, true };
        void Try(string kind, IsoView v)
        {
            if (n++ % parts != part) return; string say = null;
            try { if (IsoCards.Card(kind, v) == null) say = "no picture"; } catch (System.Exception ex) { say = ex.GetType().Name; }
            if (Iso.Folded > 0) { say = (say ?? "drawn") + ", faces outside their plane: " + Iso.Folded; Iso.Folded = 0; }
            if (say != null) { bad++; System.Console.WriteLine($"{(Codes.TryGetValue(kind, out var c) ? c : kind)} {v}: {say}"); }
        }
        foreach (var kind in Codes.Keys)
            foreach (var col in new[] { MemberKind.ColumnI, MemberKind.ColumnSquareTube, MemberKind.ColumnRoundTube })
                foreach (var ch in tf) foreach (var end in kind == "CapRigid" ? tf : new[] { false }) foreach (var cross in kind.StartsWith("Cap") ? tf : new[] { false }) foreach (var top in kind.StartsWith("Cap") ? new[] { false } : tf) foreach (var level in top ? tf : new[] { false }) foreach (var far in top && !level && col == MemberKind.ColumnI ? new int?[] { null, -1, 0, 1 } : new int?[] { null })
                    foreach (var sl in new[] { new[] { 0.0 }, new[] { 5.0 }, new[] { -5.0 }, new[] { 0.0, 5 }, new[] { -5.0, 0 }, new[] { 5.0, 5 }, new[] { -5.0, -5 }, new[] { 5.0, -5 }, new[] { -5.0, 5 } })
                        Try(kind, new IsoView { Col = col, Channel = ch, End = end, Cross = cross, Top = top, Level = level, Far = far, Slopes = sl });
        foreach (var kind in new[] { "FinPlate", "FinPlateWeb", "FinPlateTube" }) foreach (var yaw in new[] { -30.0, 30 }) foreach (var top in tf) foreach (var ch in tf) foreach (var sl in new[] { 0.0, 5, -5 }) foreach (var col in new[] { MemberKind.ColumnI, MemberKind.ColumnRoundTube })
            Try(kind, new IsoView { Yaw = yaw, Top = top, Channel = ch, Slopes = new[] { sl }, Col = col });
        foreach (var kind in Codes.Keys.Where(x => x.EndsWith("Multi")))
            foreach (var y in new[] { new[] { 7.0 }, new[] { 0.0, 45 }, new[] { 13.0, 190 }, new[] { 0.0, 60, 120, 180, 240, 300 }, new[] { 10.0, 130, 250 }, new[] { 0.0, 90, 180 } })
                foreach (var top in tf) foreach (var s in new[] { 0.0, 5, -5 }) Try(kind, new IsoView { Yaws = y, Top = top, Slopes = new[] { s } });
        foreach (var kind in new[] { "K1", "K2", "K3", "K4", "K5", "K5s", "K6" })
            foreach (int m in new[] { 1, 2 }) foreach (int sec in new[] { 1, 2 }) foreach (int roof in new[] { 0, 1, 2 }) foreach (int falls in new[] { -1, 0, 1 })
                foreach (var top in tf) foreach (var ch in tf) foreach (var lower in tf) foreach (var j in tf) foreach (var e in tf)
                    Try(kind, new IsoView { Common = new CommonView { Mains = m, Seconds = sec, Roof = roof, Falls = falls, Top = top, Channel = ch, Lower = lower, Joined = j, Ends = e, Tube = kind == "K6", Round = ch } });
        System.Console.WriteLine($"cards: {n}, with problems: {bad}"); return bad == 0 ? 0 : 1;
    }
    public static (string, string, Sketch)[] All => Codes.Select(k => (k.Value, k.Value, IsoCards.Card(k.Key))).ToArray();
    public static (string, string, Sketch)[] Variants
    {
        get
        {
            var l = new List<(string, string, Sketch)>(); MemberKind sq = MemberKind.ColumnSquareTube, rd = MemberKind.ColumnRoundTube;
            void Add(string kind, string note, IsoView v) => l.Add(("v", Codes[kind] + " " + note, IsoCards.Card(kind, v)));
            foreach (var k in new[] { "FinPlate", "FinPlateWeb", "EndPlate", "EndPlateFullWeb", "Seat", "ExtendedEndPlate", "HaunchedEndPlate", "Welded", "StubSplice", "TwoSidedExtended", "TubeStubSplice", "RoundStubSplice", "CapThrough", "CapEnd", "CapRigid", "CapEaves" })
                foreach (var s in new[] { 5.0, -5 }) Add(k, s > 0 ? "балка вверх" : "балка вниз", new IsoView { Slopes = new[] { s, s } });
            foreach (var ck in new[] { "CapRidge", "CapTwoEnds" }) foreach (var s in new[] { new[] { 5.0, 5 }, new[] { -5.0, -5 }, new[] { 5.0, -5 } }) Add(ck, s[0] * s[1] < 0 ? "сквозной уклон" : s[0] > 0 ? "обе вверх" : "конёк", new IsoView { Slopes = s });
            foreach (var k in new[] { "FinPlate", "FinPlateWeb", "FinPlateTube", "EndPlate", "EndPlateFull", "Seat", "SeatTube", "AngleCleats" }) Add(k, "швеллер", new IsoView { Channel = true });
            foreach (var c in new[] { sq, rd }) foreach (var k in new[] { "CapThrough", "CapEnd", "CapTwoEnds", "CapRigid", "CapEaves" }) Add(k, c == sq ? "квадратная труба" : "круглая труба", new IsoView { Col = c });
            Add("FinPlate", "круглая труба", new IsoView { Col = rd }); Add("Seat", "круглая труба", new IsoView { Col = rd }); Add("CapRigid", "балка кончается", new IsoView { End = true });
            foreach (var k in new[] { "FinPlate", "FinPlateWeb", "FinPlateTube" }) foreach (var yaw in new[] { -30.0, 30 }) foreach (var top in new[] { false, true }) foreach (var sl in new[] { 0.0, 5 }) Add(k, "в плане " + yaw + (top ? " верх" : "") + (sl > 0 ? " вверх" : ""), new IsoView { Yaw = yaw, Top = top, Slopes = new[] { sl } });
            foreach (var y in new[] { new[] { 0.0, 180 }, new[] { 0.0, 90 }, new[] { 0.0, 90, 180, 270 } }) foreach (var k in Codes.Keys.Where(x => x.EndsWith("Multi"))) Add(k, y.Length == 4 ? "4 балки" : y[1] == 90 ? "2 балки углом" : "2 балки", new IsoView { Yaws = y });
            foreach (var k in new[] { "RoundExternalRingMulti", "RoundThroughDiaphragmsMulti", "RoundStubSpliceMulti" }) Add(k, "3 балки по 120°", new IsoView { Yaws = new[] { 10.0, 130, 250 } });
            foreach (var k in new[] { "RoundExternalRingMulti", "RoundThroughDiaphragmsMulti", "RoundStubSpliceMulti" }) foreach (var top in new[] { false, true }) Add(k, top ? "неровно верх" : "неровно", new IsoView { Yaws = new[] { 0.0, -65, -150, 120 }, Top = top });
            // the column ends at the beam top
            foreach (var k in Codes.Keys.Where(x => !x.StartsWith("Cap"))) foreach (var s in new[] { 0.0, 5, -5 }) Add(k, "верх колонны" + (s == 0 ? "" : s > 0 ? ", вверх" : ", вниз"), new IsoView { Top = true, Slopes = new[] { s, -s } });
            foreach (var k in new[] { "FinPlate", "ExtendedEndPlate", "TwoSidedExtended" }) Add(k, "верх ровный", new IsoView { Top = true, Level = true, Slopes = new[] { -5.0, -5 } });
            foreach (var k in new[] { "FinPlate", "ExtendedEndPlate" }) foreach (var s in new[] { -5.0, 5 }) foreach (var f in new[] { -1, 0, 1 }) Add(k, "две пластины " + s + " / " + f, new IsoView { Top = true, Far = f, Slopes = new[] { s, s } });
            foreach (var s in new[] { new[] { -5.0, -5 }, new[] { 5.0, 5 }, new[] { 0.0, -5 }, new[] { 5.0, 0 } }) Add("TwoSidedExtended", "две пластины " + s[0] + " / " + s[1], new IsoView { Top = true, Slopes = s });
            foreach (var r in new[] { true, false }) l.Add(("v", "K6 верх", IsoCards.Card("K6", new IsoView { Common = new CommonView { Top = true, Tube = true, Round = r } })));
            l.Add(("v", "K4", IsoCards.Card("K4", new IsoView { Common = new CommonView() }))); l.Add(("v", "K4 верх", IsoCards.Card("K4", new IsoView { Common = new CommonView { Top = true } })));
            l.Add(("v", "K4 скат", IsoCards.Card("K4", new IsoView { Common = new CommonView { Top = true, Roof = 2 } })));
            return l.ToArray();
        }
    }
}
