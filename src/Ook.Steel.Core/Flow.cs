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
        public static Result Create(UIApplication uiapp, string title, IEnumerable<IConnectionType> types)
        {
            var uidoc = uiapp.ActiveUIDocument; var doc = uidoc.Document;
            try
            {
                var win = new SubtypeWindow(title, types);
                if (win.ShowDialog() != true || win.Selected == null) return Result.Cancelled;
                var type = win.Selected;
                var members = new List<Element>();
                foreach (var (prompt, cat) in type.MemberPrompts)
                {
                    var r = uidoc.Selection.PickObject(ObjectType.Element, new CategoryFilter(cat), prompt);
                    members.Add(doc.GetElement(r));
                }
                var ctx = type.Analyze(doc, members);
                var p = type.Defaults(doc, ctx);
                var pw = new ParamWindow(type, type.Fields(doc, ctx), p, v => type.Evaluate(ctx, v), false);
                if (pw.ShowDialog() != true || pw.Result != ParamResult.Ok) return Result.Cancelled;
                Run(doc, type, members, pw.Values, null, title);
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (OokException ex) { TaskDialog.Show("Ook", ex.Message); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); TaskDialog.Show("Ook", "Error: " + ex.Message + "\n\nDetails are in " + Log.PathName); return Result.Failed; }
        }

        /// <summary>Builds (or rebuilds when old != null) one connection as a single undo step.</summary>
        static void Run(Document doc, IConnectionType type, IList<Element> members, ParamSet p, ConnectionRecord old, string title)
        {
            Log.Write($"Run {type.Kind}: " + string.Join("; ", p.Select(kv => kv.Key + "=" + kv.Value)));
            using (var tg = new TransactionGroup(doc, "Ook: " + type.Title))
            {
                tg.Start();
                type.Prepare(doc, p); // may load families in its own transactions
                using (var t = new Transaction(doc, "Ook: " + type.Title))
                {
                    t.Start();
                    if (old != null) { type.Restore(doc, old); DeleteParts(doc, old); doc.Regenerate(); }
                    var ctx = type.Analyze(doc, members);
                    var rec = new ConnectionRecord { Id = old?.Id ?? Guid.NewGuid().ToString("N"), Kind = type.Kind, Params = p, Members = members.Select(m => m.Id).ToList() };
                    if (old != null) rec.State = old.State; // keep original member state from the first build
                    var main = type.Build(doc, ctx, p, rec);
                    ConnectionStore.Save(doc, rec, main);
                    t.Commit();
                }
                tg.Assimilate();
            }
        }

        static void DeleteParts(Document doc, ConnectionRecord r)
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
                    var r = uidoc.Selection.PickObject(ObjectType.Element, "Select a plate, bolt or weld of the connection (or a member)");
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
            catch (OokException ex) { TaskDialog.Show("Ook", ex.Message); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); TaskDialog.Show("Ook", "Error: " + ex.Message + "\n\nDetails are in " + Log.PathName); return Result.Failed; }
        }
    }

    [Transaction(TransactionMode.Manual)]
    public class EditConnectionCommand : IExternalCommand
    {
        public Result Execute(ExternalCommandData c, ref string m, ElementSet e) => Flow.Edit(c.Application);
    }

    /// <summary>Ribbon helpers: tab "Ook", panel "Steel Connections", shared Edit button.</summary>
    public static class Ribbon
    {
        public const string Tab = "Ook", PanelName = "Steel Connections";

        public static RibbonPanel Panel(UIControlledApplication app)
        {
            try { app.CreateRibbonTab(Tab); } catch { /* tab already exists (other Ook plugins) */ }
            var panel = app.GetRibbonPanels(Tab).FirstOrDefault(p => p.Name == PanelName) ?? app.CreateRibbonPanel(Tab, PanelName);
            KeepAlive(app); // every steel add-on gets the pyRevit-reload protection automatically
            return panel;
        }

        public static void AddButton(RibbonPanel panel, string name, string text, string assembly, string cls, UI.Sketch icon, string tip)
        {
            if (panel.GetItems().Any(i => i.Name == name)) return;
            var d = new PushButtonData(name, text, assembly, cls) { ToolTip = tip };
            try { d.LargeImage = icon.ToBitmap(32); d.Image = icon.ToBitmap(16); } catch { }
            panel.AddItem(d);
        }

        static Autodesk.Windows.RibbonPanel _adPanel;
        static bool _watching;
        static DateTime _lastCheck;

        /// <summary>pyRevit "Reload" rebuilds the Ook tab and drops panels it does not own.
        /// While Revit is idle we check every 2 s and put our panel back if it is missing.</summary>
        public static void KeepAlive(UIControlledApplication app)
        {
            if (_watching) return;
            _watching = true;
            try { _adPanel = FindAdPanel(); } catch (Exception ex) { Log.Write("Ribbon watch: " + ex.Message); }
            app.Idling += (s, e) =>
            {
                if ((DateTime.Now - _lastCheck).TotalSeconds < 2) return;
                _lastCheck = DateTime.Now;
                try { Restore(); } catch (Exception ex) { Log.Write("Ribbon restore: " + ex.Message); }
            };
        }

        static Autodesk.Windows.RibbonTab AdTab() =>
            Autodesk.Windows.ComponentManager.Ribbon?.Tabs.FirstOrDefault(t => t.Id == Tab || t.Title == Tab);

        static Autodesk.Windows.RibbonPanel FindAdPanel() =>
            AdTab()?.Panels.FirstOrDefault(p => p.Source != null && p.Source.Title == PanelName);

        static void Restore()
        {
            var ribbon = Autodesk.Windows.ComponentManager.Ribbon;
            if (ribbon == null) return;
            if (_adPanel == null) { _adPanel = FindAdPanel(); return; }
            var tab = AdTab();
            if (tab == null)
            {
                tab = new Autodesk.Windows.RibbonTab { Id = Tab, Title = Tab };
                ribbon.Tabs.Add(tab);
                Log.Write("Ribbon: Ook tab recreated");
            }
            if (!tab.Panels.Contains(_adPanel))
            {
                tab.Panels.Add(_adPanel);
                Log.Write("Ribbon: Steel Connections panel restored");
            }
            if (!tab.IsVisible) tab.IsVisible = true;
        }

        public static void AddEdit(RibbonPanel panel)
        {
            var s = new UI.Sketch().Rect(60, 40, 210, 140, UI.Sketch.Plate, true, 10).Dot(120, 110, 22, UI.Sketch.Bolt).Dot(210, 110, 22, UI.Sketch.Bolt);
            AddButton(panel, "OokSteelEdit", "Edit\nConnection", typeof(Ribbon).Assembly.Location, typeof(EditConnectionCommand).FullName, s,
                "Edit or delete an Ook steel connection: select any plate, bolt or weld of it.");
        }
    }
}
