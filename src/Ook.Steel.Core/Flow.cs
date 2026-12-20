using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Selection;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;

namespace Ook.Steel.Core
{
    class CategoryFilter : ISelectionFilter
    {
        readonly BuiltInCategory _cat;
        public CategoryFilter(BuiltInCategory c) { _cat = c; }
        public bool AllowElement(Element e) => e.Category != null && Ids.Value(e.Category.Id) == (long)_cat;
        public bool AllowReference(Reference r, XYZ p) => false;
    }

    /// <summary>Shared create / edit workflow used by every connection plugin.</summary>
    public static class Flow
    {
        public static readonly List<string> Warnings = new List<string>();
        public static bool Quiet;
        /// <summary>Raised after a connection is built or rebuilt, inside its undo group (e.g. section colours). Not raised in self test.</summary>
        public static event Action<Document, ConnectionRecord> AfterBuild;
        static void ShowWarnings()
        {
            if (Warnings.Count > 0 && !Quiet) TaskDialog.Show("Ook", Lang.T("The connection was created with notes") + ":\n\n" + Lang.T(string.Join("\n", Warnings)) + "\n\n" + Lang.T("Details are in") + " " + Log.PathName);
            Warnings.Clear();
        }
        /// <summary>Members first (pre-selection or picking), then only the subtypes that fit them are offered
        /// (the others are greyed out with the reason), then the dimensions window.</summary>
        public static Result Create(UIApplication uiapp, string title, IEnumerable<IConnectionType> types)
        {
            var uidoc = uiapp.ActiveUIDocument; var doc = uidoc.Document;
            try
            {
                var list = types.ToList();
                var prompts = list[0].MemberPrompts;
                var members = new List<Element>();
                var pre = uidoc.Selection.GetElementIds().Select(doc.GetElement).Where(e => e != null).ToList();
                foreach (var (prompt, cat) in prompts)
                {
                    var hit = pre.FirstOrDefault(e => e.Category != null && Ids.Value(e.Category.Id) == (long)cat && !members.Contains(e));
                    if (hit != null && pre.Count == prompts.Count) { members.Add(hit); continue; }
                    var r = uidoc.Selection.PickObject(ObjectType.Element, new CategoryFilter(cat), Lang.T(prompt));
                    members.Add(doc.GetElement(r));
                }
                var ctxs = new Dictionary<IConnectionType, object>();
                var reasons = new Dictionary<IConnectionType, string>();
                foreach (var t in list)
                {
                    try { ctxs[t] = t.Analyze(doc, members); }
                    catch (OokException ex) { reasons[t] = ex.Message; }
                }
                if (ctxs.Count == 0)
                    throw new OokException("No connection type fits these members:\n\n" + string.Join("\n", reasons.Select(kv => "• " + kv.Key.Title + ": " + kv.Value)));
                var win = new SubtypeWindow(title, list, reasons);
                if (win.ShowDialog() != true || win.Selected == null) return Result.Cancelled;
                var type = win.Selected;
                var ctx = ctxs[type];
                var p = type.Defaults(doc, ctx);
                var pw = new ParamWindow(type, type.Fields(doc, ctx), p, v => type.Evaluate(ctx, v), false);
                if (pw.ShowDialog() != true || pw.Result != ParamResult.Ok) return Result.Cancelled;
                Run(doc, type, members, pw.Values, null, title);
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (OokException ex) { TaskDialog.Show("Ook", Lang.T(ex.Message)); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); TaskDialog.Show("Ook", Lang.T("Error") + ": " + Lang.T(ex.Message) + "\n\n" + Lang.T("Details are in") + " " + Log.PathName); return Result.Failed; }
        }

        /// <summary>Builds (or rebuilds when old != null) one connection as a single undo step.</summary>
        public static ConnectionRecord Run(Document doc, IConnectionType type, IList<Element> members, ParamSet p, ConnectionRecord old, string title)
        {
            if (!Quiet) Warnings.Clear();
            ConnectionRecord result;
            Log.Write($"Run {type.Kind}: " + string.Join("; ", p.Select(kv => kv.Key + "=" + kv.Value)));
            using (var tg = new TransactionGroup(doc, "Ook: " + type.Title))
            {
                tg.Start();
                type.Prepare(doc, p); // may load families in its own transactions
                using (var t = new Transaction(doc, "Ook: " + type.Title))
                {
                    var fo = t.GetFailureHandlingOptions(); fo.SetFailuresPreprocessor(new WarningCollector()); t.SetFailureHandlingOptions(fo);
                    t.Start();
                    if (old != null) { type.Restore(doc, old); DeleteParts(doc, old); doc.Regenerate(); }
                    var ctx = type.Analyze(doc, members);
                    var rec = new ConnectionRecord { Id = old?.Id ?? Guid.NewGuid().ToString("N"), Kind = type.Kind, Params = p, Members = members.Select(m => m.Id).ToList() };
                    if (old != null) rec.State = old.State; // keep original member state from the first build
                    var main = type.Build(doc, ctx, p, rec);
                    ConnectionStore.Save(doc, rec, main);
                    t.Commit();
                    result = rec;
                }
                if (!Quiet && AfterBuild != null)
                    foreach (Action<Document, ConnectionRecord> h in AfterBuild.GetInvocationList())
                    {
                        // a failure here must never undo the connection itself
                        try { h(doc, result); } catch (Exception ex) { Log.Write("AfterBuild: " + ex); }
                    }
                if (!Quiet && WeldSymbols.Supports(doc.ActiveView))
                {
                    try
                    {
                        using (var t = new Transaction(doc, "Ook: weld symbols"))
                        { t.Start(); WeldSymbols.Update(doc, doc.ActiveView); t.Commit(); }
                    }
                    catch (Exception ex) { Log.Write("Weld symbols: " + ex); }
                }
                tg.Assimilate();
            }
            ShowWarnings();
            return result;
        }

        public static void DeleteParts(Document doc, ConnectionRecord r)
        {
            var ids = r.Parts.Where(id => doc.GetElement(id) != null && !r.Members.Contains(id)).ToList();
            if (ids.Count > 0) doc.Delete(ids);
        }

        public static Result Edit(UIApplication uiapp)
        {
            var uidoc = uiapp.ActiveUIDocument; var doc = uidoc.Document;
            try
            {
                string id = uidoc.Selection.GetElementIds().Select(x => ConnectionStore.IdOf(doc.GetElement(x))).FirstOrDefault(x => x != null);
                if (id == null)
                {
                    var r = uidoc.Selection.PickObject(ObjectType.Element, Lang.T("Select a plate, bolt or weld of the connection (or a member)"));
                    var e = doc.GetElement(r);
                    id = ConnectionStore.IdOf(e);
                    if (id == null)
                    {
                        var list = ConnectionStore.ConnectionsOfMember(doc, e.Id);
                        if (list.Count == 1) id = list[0];
                        else if (list.Count > 1) throw new OokException("This member has several connections. Select a plate, bolt or weld of the one to edit.");
                    }
                }
                if (id == null) throw new OokException("The selected element is not part of an Ook connection.");
                var rec = ConnectionStore.Load(doc, id) ?? throw new OokException("Connection data not found (the main plate may have been deleted).");
                if (!Registry.Types.TryGetValue(rec.Kind, out var type)) throw new OokException($"The plugin for '{rec.Kind}' is not installed.");
                var members = rec.Members.Select(doc.GetElement).ToList();
                if (members.Any(m => m == null)) throw new OokException("A member of this connection was deleted.");
                var ctx = type.Analyze(doc, members);
                var pw = new ParamWindow(type, type.Fields(doc, ctx), rec.Params, v => type.Evaluate(ctx, v), true);
                if (pw.ShowDialog() != true) return Result.Cancelled;
                if (pw.Result == ParamResult.Delete)
                {
                    using (var t = new Transaction(doc, "Ook: delete connection"))
                    { t.Start(); type.Restore(doc, rec); DeleteParts(doc, rec); t.Commit(); }
                    return Result.Succeeded;
                }
                if (pw.Result == ParamResult.Ok) Run(doc, type, members, pw.Values, rec, type.Title);
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (OokException ex) { TaskDialog.Show("Ook", Lang.T(ex.Message)); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); TaskDialog.Show("Ook", Lang.T("Error") + ": " + Lang.T(ex.Message) + "\n\n" + Lang.T("Details are in") + " " + Log.PathName); return Result.Failed; }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class EditConnectionCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData c, ref string m, ElementSet e) => Flow.Edit(c.Application);
    }

    /// <summary>Revit warnings raised while building a connection (e.g. identical instances) are collected into Flow.Warnings and
    /// the log instead of interrupting with Revit's dialog; errors are left to Revit.</summary>
    public class WarningCollector : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor fa)
        {
            foreach (var f in fa.GetFailureMessages())
                if (f.GetSeverity() == FailureSeverity.Warning)
                {
                    var txt = f.GetDescriptionText();
                    Log.Write("Revit warning: " + txt);
                    if (!Flow.Warnings.Contains("Revit: " + txt)) Flow.Warnings.Add("Revit: " + txt);
                    fa.DeleteWarning(f);
                }
            return FailureProcessingResult.Continue;
        }
    }
}
