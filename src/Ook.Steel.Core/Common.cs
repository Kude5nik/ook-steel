using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;
using Sketch = Ook.Steel.Core.UI.Sketch;

namespace Ook.Steel.Core
{
    /// <summary>A common node (Pavel 2026-12-24): one choice for all beams at one column. It is no connection of its own: every beam gets an ordinary
    /// connection that knows the ones beside it, all built in one step, and each can be edited alone afterwards. This class is only its card.</summary>
    public sealed class CommonNode : IConnectionType
    {
        readonly Func<Sketch> _preview;
        public CommonNode(string kind, string title, string description, Func<Sketch> preview) { Kind = kind; Title = title; Description = description; _preview = preview; }
        public string Kind { get; }
        public string Title { get; }
        public string Description { get; }
        public Sketch Preview => _preview();
        static Exception No() => new OokException("A common node is made of ordinary connections.");
        public IList<(string prompt, BuiltInCategory cat)> MemberPrompts => throw No();
        public object Analyze(Document doc, IList<Element> members) => throw No();
        public ParamSet Defaults(Document doc, object ctx) => throw No();
        public List<FieldDef> Fields(Document doc, object ctx) => throw No();
        public List<Check> Evaluate(object ctx, ParamSet p) => throw No();
        public void Prepare(Document doc, ParamSet p) => throw No();
        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec) => throw No();
        public void Restore(Document doc, ConnectionRecord rec) => throw No();
    }

    /// <summary>What a common node is made of for the selected beams: which type each beam gets, in the order of building.</summary>
    public sealed class CommonPlan
    {
        public CommonNode Node;
        /// <summary>What the card shows of the selected beams.</summary>
        public object View;
        /// <summary>Why it does not suit them; null: it does.</summary>
        public string Why;
        /// <summary>beam: position in the selection; set: values that differ from the defaults of the type.</summary>
        public List<(int beam, IConnectionType type, ParamSet set)> Parts = new List<(int, IConnectionType, ParamSet)>();
        public CommonPlan Add(int beam, IConnectionType type, ParamSet set = null) { Parts.Add((beam, type, set)); return this; }
    }

    public static partial class Flow
    {
        /// <summary>Set by a test: changes the values of every connection of a common node.</summary>
        internal static Action<ParamSet> Adjust;
        /// <summary>A connection with automatic sizes for one beam.</summary>
        internal static Pick AutoPick(Document doc, IConnectionType type, object ctx, IList<Element> m, ParamSet set = null)
        {
            var p = AutoSize.Defaults(type, doc, ctx); p.Remove(Templates.Key);
            var rule = new ConnTemplate { Kind = type.Kind, Name = "", Values = new ParamSet(p), Auto = new HashSet<string>(type.Fields(doc, ctx).Where(f => f.Kind == FieldKind.Number || f.Kind == FieldKind.Choice).Select(f => f.Key)) };
            if (Adjust != null) { Adjust(p); Adjust(rule.Values); }
            if (set != null) foreach (var kv in set) { p[kv.Key] = kv.Value; rule.Values[kv.Key] = kv.Value; rule.Auto.Remove(kv.Key); }
            return new Pick { Type = type, P = p, Set = true, Rule = rule, Fixed = set, Beams = BeamsOf(type, ctx, m).ToList() };
        }

        /// <summary>Sizes all connections of a common node beside each other. Null and the reason when one of them cannot be built for its beam.</summary>
        internal static (Pick[] picks, string why) Compose(Document doc, CommonPlan plan, IList<IList<Element>> sets, IList<Dictionary<IConnectionType, object>> ctxs, IList<(IConnectionType, object, ParamSet)> built)
        {
            if (plan.Why != null) return (null, plan.Why);
            var picks = new Pick[sets.Count];
            string At(IConnectionType t, string text) => $"{Registry.Code(t.Kind)}: {text}";
            foreach (var (i, type, set) in plan.Parts)
                try
                {
                    var no = new Dictionary<IConnectionType, string>(); var ctx = ctxs[i][type];
                    TellBeside(doc, type, ctx, Others(picks, ctxs, BeamsOf(type, ctx, sets[i]), built), no, new Dictionary<IConnectionType, string>());
                    if (no.TryGetValue(type, out var hard)) return (null, At(type, hard));
                    picks[i] = AutoPick(doc, type, ctx, sets[i], set);
                }
                catch (OokException ex) { return (null, At(type, ex.Message)); }
            var left = sets.Select(m => Pairs.Key(m[0].Id, m[1].Id)).Except(picks.Where(p => p != null).SelectMany(p => p.Beams)).Count();
            if (left > 0) return (null, "It does not take all the selected beams.");
            FitBeside(doc, picks, ctxs, built);
            foreach (var (i, type, _) in plan.Parts)
                if (Check.Blocking(type.Evaluate(ctxs[i][type], new ParamSet(picks[i].P)), picks[i].P) is Check bad) return (null, At(type, bad.Text));
            return (picks, null);
        }

        /// <summary>CreateEach, first step: the cards of the common nodes (and of the types that take all beams). Returns the connections to build, the
        /// ordinary type chosen for all beams, or neither: back to the question.</summary>
        static (Pick[] picks, IConnectionType whole, bool look, ReadyType ready) PickCommon(Document doc, string title, List<CommonPlan> plans, List<IConnectionType> whole, IList<IList<Element>> sets, IList<Dictionary<IConnectionType, object>> ctxs, IList<(IConnectionType, object, ParamSet)> built, List<ReadyType> known)
        {
            var why = new Dictionary<IConnectionType, string>(); var clock = System.Diagnostics.Stopwatch.StartNew();
            using (Measure.Scope(doc))
                foreach (var plan in plans)
                {
                    string no; try { no = Compose(doc, plan, sets, ctxs, built).why; } catch (Exception ex) { Log.Write($"{plan.Node.Kind}: {ex}"); no = ex.Message; }
                    if (no != null) why[plan.Node] = no;
                }
            Log.Write($"Common nodes: {plans.Count - why.Count} of {plans.Count} fit, {clock.ElapsedMilliseconds} ms; " + string.Join("; ", why.Select(kv => Registry.Code(kv.Key.Kind) + " " + kv.Value)));
            while (true)
            {
                var win = new SubtypeWindow(title, whole.Concat(plans.Select(p => (IConnectionType)p.Node)), why, null,
                    t => plans.FirstOrDefault(p => p.Node == t)?.View ?? (ctxs[0].TryGetValue(t, out var cx) ? cx : null),
                    ready: Cards(known, (t, code) => plans.FirstOrDefault(p => Registry.Code(p.Node.Kind) == code)?.View ?? (t != null && ctxs[0].TryGetValue(t, out var cx) ? cx : null)));
                if (win.ShowDialog() != true || win.Selected == null && win.Ready == null) return (null, null, false, null);
                if (win.Ready is ReadyType rt) return (null, null, false, rt);
                if (!(win.Selected is CommonNode node)) return (null, win.Selected, false, null);
                var (picks, _) = Compose(doc, plans.First(p => p.Node == node), sets, ctxs, built); if (picks == null) continue;
                foreach (var p in picks.Where(p => p != null)) p.Common = Registry.Code(node.Kind);
                string name = Registry.Code(node.Kind) + " · " + Lang.T(node.Title);
                var td = new TaskDialog("Ook") { MainInstruction = name, MainContent = string.Join("\n", picks.Select((p, i) => (p, i)).Where(x => x.p != null).Select(x => $"{Lang.T("Beam")} {x.i + 1}: {Registry.Code(x.p.Type.Kind)} · {Lang.T(x.p.Type.Title)}")), CommonButtons = TaskDialogCommonButtons.Cancel };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Build all with automatic sizes"), Lang.T("Every connection can be changed afterwards with Edit Connection."));
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Look at the sizes of every beam first"));
                var a = td.Show();
                if (a == TaskDialogResult.CommandLink1) return (picks, null, false, null);
                if (a == TaskDialogResult.CommandLink2) return (picks, null, true, null);
            }
        }
    }
}
