using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;

namespace Ook.Steel.Core
{
    /// <summary>Connection Manager: templates and their connections in the model. Edit a template (all its connections are
    /// rebuilt), replace connections with another subtype or template, detach, rename, delete, export and import.</summary>
    public static class Manager
    {
        public static Result Run(UIApplication ui)
        {
            var uidoc = ui.ActiveUIDocument; var doc = uidoc.Document;
            try
            {
                Adopt.All(doc); var sel = new HashSet<string>();
                foreach (var id in uidoc.Selection.GetElementIds())
                {
                    var e = doc.GetElement(id);
                    var c = ConnectionStore.IdOf(e);
                    if (c != null) sel.Add(c);
                    else if (e != null) foreach (var x in ConnectionStore.ConnectionsOfMember(doc, e.Id)) sel.Add(x);
                }
                ManagerWindow w = null;
                var all = ConnectionStore.All(doc);
                w = new ManagerWindow(() => Load(doc), () => sel.Count, all.Count, Status.Shown(doc, Views.Open(doc), all), (a, row, only) => Act(uidoc, w, a, row, only ? sel : null), () => Schedules.Offers(doc));
                _renew = null; w.ShowDialog();
                return _renew != null ? Flow.RenewType(doc, _renew) : Result.Succeeded;
            }
            catch (OokException ex) { Msg.Info(Lang.T(ex.Message)); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); Msg.Error(Lang.T("Error") + ": " + Lang.T(ex.Message)); return Result.Failed; }
        }

        static string _renew;
        static string TypeTitle(string kind) =>
            (Registry.Code(kind) is string c ? c + " · " : "") + (Registry.Types.TryGetValue(kind, out var t) ? Lang.T(t.Title) : kind);

        static bool IsOrphan(Document doc, ConnectionRecord r) => r.Members.Any(m => doc.GetElement(m) == null);

        internal static List<MgrGroup> Load(Document doc)
        {
            var recs = ConnectionStore.All(doc);
            var tpls = Templates.All(doc);
            var order = Registry.Types.Keys.ToList();
            var kinds = recs.Select(r => r.Kind).Concat(tpls.Select(t => t.Kind)).Distinct()
                .OrderBy(k => order.IndexOf(k) < 0 ? int.MaxValue : order.IndexOf(k)).ToList();
            var res = new List<MgrGroup>();
            var live = recs.Where(r => !IsOrphan(doc, r)).ToList();
            var types = NodeTypes.All(doc);
            if (types.Count > 0)
            {
                // whole nodes first: K2-1 (10)
                var nodes = NodeTypes.Nodes(doc); var g = new MgrGroup { Title = Lang.T("Node types") };
                foreach (var t in types) g.Rows.Add(new MgrRow { NodeType = t.Name, Label = t.Name + (t.ByHand ? " · " + Lang.T("Corrected by hand") : ""), Count = nodes.Count(n => n.Type == t.Name) });
                res.Add(g);
            }
            foreach (var k in kinds)
            {
                var g = new MgrGroup { Title = TypeTitle(k) };
                var mine = live.Where(r => r.Kind == k).ToList();
                var names = new HashSet<string>(tpls.Where(t => t.Kind == k).Select(t => t.Name));
                foreach (var t in tpls.Where(t => t.Kind == k))
                    g.Rows.Add(new MgrRow { Kind = k, Template = t.Name, Label = t.Name, Count = mine.Count(r => r.Params.S(Templates.Key) == t.Name) });
                int none = mine.Count(r => !names.Contains(r.Params.S(Templates.Key)));
                if (none > 0) g.Rows.Add(new MgrRow { Kind = k, Label = Lang.T("(no template)"), Count = none });
                if (g.Rows.Count > 0) res.Add(g);
            }
            int orph = recs.Count(r => IsOrphan(doc, r));
            if (orph > 0)
            {
                var g = new MgrGroup { Title = Lang.T("Connections with a deleted member") };
                g.Rows.Add(new MgrRow { Orphans = true, Label = Lang.T("Beam or column deleted"), Count = orph });
                res.Add(g);
            }
            return res;
        }

        /// <summary>Connections of a tree line (optionally only those selected in the model).</summary>
        static List<ConnectionRecord> Records(Document doc, MgrRow row, HashSet<string> only)
        {
            var recs = ConnectionStore.All(doc).Where(r => only == null || only.Contains(r.Id));
            if (row.NodeType != null) return recs.Where(r => r.Params.S(NodeTypes.TypeKey) == row.NodeType).ToList();
            if (row.Orphans) return recs.Where(r => IsOrphan(doc, r)).ToList();
            var names = new HashSet<string>(Templates.Of(doc, row.Kind).Select(t => t.Name));
            return recs.Where(r => r.Kind == row.Kind && !IsOrphan(doc, r) &&
                (row.IsTemplate ? r.Params.S(Templates.Key) == row.Template : !names.Contains(r.Params.S(Templates.Key)))).ToList();
        }

        static bool Act(Autodesk.Revit.UI.UIDocument uidoc, ManagerWindow w, string a, MgrRow row, HashSet<string> only)
        {
            var doc = uidoc.Document;
            if (a.StartsWith("schedule:", StringComparison.Ordinal)) { Schedules.Make(uidoc, a.Substring(9), w); return false; }
            if (a.StartsWith("dims:", StringComparison.Ordinal)) { NodeViews.SetDimensions(doc, a.Substring(5), w); return true; }
            switch (a)
            {
                case "check": Status.Command(uidoc); return true;
                case "uncheck": Status.Clear(doc); return true;
                case "export": Export(doc, w); return false;
                case "import": Import(doc, w); return false;
                case "catalog":
                {
                    var all = ConnectionStore.All(doc).Where(r => !IsOrphan(doc, r)).ToList();
                    var cw = new CatalogWindow(w, all.GroupBy(r => r.Kind).ToDictionary(x => x.Key, x => x.Count()));
                    if (cw.ShowDialog() != true || cw.SelectKind == null) return false;
                    uidoc.Selection.SetElementIds(all.Where(r => r.Kind == cw.SelectKind).SelectMany(r => r.Parts).Where(id => doc.GetElement(id) != null).Distinct().ToList());
                    return true;
                }
            }
            if (a == "remove") { RemoveMany(doc, w, row, only); return false; }
            if (row == null) return false;
            var recs = Records(doc, row, only);
            var tpl = row.IsTemplate ? Templates.Find(doc, row.Kind, row.Template) : null;
            switch (a)
            {
                case "select":
                    uidoc.Selection.SetElementIds(recs.SelectMany(r => r.Parts).Where(id => doc.GetElement(id) != null).Distinct().ToList());
                    return true;
                case "edit": return EditTemplate(doc, tpl);
                case "make": MakeTemplate(doc, w, row, recs); return false;
                case "replace" when row.NodeType != null: _renew = row.NodeType; return true;   // after this window is closed: the windows of the new node follow
                case "replace": return Replace(doc, w, row, recs);
                case "detach":
                    if (recs.Count == 0) return false;
                    using (var t = new Transaction(doc, "Ook: detach from template"))
                    {
                        t.Start();
                        foreach (var r in recs) { r.Params.Remove(Templates.Key); ConnectionStore.UpdateParams(doc, r); }
                        t.Commit();
                    }
                    return false;
                case "rename" when row.NodeType != null:
                {
                    var to = Prompt.Ask(w, Lang.T("Rename node type…"), Lang.T("Name of the node type"), row.NodeType)?.Trim();
                    if (string.IsNullOrEmpty(to) || to == row.NodeType) return false;
                    NodeTypes.Rename(doc, row.NodeType, to); row.NodeType = to; return false;
                }
                case "delete" when row.NodeType != null: NodeTypes.Delete(doc, row.NodeType); return false;
                case "rename":
                {
                    var name = Prompt.Ask(w, Lang.T("Rename template…"), Lang.T("Template name"), tpl.Name)?.Trim();
                    if (string.IsNullOrEmpty(name) || name == tpl.Name) return false;
                    if (Templates.Find(doc, tpl.Kind, name) != null) throw new OokException("A template with this name exists.");
                    var all = ConnectionStore.All(doc).Where(r => r.Kind == tpl.Kind && r.Params.S(Templates.Key) == tpl.Name).ToList();
                    using (var t = new Transaction(doc, "Ook: rename template"))
                    {
                        t.Start();
                        var old = tpl.StorageId;
                        tpl.Name = name; tpl.StorageId = ElementId.InvalidElementId;
                        Templates.Save(doc, tpl);
                        doc.Delete(old);
                        foreach (var r in all) { r.Params[Templates.Key] = name; ConnectionStore.UpdateParams(doc, r); }
                        t.Commit();
                    }
                    row.Template = name;
                    return false;
                }
                case "delete":
                    if (ConnectionStore.All(doc).Any(r => r.Kind == tpl.Kind && r.Params.S(Templates.Key) == tpl.Name))
                        throw new OokException("The template is used by connections. Replace or detach them first.");
                    using (var t = new Transaction(doc, "Ook: delete template")) { t.Start(); Templates.Delete(doc, tpl); t.Commit(); }
                    return false;
            }
            return false;
        }

        /// <summary>Deletes the connections of a tree line, or (no line picked) all that are selected in the model: plates, bolts and welds go, the beams
        /// and columns come back to their state before them. One undo step; a connection that Revit refuses to delete stays and is listed.</summary>
        static void RemoveMany(Document doc, ManagerWindow w, MgrRow row, HashSet<string> only)
        {
            if (row == null && only == null) return;
            var recs = row != null ? Records(doc, row, only) : ConnectionStore.All(doc).Where(r => only.Contains(r.Id)).ToList();
            if (recs.Count == 0) throw new OokException("None of the selected connections is in this line.");
            var td = new TaskDialog("Ook")
            {
                MainInstruction = Lang.T("Delete connections") + ": " + recs.Count,
                MainContent = Lang.T("Their plates, bolts and welds are deleted. Beams and columns stay and get back the shape they had before. Undo: Ctrl+Z"),
                CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No, DefaultButton = TaskDialogResult.No
            };
            if (td.Show() != TaskDialogResult.Yes) return;
            var (done, failed) = RemoveRecords(doc, recs);
            only?.ExceptWith(done);
            if (failed.Count > 0) Msg.Info(Lang.T("Deleted") + ": " + done.Count + " / " + recs.Count + "\n\n" + string.Join("\n", failed.Distinct().Take(30)), null, w);
        }

        /// <summary>Deletes connections without a question; the ids that are gone, and why the others stay.</summary>
        internal static (List<string> done, List<string> failed) RemoveRecords(Document doc, List<ConnectionRecord> recs)
        {
            var done = new List<string>(); var failed = new List<string>();
            using (var tg = new TransactionGroup(doc, "Ook: delete connections"))
            {
                tg.Start();
                using (NodeTypes.Hold(doc, fresh: true))
                {
                foreach (var r in recs)
                {
                    bool orphan = IsOrphan(doc, r); string where = orphan ? r.Kind : Pairs.Where(r.Members.Select(doc.GetElement).ToList());
                    try
                    {
                        using (var t = new Transaction(doc, "Ook: delete connection"))
                        {
                            Flow.Begin(t);
                            try { if (Registry.Types.TryGetValue(r.Kind, out var ty)) ty.Restore(doc, r); }
                            catch (Exception ex) when (orphan) { Log.Write("Restore: " + ex.Message); }   // a deleted member cannot come back
                            Flow.DeleteParts(doc, r);
                            Flow.Commit(t);
                        }
                        done.Add(r.Id); NodeTypes.Touch(doc, r);
                    }
                    catch (Exception ex) { Log.Write("Delete " + r.Id + ": " + ex); failed.Add(where + ": " + Lang.T(ex.Message)); }
                }
                failed.AddRange(Neighbours.Refresh(doc).Select(x => Lang.T(x)));   // neighbours that used their stiffeners get their own
                }
                Flow.RefreshWelds(doc);
                Flow.Warnings.Clear();
                tg.Assimilate();
            }
            Log.Write($"Deleted {done.Count} / {recs.Count} connections" + (failed.Count > 0 ? ": " + string.Join("; ", failed) : ""));
            return (done, failed);
        }

        /// <summary>A template from the sizes of a connection (Pavel 2026-12-24: templates only here). Sizes that are what the plugin would choose follow the
        /// members, the others are fixed. The connections with the same sizes belong to it from now on.</summary>
        static void MakeTemplate(Document doc, ManagerWindow w, MgrRow row, List<ConnectionRecord> recs)
        {
            if (recs.Count == 0 || !Registry.Types.TryGetValue(row.Kind, out var type)) return;
            var first = recs[0]; var ctx = type.Analyze(doc, first.Members.Select(doc.GetElement).ToList()); var def = AutoSize.Defaults(type, doc, ctx);
            var name = Prompt.Ask(w, Lang.T("Make a template…"), Lang.T("Template name"), Templates.NextName(doc, row.Kind, (Registry.Code(row.Kind) ?? "") + "-T", ""))?.Trim();
            if (string.IsNullOrEmpty(name)) return;
            if (Templates.Find(doc, row.Kind, name) != null || NodeTypes.Find(doc, name) != null) throw new OokException("A template with this name exists.");
            var t = new ConnTemplate { Kind = row.Kind, Name = name, Values = new ParamSet(), Auto = new HashSet<string>() };
            foreach (var f in type.Fields(doc, ctx).Where(f => f.Kind != FieldKind.Info))
            {
                string v = first.Params.S(f.Key, def.S(f.Key)); t.Values[f.Key] = v;
                if (f.Kind == FieldKind.Number && (f.Inner != null || ParamWindow.SameShown(v, def.S(f.Key)))) t.Auto.Add(f.Key);
            }
            using (var tr = new Transaction(doc, "Ook: template " + name))
            {
                tr.Start(); Templates.Save(doc, t);
                foreach (var r in recs.Where(r => r == first || NodeTypes.SameSizes(first, r))) { r.Params[Templates.Key] = name; ConnectionStore.UpdateParams(doc, r); }
                tr.Commit();
            }
        }

        /// <summary>Opens the template in the dimensions window (checks shown on its first connection), then rebuilds all its connections.</summary>
        static bool EditTemplate(Document doc, ConnTemplate t)
        {
            if (t == null || !Registry.Types.TryGetValue(t.Kind, out var type)) return false;
            var first = ConnectionStore.All(doc).FirstOrDefault(r => r.Kind == t.Kind && r.Params.S(Templates.Key) == t.Name && !IsOrphan(doc, r));
            if (first == null) throw new OokException("No connection uses this template yet. Give it to connections with Replace with…");
            var ctx = type.Analyze(doc, first.Members.Select(doc.GetElement).ToList());
            int n = ConnectionStore.All(doc).Count(r => r.Kind == t.Kind && r.Params.S(Templates.Key) == t.Name);
            ParamSet auto = null;
            var host = new TemplateHost { Kind = t.Kind, Code = Registry.Code(t.Kind), List = new List<ConnTemplate> { t }, Defaults = () => new ParamSet(auto ?? (auto = AutoSize.Defaults(type, doc, ctx))) };
            var pw = new ParamWindow(type, type.Fields(doc, ctx), AutoSize.Resolve(t, type, doc, ctx), v => type.Evaluate(ctx, v), false, host, 0,
                Lang.T("Checks are shown for one of its connections. After saving, all its connections are rebuilt") + ": " + n, ctx: ctx);
            if (pw.ShowDialog() != true || pw.Result != ParamResult.Ok) return false;
            t.Values = pw.TemplateValues(); t.Auto = pw.AutoKeys;
            using (var tg = new TransactionGroup(doc, "Ook: template " + t.Name))
            {
                tg.Start();
                using (var tr = new Transaction(doc, "Ook: template " + t.Name)) { tr.Start(); Templates.Save(doc, t); tr.Commit(); }
                Flow.RebuildTemplate(doc, t, null);
                tg.Assimilate();
            }
            return false;
        }

        /// <summary>Replaces connections with another subtype or template of the same category, on the same members.
        /// A place where the new one does not fit or its checks fail keeps its old connection.</summary>
        static bool Replace(Document doc, ManagerWindow w, MgrRow row, List<ConnectionRecord> recs)
        {
            string cat = row.Kind.Split('.')[0] + ".";
            var targets = new List<(IConnectionType type, ConnTemplate tpl)>();
            foreach (var ty in Registry.Types.Values.Where(x => x.Kind.StartsWith(cat, StringComparison.Ordinal)))
            {
                targets.Add((ty, null));
                foreach (var t in Templates.Of(doc, ty.Kind)) targets.Add((ty, t));
            }
            targets.RemoveAll(x => x.type.Kind == row.Kind && x.tpl?.Name == row.Template);
            var labels = targets.Select(x => TypeTitle(x.type.Kind) + "  —  " + (x.tpl == null ? Lang.T("(no template)") : x.tpl.Name)).ToList();
            int i = Pick.One(w, Lang.T("Replace with…"), Lang.T("Connections to replace") + ": " + recs.Count + "\n" + Lang.T("Replace them with:"), labels);
            if (i < 0) return false;
            var (type, tpl) = targets[i];
            int hand = recs.Count(r => Flow.IsByHand(doc, r));
            if (hand > 0)
            {
                var td = new TaskDialog("Ook") { MainInstruction = Lang.T("Corrected by hand") + ": " + hand, MainContent = Lang.T("Their corrections are lost when they are replaced. Go on?"), CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No, DefaultButton = TaskDialogResult.No };
                if (td.Show() != TaskDialogResult.Yes) return false;
            }

            var (done, skipped, stopped) = ReplaceRecords(doc, recs, type, tpl);
            var msg = Lang.T("Replaced") + ": " + done + " / " + recs.Count + "  →  " + labels[i] + (stopped ? "\n" + Lang.T("Stopped by the user, the rest is unchanged.") : "");
            if (skipped.Count > 0) msg += "\n\n" + Lang.T("Left unchanged") + ":\n" + string.Join("\n", skipped.Take(30));
            var notes = Flow.BatchNotes.Distinct().Take(15).ToList(); Flow.BatchNotes.Clear();
            if (notes.Count > 0) msg += "\n\n" + Lang.T("Notes") + ":\n" + Lang.T(string.Join("\n", notes));
            Log.Write(msg);
            Msg.Info(msg);
            return false;
        }

        /// <summary>Replaces each connection in its own undo step inside one group; the old one stays where the new one fails.
        /// tpl without a name = plain values (fixed + Auto) that do not belong to a template.</summary>
        public static (int done, List<string> skipped, bool stopped) ReplaceRecords(Document doc, List<ConnectionRecord> recs, IConnectionType type, ConnTemplate tpl, bool force = false)
        {
            int done = 0, step = 0; bool stopped = false; var skipped = new List<string>();
            using (var progress = recs.Count > 1 && !Flow.Quiet ? new ProgressWindow(recs.Count, "Replacing connections") : null)
            using (var tg = new TransactionGroup(doc, "Ook: replace connections"))
            {
                tg.Start();
                Flow.Batch = true; Flow.BatchNotes.Clear();
                using (NodeTypes.Hold(doc))
                try
                {
                    foreach (var r in recs)
                    {
                        if (progress?.StopRequested == true) { stopped = true; break; }
                        progress?.Report(step, step + " / " + recs.Count); step++;
                        var members = r.Members.Select(doc.GetElement).ToList();
                        if (members.Any(m => m == null)) { skipped.Add(string.Join(" / ", r.Members.Select(Ids.Value)) + ": " + Lang.T("A member of this connection was deleted.")); continue; }
                        string where = Pairs.Where(members);
                        if (!Registry.Types.TryGetValue(r.Kind, out var oldType)) { skipped.Add(where + ": " + r.Kind); continue; }
                        using (var one = new TransactionGroup(doc, "Ook: replace"))
                        {
                            one.Start();
                            try
                            {
                                using (var t = new Transaction(doc, "Ook: remove old connection"))
                                { Flow.Begin(t); oldType.Restore(doc, r.Copy()); Flow.DeleteParts(doc, r); Flow.Commit(t); }
                                if (members.Count > 2 && !(type is IAllMembers)) throw new OokException("The connection joins several beams, this subtype joins only one.");
                                var ctx = Flow.AnalyzeBeside(doc, type, members, r.Id);
                                var p = tpl != null ? AutoSize.Resolve(tpl, type, doc, ctx) : AutoSize.Defaults(type, doc, ctx);
                                if (force) p.Set(Check.ForceKey, true);
                                var err = Check.Blocking(type.Evaluate(ctx, p), p);
                                if (err != null) throw new OokException(err.Text);
                                if (string.IsNullOrEmpty(p.S(Templates.Key))) p.Remove(Templates.Key);
                                NodeTypes.Carry(r.Params, p);   // it stays a part of its node
                                var now = Flow.Run(doc, type, members, p, null, type.Title);
                                if (NodeViews.HasViews(doc, r.Id))
                                {
                                    // the views made for the old connection now belong to the new one
                                    using (var t = new Transaction(doc, "Ook: node views")) { t.Start(); NodeViews.Handover(doc, r.Id, now.Id); t.Commit(); }
                                    if (!Flow.Quiet) NodeViews.RefreshWelds(doc, now.Id);
                                }
                                one.Assimilate(); done++;
                            }
                            catch (OokException ex) { one.RollBack(); skipped.Add(where + ": " + Lang.T(ex.Message)); }
                            catch (Exception ex) { one.RollBack(); Log.Write(ex.ToString()); skipped.Add(where + ": " + ex.Message); }
                        }
                    }
                }
                finally { Flow.Batch = false; }
                Neighbours.Refresh(doc); // stiffeners of the replaced connections used by others
                WeldSymbols.Refresh(doc, Views.Open(doc));
                tg.Assimilate();
            }
            return (done, skipped, stopped);
        }

        // ---- export / import: a plain text file, one block per template ----
        const string FileHead = "#OokSteelTemplates 1";

        public static string Serialize(IEnumerable<ConnTemplate> list)
        {
            var sb = new StringBuilder(FileHead + "\n");
            foreach (var t in list)
            {
                sb.Append("@template\n").Append("kind=").Append(t.Kind).Append('\n').Append("name=").Append(t.Name).Append('\n')
                  .Append("auto=").Append(string.Join(";", t.Auto)).Append('\n');
                var v = new ParamSet(t.Values); v.Remove(Templates.Key);
                foreach (var kv in v) sb.Append("v.").Append(kv.Key).Append('=').Append((kv.Value ?? "").Replace("\n", " ")).Append('\n');
                sb.Append("@end\n");
            }
            return sb.ToString();
        }

        public static List<ConnTemplate> Parse(string text)
        {
            var res = new List<ConnTemplate>(); ConnTemplate cur = null;
            var lines = (text ?? "").Replace("\r", "").Split('\n');
            if (lines.Length == 0 || lines[0].Trim() != FileHead) throw new OokException("This is not an Ook template file.");
            foreach (var line in lines.Skip(1))
            {
                if (line == "@template") { cur = new ConnTemplate(); continue; }
                if (line == "@end") { if (cur?.Kind != null && !string.IsNullOrEmpty(cur.Name)) res.Add(cur); cur = null; continue; }
                if (cur == null) continue;
                int i = line.IndexOf('='); if (i <= 0) continue;
                string k = line.Substring(0, i), val = line.Substring(i + 1);
                if (k == "kind") cur.Kind = val;
                else if (k == "name") cur.Name = val;
                else if (k == "auto") cur.Auto = new HashSet<string>(val.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                else if (k.StartsWith("v.", StringComparison.Ordinal)) cur.Values[k.Substring(2)] = val;
            }
            return res;
        }

        static void Export(Document doc, System.Windows.Window owner)
        {
            var list = Templates.All(doc);
            if (list.Count == 0) throw new OokException("There are no templates in this model yet. To make one, select a line with connections and press Make a template…");
            var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Ook templates (*.ooktpl)|*.ooktpl", FileName = "Ook templates.ooktpl" };
            if (dlg.ShowDialog(owner) != true) return;
            File.WriteAllText(dlg.FileName, Serialize(list), new UTF8Encoding(false));
            Msg.Info(Lang.T("Templates exported") + ": " + list.Count + "\n" + dlg.FileName);
        }

        static void Import(Document doc, System.Windows.Window owner)
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Ook templates (*.ooktpl)|*.ooktpl" };
            if (dlg.ShowDialog(owner) != true) return;
            var list = Parse(File.ReadAllText(dlg.FileName, Encoding.UTF8)).Where(t => Registry.Types.ContainsKey(t.Kind)).ToList();
            if (list.Count == 0) throw new OokException("The file has no templates for the installed plugins.");
            var clash = list.Where(t => Templates.Find(doc, t.Kind, t.Name) != null).ToList();
            bool replace = false;
            if (clash.Count > 0)
            {
                var td = new TaskDialog("Ook")
                {
                    MainInstruction = Lang.T("Templates with these names already exist") + ": " + clash.Count,
                    MainContent = string.Join(", ", clash.Select(t => t.Name).Take(20)),
                    CommonButtons = TaskDialogCommonButtons.Cancel
                };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Replace them"), Lang.T("Their connections keep their geometry until you edit the template."));
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Keep the ones in the model"));
                var ans = td.Show();
                if (ans == TaskDialogResult.CommandLink1) replace = true;
                else if (ans != TaskDialogResult.CommandLink2) return;
            }
            int n = 0;
            using (var t = new Transaction(doc, "Ook: import templates"))
            {
                t.Start();
                foreach (var tp in list)
                {
                    if (!replace && clash.Contains(tp)) continue;
                    Templates.Save(doc, tp); n++;
                }
                t.Commit();
            }
            Msg.Info(Lang.T("Templates imported") + ": " + n);
        }
    }
}
