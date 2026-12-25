using System.Collections.Generic;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    public enum Severity { Ok, Info, Warning, Error }

    public class Check
    {
        public Severity Level; public string Text;
        /// <summary>An error that only breaks a norm: the parts can still be modelled, so the user may build all the same (Pavel 2026-12-23).</summary>
        public bool Norm;
        /// <summary>Met only thanks to the 2 mm of Width: automatic sizes still try to do without them.</summary>
        public bool Slack;
        public Check(Severity l, string t) { Level = l; Text = t; }
        /// <summary>Marks a failed rule as a matter of the norm when the parts can be modelled.</summary>
        public Check NormIf(bool canBuild) { Norm = canBuild && Level == Severity.Error; return this; }
        /// <summary>The same check with a word in front (a part of a larger joint).</summary>
        public Check With(string prefix) => new Check(Level, prefix + Text) { Norm = Norm, Slack = Slack, Over = Over, By = By };
        /// <summary>Stored with a connection that was built although a norm is not met.</summary>
        public const string ForceKey = "force";
        /// <summary>The first check that stops the building; null: it can be built. Forced connections stop only at what cannot be built.</summary>
        public static Check Blocking(System.Collections.Generic.IEnumerable<Check> checks, Storage.ParamSet p)
        {
            bool force = p.B(ForceKey);
            foreach (var c in checks) if (c.Level == Severity.Error && !(force && c.Norm)) return c;
            return null;
        }
        /// <summary>A rule written as the requirement ("a ≥ b"). When it fails, the first comparison sign is turned round
        /// so the text states what was found: "Not met: a &lt; b".</summary>
        public static Check Rule(bool ok, Severity failLevel, string text) => new Check(ok ? Severity.Ok : failLevel, ok ? text : "Not met: " + Negate(text));
        /// <summary>A width that is a matter of good looks and practice (free ≥ 0: met). Up to 2 mm short is met too: rolled sections differ by that much (a beam
        /// 200 wide on a column 199 wide). slack: automatic sizes use these 2 mm only where nothing else helps (the edge of a column: Pavel 2026-12-25). forced: the bolts need this width whatever the sizes are, a note and no warning (Pavel 2026-12-25).</summary>
        public static Check Width(double free, bool forced, string text, string why = "the bolts need this width", bool slack = false)
        {
            if (free >= -1e-6) return new Check(Severity.Ok, text);
            if (free >= -2.01) return new Check(Severity.Ok, Negate(text) + " (within 2 mm)") { Slack = slack, By = slack ? -free : 0 };
            var no = forced ? new Check(Severity.Info, Negate(text) + ": normal here, " + why) : Rule(false, Severity.Warning, text); if (slack && !forced) { no.Over = true; no.By = -free; } return no;
        }
        /// <summary>A part that stands over the edge of the column by more than the 2 mm.</summary>
        public bool Over;
        /// <summary>By how much it stands over, mm: the smaller, the better, while the sizes are searched.</summary>
        public double By;
        public static string Negate(string text)
        {
            int i = text.IndexOfAny(new[] { '≥', '≤' });
            if (i < 0) { i = text.IndexOf('<'); return i < 0 ? text : text.Substring(0, i) + "≥" + text.Substring(i + 1); }   // "a < b" has failed: a ≥ b
            return text.Substring(0, i) + (text[i] == '≥' ? "<" : ">") + text.Substring(i + 1);
        }
    }

    public enum FieldKind { Number, Choice, Bool, Info }

    public class FieldDef
    {
        public string Key, Label, Group, Unit = "";
        /// <summary>Letter on the dimension sketch (EN 1993-1-8 style: p1, e1, e2, tp, kf…); empty = not dimensioned.</summary>
        public string Sym = "";
        public FieldKind Kind = FieldKind.Number;
        public List<string> Options = new List<string>();
        /// <summary>A plate size that follows from other fields (bolt rows, pitches, edge distances: their keys). Typed by hand, it sets
        /// those fields instead (AutoSize.Fit); Evaluate writes the present size under this key.</summary>
        public string[] Inner;
        /// <summary>Field that keeps such a plate centred (its top below the beam top), moved while it is Auto.</summary>
        public string Centre;
        /// <summary>One of the few sizes a user usually sets: its row stands out in the dimensions window (Pavel 2026-12-23).</summary>
        public bool Main => Inner != null || MainKeys.Contains(Key);
        /// <summary>Bolt size and rows, thickness of the main plate, angle size, length and depth of haunch, stub and seat, shared by all subtypes.</summary>
        static readonly HashSet<string> MainKeys = new HashSet<string> {
            "bolt", "fbolt", "rows", "rowsD", "frows", "mid", "ns",
            "tp", "ft", "tc", "td", "tr", "angle", "seat", "topAngle",
            "hH", "Lh", "Ls", "ts", "bs", "hr" };
        /// <summary>Fields that must be on for this one to matter (a tick, or a choice other than "None"), besides those of Parents.</summary>
        public string[] Needs;
        /// <summary>The same by key for all subtypes; a parent that a subtype does not have is ignored.</summary>
        static readonly Dictionary<string, string[]> Parents = new Dictionary<string, string[]> {
            ["tst"] = new[] { "stiff" }, ["ts"] = new[] { "stiff" }, ["trf"] = new[] { "webRf" }, ["tg"] = new[] { "gus" }, ["hg"] = new[] { "gus" },
            ["seT"] = new[] { "seat" }, ["seB"] = new[] { "seat" }, ["seH"] = new[] { "seat" }, ["seK"] = new[] { "seat", "welds" },
            ["capT"] = new[] { "cap" }, ["capZ"] = new[] { "cap" }, ["capO"] = new[] { "cap" }, ["capK"] = new[] { "cap", "welds" },
            ["tt"] = new[] { "top" }, ["et"] = new[] { "top" }, ["topAngle"] = new[] { "top" }, ["wt"] = new[] { "top" }, ["wtv"] = new[] { "top" },
            ["kc"] = new[] { "welds" }, ["kr"] = new[] { "welds" }, ["krc"] = new[] { "welds" } };
        /// <summary>False: the part this field belongs to is switched off, the dimensions window hides it (Pavel 2026-12-23).</summary>
        public bool Applies(IList<FieldDef> fields, ParamSet p)
        {
            IEnumerable<string> keys = Needs ?? new string[0];
            if (Parents.TryGetValue(Key, out var own)) keys = System.Linq.Enumerable.Concat(keys, own);
            else if (Key.StartsWith("kf", System.StringComparison.Ordinal) || Key.StartsWith("weldType", System.StringComparison.Ordinal)) keys = System.Linq.Enumerable.Concat(keys, new[] { "welds" });
            if ((Key == "capZ" || Key == "capO") && p.B("capF")) return false;   // the flush cap plate has neither
            foreach (var k in keys)
                foreach (var f in fields)
                    if (f.Key == k && (f.Kind == FieldKind.Bool && !p.B(k) || f.Kind == FieldKind.Choice && p.S(k) == "None")) return false;
            return true;
        }
        /// <summary>A size that the plugin chooses well by itself: shown only with "Show additional sizes" (Pavel 2026-12-23).</summary>
        public bool Extra => !Main && (Kind == FieldKind.Info ? Group != "Members" : ExtraKeys.Contains(Key));
        static readonly HashSet<string> ExtraKeys = new HashSet<string> {
            "gap", "top", "side", "ov", "pr", "root", "eb", "e2", "feb", "fLw", "w1", "pb", "et", "ws", "wsv", "wt", "wtv", "wb", "wc", "gc", "weldType", "weldTypeB",
            "seB", "seH", "capZ", "capO", "exH", "mxH", "midH", "tfH", "twH", "dHmax", "hA", "fin2", "tfs", "tws",
            "ox", "oy", "be", "ar", "gs", "bb", "bt", "bp", "trc", "hrc", "tg", "hg" };
        /// <summary>Place of a value in the list. One that is not offered here (a node type or an older node with other members) stands on the nearest size,
        /// not on the first one, which would be the thinnest plate.</summary>
        public int Pick(string val)
        {
            int i = Options.IndexOf(val ?? ""); if (i >= 0 || Options.Count == 0) return i;
            double Num(string s) => U.TryParse((s ?? "").TrimStart('M'), out var v) ? v : double.NaN;
            double want = Num(val); if (double.IsNaN(want)) return 0;
            for (int k = 0; k < Options.Count; k++) if (!double.IsNaN(Num(Options[k])) && (i < 0 || System.Math.Abs(Num(Options[k]) - want) < System.Math.Abs(Num(Options[i]) - want))) i = k;
            return i < 0 ? 0 : i;
        }
        /// <summary>A value as the user reads it: two decimals, ticks as signs, options in the language of the window.</summary>
        public string Shown(string v) => Kind == FieldKind.Bool ? (v == "1" || string.Equals(v, "true", System.StringComparison.OrdinalIgnoreCase) ? "✓" : "✗") : U.TryParse(v, out var d) ? U.F(d) : Lang.T(v ?? "");
        /// <summary>What is wrong with a number typed for this field; null: it can be a size. The checks of a type look at sizes that make sense: an empty field
        /// counted as 0 and a slip like 100000 only gave a warning (test of all fields, v129). usual: what the plugin takes for these members.</summary>
        public string Slip(string typed, double usual)
        {
            if (Kind != FieldKind.Number) return null;
            if (string.IsNullOrWhiteSpace(typed)) return "the field is empty";
            if (!U.TryParse(typed, out var v) || double.IsNaN(v) || double.IsInfinity(v)) return "is not a number";
            if (v < 0 && usual >= 0) return "must not be negative";
            return !(Inner != null && usual <= 0) && v > System.Math.Max(10 * System.Math.Abs(usual), Count ? 20 : 1000) ? "is far too large" : null;
        }
        /// <summary>The plate this size belongs to, by the name its number has in the pictures (Sketch.PlateNo); null: no plate, or one that is never seen from its face.</summary>
        public string Part
        {
            get
            {
                switch (Key)
                {
                    case "tp": case "info_H": case "info_W": return Group == "Angles" ? null : "main";
                    case "ft": case "fB": case "fBc": case "fL": case "info_fplate": return "flange";
                    case "seT": case "seB": case "seH": return "seat";
                    case "bs": case "hs": return Group == "Seat" ? "seat" : null;
                    case "ts": return Group == "Seat" ? "seat" : Group == "Beam" ? "bstiff" : null;
                    case "tr": case "br": return "bear";
                    case "tj": case "bj": case "info_joint": return "joint";
                    case "td": case "info_dia": return "dia";
                    case "tg": case "hg": return "gus";
                    case "trc": case "hrc": return "ribs";
                    case "twH": return "hweb";
                    case "tws": return "sweb";
                    default: return null;
                }
            }
        }
        /// <summary>Numbers of the plates, 1, 2, 3 in the order of the fields (those behind "Show additional sizes" last), for those that have a number in a picture; empty when there is only one.</summary>
        public static Dictionary<string, int> Numbers(IList<FieldDef> fields, ParamSet p, IEnumerable<string> inPictures)
        {
            var seen = new HashSet<string>(inPictures); var res = new Dictionary<string, int>();
            foreach (var f in System.Linq.Enumerable.OrderBy(fields, x => x.Extra)) if (f.Part != null && seen.Contains(f.Part) && !res.ContainsKey(f.Part) && f.Applies(fields, p)) res[f.Part] = res.Count + 1;
            if (res.Count < 2) res.Clear(); return res;
        }
        /// <summary>Label with the number of its plate: "Plate length 1 (from the column face)".</summary>
        public string Named(IDictionary<string, int> numbers)
        {
            string t = Lang.T(Label); if (Part == null || numbers == null || !numbers.TryGetValue(Part, out var n)) return t;
            int at = t.IndexOf(" (", System.StringComparison.Ordinal), by = t.IndexOf(" t ×", System.StringComparison.Ordinal); if (at < 0 || by >= 0 && by < at) at = by;
            return at < 0 ? t + " " + n : t.Substring(0, at) + " " + n + t.Substring(at);
        }
        /// <summary>A number of pieces (bolt rows): always whole.</summary>
        public bool Count => Kind == FieldKind.Number && Unit == "";
        public static FieldDef Size(string group, string key, string label, string sym, string centre, params string[] inner) =>
            new FieldDef(group, key, label) { Sym = sym, Centre = centre, Inner = inner };
        public FieldDef(string group, string key, string label, FieldKind kind = FieldKind.Number, string unit = "mm")
        { Group = group; Key = key; Label = label; Kind = kind; Unit = kind == FieldKind.Number ? unit : ""; }
    }

    /// <summary>A subtype with dimension sketches for its dimensions window: named views (Front, Top…) whose
    /// dimensions carry the parameter keys; the view showing the focused field is selected and that dimension highlighted.</summary>
    public interface IDimViews
    {
        IList<(string name, UI.Sketch sketch)> DimViews { get; }
    }

    /// <summary>A subtype that also takes a channel beam: its picture and dimension sketches follow the picked members.</summary>
    public interface IMemberViews
    {
        bool ChannelBeams { get; }
        UI.Sketch PreviewFor(object ctx);
        IList<(string name, UI.Sketch sketch)> DimViewsFor(object ctx);
    }

    /// <summary>One connection subtype (e.g. fin plate beam-to-column).</summary>
    /// <summary>A subtype that needs more members than a column-beam pair (two-sided nodes): the self test makes them
    /// (inside its rolled-back transaction group) when the test model has none.</summary>
    public interface ISelfTestSetup
    {
        /// <summary>Members for a test, with any element it had to create last; null when it cannot make them.</summary>
        IList<Element> TestMembers(Document doc, IList<Element> members);
    }

    /// <summary>A subtype that finds more members than the ones picked (opposite beam, other beams of the level):
    /// all of them are highlighted in the view while its dimensions window is open.</summary>
    public interface IAllMembers
    {
        IEnumerable<Element> AllMembers(object ctx);
    }

    public interface IConnectionType
    {
        string Kind { get; }
        string Title { get; }
        string Description { get; }
        UI.Sketch Preview { get; }
        /// <summary>Prompts for picking member elements, in order, with a category filter for each.</summary>
        IList<(string prompt, BuiltInCategory cat)> MemberPrompts { get; }
        /// <summary>Validates members and prepares geometry context; throws OokException with a clear message if unsupported.</summary>
        object Analyze(Document doc, IList<Element> members);
        ParamSet Defaults(Document doc, object ctx);
        List<FieldDef> Fields(Document doc, object ctx);
        /// <summary>Recomputes derived values (shown as Info fields) and returns detailing checks.</summary>
        List<Check> Evaluate(object ctx, ParamSet p);
        /// <summary>Families that must exist before the transaction (weld family is built outside transactions).</summary>
        void Prepare(Document doc, ParamSet p);
        /// <summary>Builds the connection inside an open transaction. Must fill rec.Parts and rec.State.</summary>
        Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec);
        /// <summary>Restores members (inside a transaction) before deleting or rebuilding.</summary>
        void Restore(Document doc, ConnectionRecord rec);
    }

    public static class Registry
    {
        public static readonly Dictionary<string, IConnectionType> Types = new Dictionary<string, IConnectionType>();
        public static void Add(IConnectionType t) => Types[t.Kind] = t;
        /// <summary>Short subtype codes used in names and template series (e.g. "BeamColumn.ExtendedEndPlate" → "R1").</summary>
        public static readonly Dictionary<string, string> Codes = new Dictionary<string, string>();
        /// <summary>Set by a category: largest beam slope of a subtype (degrees, 0 = horizontal only) and the slope of the picked beam
        /// for the subtype cards (ctx may be null). up: rises from the column; null = no direction (the beam runs over the column).</summary>
        public static System.Func<string, object, (double max, double slope, bool? up)> Slope;
        /// <summary>Set by a category: which beams a subtype for several beams takes (a line on its card), by kind.</summary>
        /// <summary>Called inside the transaction before a connection is built; true: a member was changed, the joint is analysed again.</summary>
        public static System.Func<Document, object, Storage.ConnectionRecord, bool> BeforeBuild;
        /// <summary>Called inside the transaction after the parts are built: by how much (mm) the column has to be lengthened so that every part finds
        /// steel behind it (0: it reaches far enough, or it cannot be changed: a warning is added). Then the parts are taken back, Lengthen is
        /// called, and the connection is built again.</summary>
        public static System.Func<Document, object, Storage.ConnectionRecord, double> TopShort;
        public static System.Action<Document, object, Storage.ConnectionRecord, double> Lengthen;
        /// <summary>Subtypes whose beam lies on the column top. Where both these and side joints fit, the subtype window asks which (Pavel 2026-12-23).</summary>
        public static readonly HashSet<string> OnTop = new HashSet<string>();
        public static readonly Dictionary<string, string> Limits = new Dictionary<string, string>();
        /// <summary>Set by a category: isometric picture of a subtype. ctx: geometry context of the picked members (null: typical node);
        /// many: the slopes differ from place to place, so the beams are shown level.</summary>
        public static System.Func<string, object, bool, UI.Sketch> Card;
        /// <summary>Set by a category: a type in a position chosen in "All connection types" (column top or middle; 0 level, 1 at an angle in plan, 2 rising, 3 falling).</summary>
        public static System.Func<string, bool, int, (UI.Sketch card, string no, string note)> Sample;
        /// <summary>Set by a category: its nodes for several beams, for "All connection types".</summary>
        public static readonly List<CommonNode> CommonNodes = new List<CommonNode>();
        /// <summary>Set by a category: how the beams of a geometry context slope, as the card shows it. Places that differ in it are drawn level.</summary>
        public static System.Func<object, string> Slopes;
        /// <summary>Several places selected, and their beams do not slope alike: the card shows them level.</summary>
        internal static bool Mixed(IEnumerable<object> ctxs) => Slopes != null && System.Linq.Enumerable.Count(System.Linq.Enumerable.Distinct(System.Linq.Enumerable.Select(ctxs, c => Slopes(c)))) > 1;
        /// <summary>Picture of a subtype for its card; the flat preview when there is no isometric one.</summary>
        public static UI.Sketch Picture(IConnectionType t, object ctx = null, bool many = false)
        {
            try { if (Card?.Invoke(t.Kind, ctx, many) is UI.Sketch s) return s; } catch (System.Exception ex) { Log.Write($"Card {t.Kind}: {ex.Message}"); }
            return ctx != null && t is IMemberViews mv ? mv.PreviewFor(ctx) : t.Preview;
        }
        /// <summary>Set by a category: the title for these members, where the usual one would be wrong ("column flange" at a tube); null: the usual one.</summary>
        public static System.Func<string, object, string> Titled;
        /// <summary>Title in the user's language for these members (ctx may be null).</summary>
        public static string TitleFor(IConnectionType t, object ctx) => Lang.T((ctx == null ? null : Titled?.Invoke(t.Kind, ctx)) ?? t.Title);
        /// <summary>Rigid or pinned: every description begins with the word.</summary>
        public static bool IsRigid(IConnectionType t) => t.Description.StartsWith("Rigid", System.StringComparison.Ordinal);
        /// <summary>Set by a category: subtypes to recommend among those that fit (ctxOf: their geometry), with the reason.</summary>
        public static System.Func<IEnumerable<IConnectionType>, System.Func<IConnectionType, object>, Dictionary<string, string>> Recommend;
        /// <summary>Set by a category: which of several beams at one column is set first (smaller = earlier), from the geometry of the types that fit it.</summary>
        public static System.Func<IEnumerable<object>, int> Turn;
        /// <summary>Set by a category: common nodes for all the beams selected at one column (sets: column and beam; the dictionaries: the types that suit
        /// each of them with their geometry). Those that do not suit are returned too, with the reason.</summary>
        public static System.Func<Document, IList<IList<Element>>, IList<Dictionary<IConnectionType, object>>, List<CommonPlan>> Common;
        /// <summary>Set by a category: subtypes that are less usual in Europe (a grey line on the card, listed after the usual ones).</summary>
        public static readonly HashSet<string> Rare = new HashSet<string>();
        /// <summary>Set by a category: what to do when a connection (first) overlaps a neighbouring one; pairs: "part / part" of the two.</summary>
        public static System.Func<Storage.ConnectionRecord, Storage.ConnectionRecord, IEnumerable<string>, List<string>> Advice;
        /// <summary>Set by a category: tells a subtype (its geometry ctx) which connections stand beside it at the same column, set in the windows or
        /// built already, so that its sizes keep clear of them. hard: it cannot stand beside them; soft: only with a change that its defaults make.</summary>
        public static System.Func<Document, IConnectionType, object, IList<(IConnectionType type, object ctx, ParamSet p)>, (string hard, string soft)> Beside;
        /// <summary>Set by a category: the depth of beam (mm) from which on a failed check passes with automatic sizes; null: the depth is not the cause.</summary>
        public static System.Func<Document, IConnectionType, object, Check, double?> Deeper;
        /// <summary>The next beams, not set yet, count for this type as if they got the same type (P1 round a tube): the first window already shows the room they need.</summary>
        public static System.Func<IConnectionType, object, bool> SameBeside;
        /// <summary>Line on a subtype card: "Slope up to 30°; your beam: 5° up from the column".</summary>
        public static string SlopeText(string kind, object ctx)
        {
            if (Slope == null) return null;
            var (max, slope, up) = Slope(kind, ctx);
            if (max < 0.6) return "Horizontal beams only";
            string s = $"Slope up to {U.F(max)}°";
            if (slope >= 0.5) s += $"; your beam: {U.F(System.Math.Round(slope, 1))}°" + (up == null ? "" : up.Value ? " up from the column" : " down from the column");
            return s;
        }
        public static string Code(string kind) => kind != null && Codes.TryGetValue(kind, out var c) ? c : null;
    }
}
