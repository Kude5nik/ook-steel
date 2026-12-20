using System.IO; using System.Text;
var sb = new StringBuilder();
foreach (var (c, t, s) in Previews.All) sb.Append($"<figure data-class=\"{c}\">{s.ToSvg(330)}<figcaption>{t}</figcaption></figure>\n");
File.WriteAllText(args[0], sb.ToString());
