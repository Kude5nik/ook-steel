using System.Linq;
using Ook.Steel.BeamColumn;
using Ook.Steel.Core.UI;

/// <summary>Cards of the common nodes K1–K5 as the plugin draws them for different places (Pavel 2026-12-24).</summary>
static class IColumnProposals
{
    static Sketch C(string k, CommonView v = null) => IsoCards.Card(k, new IsoView { Common = v });
    static readonly string[] Codes = { "K1", "K2", "K3", "K4", "K5" };
    /// <summary>Sloped secondary beams: bolts, plate and beam have to lean together.</summary>
    public static (string, string, Sketch)[] Sloped => (from k in new[] { "K1", "K3" } from top in new[] { false, true } from ch in new[] { false, true } from f in new[] { -1, 0, 1 }
        select ("sec", $"{k} {(top ? "top" : "mid")} {(ch ? "channel " : "")}{(f < 0 ? "rises" : f > 0 ? "falls" : "level")}", C(k, new CommonView { Top = top, Channel = ch, Falls = f, Seconds = 1 }))).ToArray();
    /// <summary>Tubes with 2 to 6 beams: K6 and the rigid nodes C2m, C3m.</summary>
    public static (string, string, Sketch)[] Tubes => (from y in new[] { new[] { 0.0, 180 }, new[] { 0.0, 120, 240 }, new[] { 0.0, 90, 180, 270 }, new[] { 0.0, 72, 144, 216, 288 }, new[] { 0.0, 60, 120, 180, 240, 300 }, new[] { 0.0, 45, 90, 180, 270 } }
        from k in new[] { "K6", "K6s", "RoundThroughDiaphragmsMulti", "RoundStubSpliceMulti" } where k != "K6s" || y.All(a => a % 90 == 0)
        select ("tube", k + " " + y.Length, IsoCards.Card(k.TrimEnd('s'), new IsoView { Yaws = y, Common = new CommonView { Tube = true, Round = k != "K6s", Yaws = y } }))).ToArray();
    public static (string, string, Sketch)[] All =>
        Codes.Take(4).Select(k => ("mid", k, C(k))).Concat(Codes.Select(k => ("top", k + "t", C(k, new CommonView { Top = true }))))
        .Concat(new[] { 1, 2 }.SelectMany(r => Codes.Select(k => ("roof", k + "r" + r, C(k, new CommonView { Top = true, Roof = r })))))
        .Concat(new[] { ("k5", "K5 конёк", C("K5", new CommonView { Roof = 1 }.On(true))), ("k5", "K5s конёк", C("K5s", new CommonView { Roof = 1 }.On(false))), ("k5", "K5 ровно", C("K5", new CommonView().On(true))), ("k5", "K5s", C("K5s")), ("k5", "sec falls", C("K3", new CommonView { Top = true, Falls = 1 })), ("k5", "sec rises", C("K1", new CommonView { Top = true, Falls = -1 })) }).Concat(new[] { ("var", "drop", C("K3", new CommonView { Lower = true })), ("var", "channel", C("K3", new CommonView { Channel = true })), ("var", "one", C("K3", new CommonView { Mains = 1 })), ("var", "four", C("K3", new CommonView { Seconds = 2 })) }).ToArray();
}
/// <summary>The cards of T1 as they are in the plugin: one beam that runs on over the column.</summary>
static class OverSheet
{
    static Sketch C(MemberKind k, double s) => IsoCards.Card("CapThrough", new IsoView { Col = k, Slopes = new[] { s, s } });
    public static (string, string, Sketch)[] All => new (string, string, Sketch)[] { ("t", "a", C(MemberKind.ColumnI, 0)), ("t", "b", C(MemberKind.ColumnSquareTube, 0)), ("t", "c", C(MemberKind.ColumnRoundTube, 0)), ("t", "d", C(MemberKind.ColumnI, 12)) };
}
