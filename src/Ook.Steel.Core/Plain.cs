using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ook.Steel.Core
{
    /// <summary>What a failed check means for the user (Pavel 2026-12-24): it cannot be built, it breaks a norm, or it is only advice.</summary>
    public enum Meaning { None, Build, Norm, Advice }

    /// <summary>
    /// Failed checks in plain words (Pavel 2026-12-24: "Not met: Nuts clear the beam web: 12 &lt; 18" was read the wrong way round). The checks keep their
    /// English requirement as text ("a ≥ b"), the plugin compares and stores that; here it becomes "The nuts are too close to the beam web" and
    /// "Free distance: 12 mm, needed at least 18 mm". Lang.T does it for every text with "Not met: ", so all windows and messages say the same.
    /// </summary>
    public static class Plain
    {
        public const string Failed = "Not met: ";

        /// <summary>Measure to show instead of the words of the rule: Free = "Free distance", Raw = the rule as it is written, Note = what stands in its brackets, None = nothing.</summary>
        const string Free = "Free distance", Raw = "", Note = "()", None = "-";

        /// <summary>Words of a rule → what has happened. The first line that suits counts.</summary>
        static readonly (string rule, string head, string label)[] Heads =
        {
            // bolts, nuts, holes against other parts
            ("Lowest bolts clear the bottom flange and the bolts to", "The lowest bolts are too close to the bottom flange or to the bolts of the cap plate", Free),
            ("Lowest bolts clear the heads", "The lowest bolts are too close to the bolts in the flange", Free),
            ("Lowest bolts clear the bottom flange", "The lowest bolts are too close to the bottom flange", Free),
            ("Erection bolts above the bottom flange", "The lowest bolts are too close to the bottom flange", null),
            ("Top bolts inside the column clear", "The top bolts are too close to the cap plate", Free),
            ("(Top|Upper) bolts clear the top flange", "The top bolts are too close to the top flange", Free),
            ("Flange bolts clear the web fin plate", "The bolts in the flange meet the plate at the beam web", null),
            ("Flange bolts clear the end plate|Bolts to the cap plate clear the end plate", "The bolts in the flange are too close to the end plate", Free),
            ("Nuts under the cap plate clear", "The nuts under the cap plate are too close to the column or its ribs", Free),
            ("bolts clear the column|Bolts clear the column", "The bolts are too close to the column or its stiffener", Free),
            ("Bolt heads (clear the column|inside the column clear the) stiffeners", "The bolt heads are too close to the column stiffeners", Free),
            ("nuts clear the stiffener|Nuts clear the gusset", "The nuts are too close to the stiffener", Free),
            ("Nuts of the lowest row clear the haunch", "The lowest nuts are too close to the haunch", Free),
            ("Nut/head clears the weld", "The nuts are too close to the weld at the column", null),
            ("clear the column root radii|bolt head/nut clear of the root radius", "The bolt heads or nuts are too close to the rounded corner of the section", Free),
            ("hole clear of the root radius|Bolt holes clear the channel flange roots", "The bolt holes are too close to the rounded corner of the section", Free),
            ("Bolt collar clears the web", "The bolt collar is too close to the beam web", Free),
            ("[Nn]uts? clears? the (beam )?web", "The nuts are too close to the beam web", Free),
            ("[Nn]ut(s|/head)? clears? (the )?(sloped )?(beam |top |bottom )?flange", "The nuts are too close to the beam flange", Free),
            ("[Hh]oles clear the beam web", "The bolt holes are too close to the beam web", Free),
            ("[Hh]oles clear the beam flange", "The bolt holes are too close to the beam flange", Free),
            ("bolt ends in the angle corner", "The bolts meet each other in the corner of the angle", Free),
            ("Bolts outside the column flanges", "The bolts lie between the column flanges and are hard to tighten", Free),
            ("Room to put the bolts in", "There is not enough room to put the bolts in", null),
            ("Room for bolting between the beam flanges", "There is little room to tighten the bolts beside the neighbouring beam", "Gap to the column"),
            ("Bolt to the inner side of the tube wall", "The bolt is too close to the corner of the tube", Free),
            ("Bolt end inside the tube", "The bolt is too long for this tube", Raw),
            ("Clamped thickness", "The clamped plates do not suit the length of the blind bolt", Raw),
            // plates against other parts
            ("Fin plates? clears? the|fin plate clears", "The plate at the beam web is too close to the diaphragm", Free),
            ("Plate (top|bottom) clears", "The plate does not fit between the beam flanges", None),
            ("Plate clears the beam (top|bottom) flange|Plate within the beam depth", "The plate does not fit between the beam flanges", Free),
            ("Plate clears the column flanges inside", "The plate does not fit between the column flanges", Free),
            ("Plate clears the column stiffeners", "The plate is too close to the column stiffeners", Free),
            ("on the flat part of the column web", "The connection does not fit on the flat part of the column web", Free),
            ("within the column flange width|Plate within the tube width", "The connection is wider than the face of the column", Free),
            ("on the tube D=", "The connection is too wide for this round tube", Raw),
            ("Stiffener clear of the beam end", "The stiffener is too close to the beam end", Free),
            ("leaves room for the stiffener|outstand .* leaves room|Room for a web plate", "There is no room for this part", Raw),
            ("above the column end", "This part comes lower than the end of the column", Free),
            ("Beam flange within the diaphragm width", "The diaphragm is narrower than the beam flange", Raw),
            ("[Dd]iaphragms of their own|Distance between bottom diaphragms", "The diaphragms are too close to each other", null),
            ("Cap plate .* above the beam top", "The cap plate is too close to the beam", null),
            ("Parts of the joint above the beam top", "Parts of the connection stand out above the beam", null),
            ("Cap plate beyond the column", "The cap plate is too small for the weld round the column", null),
            ("Plate beyond the beam", "The plate is too small for the weld round the beam", null),
            ("Plate narrower than the beam flange", "The plate is too wide for the welds at its sides", null),
            ("Projection beyond the far wall|Diaphragm projection", "There is little room for the weld outside the tube", null),
            ("Seat projects beyond", "The seat hardly projects beyond the plate that stands on it", null),
            ("Bearing length", "The beam has little bearing on the seat", null),
            // the members
            ("Beam fits between the column flanges", "The beam does not fit between the column flanges", Free),
            ("Beam flange to column flange", "There is little room between the beam and the column flanges", Free),
            ("Beam flange corner", "The beam flange meets the rounded corner of the column", Note),
            ("Beam end clears the column flange tips", "The beam end is too close to the column flanges", Free),
            ("Beam end clears the connections", "The beam end is too close to the neighbouring connection", Free),
            ("(Beam|Column) lengthened by", "The beam or the column ends too far from the connection", null),
            ("Beam undersides at one level|beam tops at the same level", "The beams are at different heights", null),
            ("webs in one line", "The beam webs are not in one line", null),
            ("Beams of one depth", "The beams have different depths", null),
            ("Tube wall slenderness", "The tube wall is thin for the size of the tube", null),
            ("thickness .* 2·t0·fu0", "The plate is too thick for this tube wall", null),
            // haunch
            ("Haunch flange angle", "The haunch is too steep", null),
            ("[Hh]aunch flange slope|haunch flange must rise|Haunch depth|haunch web .* depth difference|fits on the stub", "The haunch is not possible with these sizes", Raw),
            // number of bolts
            ("Number of bolt rows|At least|Bolts in the bottom flange", "There are too few bolts", Raw),
            ("[Rr]ows .*(within| 0$)", "This number of bolt rows is not possible", Raw),
            ("Inner rows .* apart", "The bolt rows are far apart for this deep beam", Raw),
            // welds
            ("throat a", "The weld is too thin", null),
            ("minimum for the thicker part", "The weld is too thin for the thicker part", null),
            ("1\\.2·t min", "The weld is too thick for the thinner part", null),
            ("leg is a whole number", "The weld leg must be a whole number from 3 to 20 mm", Raw),
            ("max\\(30; 6a\\)", "The weld is too short", null),
            ("Weld leg .* gap", "The weld meets the beam end", null),
            ("Weld root gap .*<", "The gap for the weld is too narrow", null),
            ("Weld root gap", "The gap for the weld is too wide", null),
            // spacing (EN 1993-1-8 Table 3.3, DBN)
            ("Flange plate width .*within the ring", "The flange plate is wider than the ring round the tube", Note),
            ("ring width", "The ring round the tube has an unusual width", null),
            ("min\\(14t|12t\\)", "The bolts are too far from each other", null),
            ("4t \\+ 40|min\\(4·d0", "The bolts are too far from the edge", null),
            ("([Pp]itch|[Gg]auge|\\bp[123]\\b|\\bbp\\b|[Rr]ows?\\b.*apart|Lowest (bolt )?row|cross centres|Inner bolt rows).*·d0", "The bolts are too close to each other", null),
            ("[<>] [\\d.]+·d0", "The bolts are too close to the edge", null),
            // plates by themselves
            ("Plate length .*0\\.6·h", "The plate is short for this beam", null),
            ("Bolt line from", "The bolts are far from the support of the plate", null),
            ("Plate t = .*0\\.5d", "The plate is thick for a pinned connection", null),
            ("End plate t = .*0\\.8·d", "The end plate is thin for these bolts", null),
            ("local buckling", "The stiffener is thin for its width", null),
            ("Top angle t = ", "The top angle is thicker than it should be", null),
            (" t = [\\d.]+ <|Stiffener thickness", "A plate is thinner than recommended", null),
            ("within", "A size is out of its range", Raw),
        };

        static readonly Regex Number = new Regex(@"(?<![\w.·/Ø-])-?\d+(\.\d+)?(?![\w./·])", RegexOptions.CultureInvariant);
        static readonly (Regex rx, string head, string label)[] Rx = Heads.Select(h => (new Regex(h.rule, RegexOptions.CultureInvariant), h.head, h.label)).ToArray();
        static readonly Regex NormName = new Regex(@"DBN V|EN 1993|4t \+ 40|min\(14t", RegexOptions.CultureInvariant);

        /// <summary>For the word in front of a failed check and its count.</summary>
        public static Meaning Of(Check c) =>
            c.Level == Severity.Error ? c.Norm ? Meaning.Norm : Meaning.Build
            : c.Level != Severity.Warning ? Meaning.None
            : c.Text.Contains(Failed) && NormName.IsMatch(c.Text) ? Meaning.Norm : Meaning.Advice;

        public static string Word(Meaning m) => m == Meaning.Build ? "Cannot be built" : m == Meaning.Norm ? "Norm not met" : m == Meaning.Advice ? "Advice" : "";
        public static string Mark(Meaning m) => m == Meaning.Build ? "✖" : m == Meaning.Norm ? "§" : m == Meaning.Advice ? "▲" : "";

        /// <summary>A check for display, translated: what has happened, and the numbers (null: nothing to add).</summary>
        public static (string head, string detail) Say(string text)
        {
            int i = (text ?? "").IndexOf(Failed, StringComparison.Ordinal);
            if (i < 0) return (Lang.T(text), null);
            var (h, d) = Split(text.Substring(i + Failed.Length));
            return (Lang.T(text.Substring(0, i)) + h, d);
        }

        /// <summary>The same in one line, for messages. Every "Not met: …" in a longer text.</summary>
        internal static string Lines(string text, Func<string, string> rest)
        {
            var sb = new System.Text.StringBuilder(); int at = 0;
            while (true)
            {
                int i = text.IndexOf(Failed, at, StringComparison.Ordinal);
                if (i < 0) { sb.Append(rest(text.Substring(at))); return sb.ToString(); }
                sb.Append(rest(text.Substring(at, i - at)));
                int from = i + Failed.Length, end = text.IndexOf('\n', from); if (end < 0) end = text.Length;
                int next = text.IndexOf("; " + Failed, from, StringComparison.Ordinal); if (next >= 0 && next < end) end = next;
                var (h, d) = Split(text.Substring(from, end - from)); sb.Append(d == null ? h : h + ". " + d); at = end;
            }
        }

        static (string head, string detail) Split(string rule)
        {
            rule = rule.Trim();
            // a joint of several beams names the beam first
            var beam = Regex.Match(rule, @"^Beam \d+: "); if (beam.Success) { var (h, d) = Split(rule.Substring(beam.Length)); return (Lang.T(beam.Value.TrimEnd()) + " " + h, d); }
            string head = null, label = null;
            foreach (var x in Rx) if (x.rx.IsMatch(rule)) { head = x.head; label = x.label; break; }
            if (label == None) return (Lang.T(head), null);
            if (label == Raw)
            {
                rule = Regex.Replace(rule, @" leaves room for (a|the) (bolt row:|stiffener( weld)?)", ""); rule = Regex.Replace(rule, @" fits on the stub \(([\d.]+)\)", ", stub $1");
                return (Lang.T(head), Lang.T(rule));
            }
            if (label == Note) { int a = rule.IndexOf('('), z = rule.LastIndexOf(')'); return (Lang.T(head), a >= 0 && z > a ? Lang.T(rule.Substring(a + 1, z - a - 1)) : null); }
            int s = rule.IndexOfAny(new[] { '<', '>', '≥', '≤' });
            if (s < 0) return head == null ? (Lang.T(rule), null) : (Lang.T(head), null);
            bool less = rule[s] == '<' || rule[s] == '≤';   // what was found is too small

            string left = rule.Substring(0, s).Trim(), right = rule.Substring(s + 1).Trim(), note = null;
            int cut = right.IndexOf("; longer", StringComparison.Ordinal); if (cut > 0) { note = right.Substring(cut + 2); right = right.Substring(0, cut); }
            cut = right.IndexOf(" (", StringComparison.Ordinal); if (cut > 0) { string t = right.Substring(cut + 1).Trim(); right = right.Substring(0, cut); note = note ?? (t.StartsWith("(", StringComparison.Ordinal) && t.EndsWith(")", StringComparison.Ordinal) ? t.Substring(1, t.Length - 2) : t); }
            if (note != null && note.StartsWith("(", StringComparison.Ordinal)) note = note.Substring(1).Replace("): ", "; ");
            // "18 under the bolt collar": the words belong to the note
            var tail = Regex.Match(right, @"^(.*?[\d.]+°?) ([a-z]{4,} .+)$"); if (tail.Success) { right = tail.Groups[1].Value; note = tail.Groups[2].Value + (note == null ? "" : "; " + note); }
            cut = right.IndexOf(", ", StringComparison.Ordinal); if (cut > 0 && right.IndexOf("max(", StringComparison.Ordinal) < 0) { note = note ?? right.Substring(cut + 2); right = right.Substring(0, cut); }

            // the last number on the left is what was found
            string found = null; var ms = Number.Matches(left);
            if (ms.Count > 0)
            {
                var m = ms[ms.Count - 1]; found = m.Value; string after = left.Substring(m.Index + m.Length).TrimStart('°').Trim(), before = left.Substring(0, m.Index).TrimEnd(' ', '=', ':');
                if (after == "mm") after = "";
                left = after == "" ? before : before + " " + after;
            }
            bool angle = rule.Contains("°"), plain = left.Contains("slenderness");
            string Unit(string v) => v + (angle ? "°" : plain ? "" : " " + Lang.T("mm"));
            string need, how = null; right = right.TrimEnd('°').Trim(); if (right.EndsWith(" mm", StringComparison.Ordinal)) right = right.Substring(0, right.Length - 3);
            int eq = right.LastIndexOf(" = ", StringComparison.Ordinal);
            if (eq > 0 && Number.Match(right.Substring(eq + 3)) is Match q && q.Success && q.Length == right.Length - eq - 3) { need = Unit(q.Value); how = right.Substring(0, eq); }
            else if (Number.Match(right) is Match w && w.Success && w.Index + w.Length == right.Length && Number.Matches(right).Count == 1) { need = Unit(w.Value); how = w.Index > 0 ? right.Substring(0, w.Index).Trim() : null; }
            else need = Lang.T(Words(right, left));
            string what = label ?? left;
            // an overlap is easier to understand than a negative distance
            bool over = found != null && label == Free && found.StartsWith("-", StringComparison.Ordinal);
            string now = found == null ? "" : over ? Lang.T("The parts overlap by") + " " + Unit(found.Substring(1)) : Lang.T(what) + ": " + Unit(found);
            if (found == null) now = Lang.T(what);
            // no words of its own: the size is named in the headline
            if (head == null) { now = found == null ? "" : Unit(found); return (Lang.T(left) + ": " + Lang.T(less ? "smaller than needed" : "larger than allowed"), Rest()); }
            return (Lang.T(head), Rest());
            string Rest()
            {
                var extra = new[] { how == null ? null : Words(how, left), note }.Where(x => !string.IsNullOrEmpty(x)).Select(x => Lang.T(x.Trim())).ToList();
                return (now == "" ? "" : now + ", ") + Lang.T(over ? "the gap has to be at least" : less ? "needed at least" : "allowed at most") + " " + need + (extra.Count > 0 ? " (" + string.Join("; ", extra) + ")" : "");
            }
        }

        /// <summary>Signs of the norms in words: "2.2·d0" → "2.2 × hole diameter".</summary>
        static string Words(string f, string of)
        {
            string big = of.Contains("ring") ? "column size" : "hole diameter";
            string R(string s, string rx, string by) => Regex.Replace(s, rx, by, RegexOptions.CultureInvariant);
            f = R(f, @"([\d.]+)·d0\b", "$1 × " + big); f = R(f, @"([\d.]+)·b0\b", "$1 × column size");
            f = R(f, @"\bd0/2\b", "half the hole diameter"); f = R(f, @"\bh/2\b", "half the beam depth");
            f = R(f, @"([\d.]+)(·d|d)\b", "$1 × bolt diameter"); f = R(f, @"([\d.]+)·h\b", "$1 × beam depth");
            f = R(f, @"([\d.]+)·t min\b", "$1 × thickness"); f = R(f, @"([\d.]+)(·t|t)\b", "$1 × thickness"); f = R(f, @"\b6a\b", "6 × weld throat");
            f = R(f, @"\btp / 0\.15", "plate thickness / 0.15"); f = R(f, @"\bp2 \+ d\b", "bolt gauge + bolt diameter");
            f = R(f, @"([\d.]+)·kf\b", "$1 × weld leg"); f = R(f, @"\bkfw?\b", "weld leg"); f = R(f, @"\bhr\b", "ring width");
            if (f == "d") f = "bolt diameter";
            f = f.Replace("min(", "the smaller of (").Replace("max(", "the larger of (");
            return f;
        }

        /// <summary>The rule without its numbers and signs: the same for the passed and the failed check.</summary>
        internal static string Topic(string text) => Regex.Replace(text.Replace(Failed, ""), @"[\d.\-≥≤<>\s]", "");

        /// <summary>The numbers in the text of a check.</summary>
        internal static IEnumerable<double> Numbers(string text) => Number.Matches(text).Cast<Match>().Select(m => double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture));

        /// <summary>How far a check is from passing, as a part of what is needed; 0: it passes or has no numbers.</summary>
        internal static double Miss(Check c)
        {
            int i = c.Text.IndexOf(Failed, StringComparison.Ordinal); if (i < 0 || c.Level < Severity.Warning) return 0;
            string t = c.Text.Substring(i + Failed.Length); int s = t.IndexOfAny(new[] { '<', '>', '≥', '≤' }); if (s < 0) return 1;
            var l = Number.Matches(t.Substring(0, s)); string right = t.Substring(s + 1); int cut = right.IndexOf(" (", StringComparison.Ordinal); if (cut > 0) right = right.Substring(0, cut);
            var r = Number.Matches(right); if (l.Count == 0 || r.Count == 0) return 1;
            double a = double.Parse(l[l.Count - 1].Value, System.Globalization.CultureInfo.InvariantCulture), b = double.Parse(r[r.Count - 1].Value, System.Globalization.CultureInfo.InvariantCulture);
            return Math.Abs(a - b) / Math.Max(1, Math.Abs(b));
        }
    }
}
