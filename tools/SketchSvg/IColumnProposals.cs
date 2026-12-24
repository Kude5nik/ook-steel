using System.Linq;
using Ook.Steel.BeamColumn;
using Ook.Steel.Core.UI;

/// <summary>Cards of the common nodes K1–K5 as the plugin draws them for different places (Pavel 2026-12-24).</summary>
static class IColumnProposals
{
    static Sketch C(string k, CommonView v = null) => IsoCards.Card(k, new IsoView { Common = v });
    static readonly string[] Codes = { "K1", "K2", "K3", "K4", "K5" };
    public static (string, string, Sketch)[] All =>
        Codes.Take(4).Select(k => ("mid", k, C(k))).Concat(Codes.Select(k => ("top", k + "t", C(k, new CommonView { Top = true }))))
        .Concat(new[] { 1, 2 }.SelectMany(r => Codes.Select(k => ("roof", k + "r" + r, C(k, new CommonView { Top = true, Roof = r })))))
        .Concat(new[] { ("var", "drop", C("K3", new CommonView { Lower = true })), ("var", "channel", C("K3", new CommonView { Channel = true })), ("var", "one", C("K3", new CommonView { Mains = 1 })), ("var", "four", C("K3", new CommonView { Seconds = 2 })) }).ToArray();
}
/// <summary>The cards of T1 as they are in the plugin: one beam that runs on over the column.</summary>
static class OverSheet
{
    static Sketch C(MemberKind k, double s) => IsoCards.Card("CapThrough", new IsoView { Col = k, Slopes = new[] { s, s } });
    public static (string, string, Sketch)[] All => new (string, string, Sketch)[] { ("t", "a", C(MemberKind.ColumnI, 0)), ("t", "b", C(MemberKind.ColumnSquareTube, 0)), ("t", "c", C(MemberKind.ColumnRoundTube, 0)), ("t", "d", C(MemberKind.ColumnI, 12)) };
}
