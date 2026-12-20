using System.Collections.Generic;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;

namespace Ook.Steel.Core
{
    public enum Severity { Ok, Info, Warning, Error }

    public class Check
    {
        public Severity Level; public string Text;
        public Check(Severity l, string t) { Level = l; Text = t; }
        public static Check Rule(bool ok, Severity failLevel, string text) => new Check(ok ? Severity.Ok : failLevel, text);
    }

    public enum FieldKind { Number, Choice, Bool, Info }

    public class FieldDef
    {
        public string Key, Label, Group, Unit = "";
        public FieldKind Kind = FieldKind.Number;
        public List<string> Options = new List<string>();
        public FieldDef(string group, string key, string label, FieldKind kind = FieldKind.Number, string unit = "mm")
        { Group = group; Key = key; Label = label; Kind = kind; Unit = kind == FieldKind.Number ? unit : ""; }
    }

    /// <summary>One connection subtype (e.g. fin plate beam-to-column).</summary>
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
        /// <summary>Short subtype codes used in names and template series (e.g. "BeamColumn.ExtendedEndPlate" → "Ж1").</summary>
        public static readonly Dictionary<string, string> Codes = new Dictionary<string, string>();
        public static string Code(string kind) => kind != null && Codes.TryGetValue(kind, out var c) ? c : null;
    }
}
