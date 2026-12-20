using System.IO; using System.Text; using Ook.Steel.Core.UI;
var sb = new StringBuilder();
void Add((string c, string t, Sketch s)[] list) { foreach (var (c, t, s) in list) sb.Append($"<figure data-class=\"{c}\">{s.ToSvg(330)}<figcaption>{t}</figcaption></figure>\n"); }
if (args.Length > 1 && args[1] == "dims")
{
    foreach (var (n, set) in new[] { ("П1", Ook.Steel.BeamColumn.DimSketches.FinPlate(false)) })
        foreach (var (v, sk) in set)
        {
            sb.Append($"<figure>{sk.ToSvg(520)}<figcaption>{n} {v}</figcaption></figure>\n");
            foreach (var k in sk.DimKeys) sb.Append($"<figure>{sk.ToSvg(520, k)}<figcaption>{n} {v}: {k}</figcaption></figure>\n");
        }
}
else if (args.Length > 1 && args[1] == "extra2") Add(TubeProposals.Extra2);
else if (args.Length > 1 && args[1] == "extra") Add(TubeProposals.Extra);
else if (args.Length > 1 && args[1] == "round") Add(TubeProposals.Round);
else if (args.Length > 1 && args[1] == "tube") Add(TubeProposals.All);
else if (args.Length > 1 && args[1] == "nowelds") { Sketch.ShowWelds = false; Add(Previews.All); }
else Add(Previews.All);
File.WriteAllText(args[0], sb.ToString());
