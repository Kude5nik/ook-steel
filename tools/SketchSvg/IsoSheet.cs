using System.Collections.Generic;
using System.Linq;
using Ook.Steel.BeamColumn;
using Ook.Steel.Core.UI;
/// <summary>All isometric cards (iso) and how they follow the picked members (isov).</summary>
static class IsoSheet
{
    static readonly Dictionary<string, string> Codes = new Dictionary<string, string> { ["FinPlate"] = "П1", ["FinPlateWeb"] = "П1с", ["EndPlate"] = "П2", ["EndPlateWeb"] = "П2с", ["Seat"] = "П3", ["SeatWeb"] = "П3с", ["AngleCleats"] = "П4", ["AngleCleatsWeb"] = "П4с", ["SeatAngles"] = "П5", ["SeatAnglesWeb"] = "П5с", ["BearingSeat"] = "П6", ["EndPlateFull"] = "П7", ["EndPlateFullWeb"] = "П7с", ["FinPlateTube"] = "ПТ1", ["FinPlateThrough"] = "ПТ2", ["SeatTube"] = "ПТ3", ["AngleCleatsTube"] = "ПТ4", ["SeatAnglesTube"] = "ПТ5", ["ExtendedEndPlate"] = "Ж1", ["FlushEndPlate"] = "Ж2", ["Welded"] = "Ж3", ["FlangePlates"] = "Ж4", ["FlangePlatesWeb"] = "Ж4с", ["HaunchedEndPlate"] = "Ж5", ["StubSplice"] = "Ж6", ["FlangePlatesWelded"] = "Ж7", ["TwoSidedExtended"] = "Д1", ["TwoSidedWebEndPlates"] = "Д2", ["TubeExternalDiaphragms"] = "ЖТ1", ["TubeThroughDiaphragms"] = "ЖТ2", ["TubeStubSplice"] = "ЖТ3", ["RoundExternalRing"] = "ЖК1", ["RoundThroughDiaphragms"] = "ЖК2", ["RoundStubSplice"] = "ЖК3", ["TubeExternalDiaphragmsMulti"] = "ЖТ1м", ["TubeThroughDiaphragmsMulti"] = "ЖТ2м", ["TubeStubSpliceMulti"] = "ЖТ3м", ["RoundExternalRingMulti"] = "ЖК1м", ["RoundThroughDiaphragmsMulti"] = "ЖК2м", ["RoundStubSpliceMulti"] = "ЖК3м", ["CapThrough"] = "О1", ["CapEnd"] = "О2", ["CapTwoEnds"] = "О3", ["CapBearing"] = "О4", ["CapRigid"] = "О5", ["CapEaves"] = "О6" };
    public static (string, string, Sketch)[] All => Codes.Select(k => (k.Value, k.Value, IsoCards.Card(k.Key))).ToArray();
    public static (string, string, Sketch)[] Variants
    {
        get
        {
            var l = new List<(string, string, Sketch)>(); MemberKind sq = MemberKind.ColumnSquareTube, rd = MemberKind.ColumnRoundTube;
            void Add(string kind, string note, IsoView v) => l.Add(("v", Codes[kind] + " " + note, IsoCards.Card(kind, v)));
            foreach (var k in new[] { "FinPlate", "FinPlateWeb", "EndPlate", "EndPlateFullWeb", "Seat", "ExtendedEndPlate", "HaunchedEndPlate", "Welded", "StubSplice", "TwoSidedExtended", "TubeStubSplice", "RoundStubSplice", "CapThrough", "CapEnd", "CapRigid", "CapEaves" })
                foreach (var s in new[] { 5.0, -5 }) Add(k, s > 0 ? "балка вверх" : "балка вниз", new IsoView { Slopes = new[] { s, s } });
            foreach (var s in new[] { new[] { 5.0, 5 }, new[] { -5.0, -5 }, new[] { 5.0, -5 } }) Add("CapTwoEnds", s[0] * s[1] < 0 ? "сквозной уклон" : s[0] > 0 ? "обе вверх" : "конёк", new IsoView { Slopes = s });
            foreach (var k in new[] { "FinPlate", "FinPlateWeb", "FinPlateTube", "EndPlate", "EndPlateFull", "Seat", "SeatTube", "AngleCleats" }) Add(k, "швеллер", new IsoView { Channel = true });
            foreach (var c in new[] { sq, rd }) foreach (var k in new[] { "CapThrough", "CapEnd", "CapTwoEnds", "CapRigid", "CapEaves" }) Add(k, c == sq ? "квадратная труба" : "круглая труба", new IsoView { Col = c });
            Add("FinPlate", "круглая труба", new IsoView { Col = rd }); Add("Seat", "круглая труба", new IsoView { Col = rd }); Add("CapRigid", "балка кончается", new IsoView { End = true });
            foreach (var y in new[] { new[] { 0.0, 180 }, new[] { 0.0, 90 }, new[] { 0.0, 90, 180, 270 } }) foreach (var k in Codes.Keys.Where(x => x.EndsWith("Multi"))) Add(k, y.Length == 4 ? "4 балки" : y[1] == 90 ? "2 балки углом" : "2 балки", new IsoView { Yaws = y });
            foreach (var k in new[] { "RoundExternalRingMulti", "RoundThroughDiaphragmsMulti", "RoundStubSpliceMulti" }) Add(k, "3 балки по 120°", new IsoView { Yaws = new[] { 10.0, 130, 250 } });
            return l.ToArray();
        }
    }
}
