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
    /// <summary>What a rebuild does with corrections made by hand: keep the parts as they stand, go back to the accepted ones, or drop them all.</summary>
    public enum HandMode { Keep, Accepted, Drop }

    /// <summary>Node types in the workflow (Pavel 2026-12-24): placing a type of the project, the question after a change, corrections made by hand.</summary>
    public static partial class Flow
    {
        const string ByHandText = "It was corrected by hand. Open it with Edit Node to change it.";
        internal static bool IsByHand(Document doc, ConnectionRecord r) => HandEdits.Accepted(r).Any || HandEdits.Pending(doc, r);

        /// <summary>Types of the nodes that these beams have at the column.</summary>
        static List<string> BuiltNames(Document doc, ElementId column, IEnumerable<ElementId> beams)
        {
            var set = new HashSet<ElementId>(beams);
            return NodeTypes.Nodes(doc).Where(n => n.Type != "" && n.Recs.Any(r => r.Members[0] == column && r.Members.Skip(1).Any(set.Contains))).Select(n => n.Type).Distinct().ToList();
        }

        /// <summary>Cards of the types that are already in the project. ctxOf: geometry of the members for the picture, by connection type or by the code of a common node.</summary>
        static List<ReadyCard> Cards(List<ReadyType> ready, Func<IConnectionType, string, object> ctxOf, int selected = 1, Func<IConnectionType, bool> mixed = null) => ready?.Select(r =>
        {
            var type = r.Type; var first = Registry.Types[type.Slots[0].Kind]; bool common = type.Slots.Count > 1;
            string kind = common ? Registry.Codes.FirstOrDefault(kv => kv.Value == type.Code).Key : null;
            Sketch Draw()
            {
                if (common && kind != null)
                    try { if (Registry.Card?.Invoke(kind, ctxOf(null, type.Code), false) is Sketch s) return s; } catch (Exception ex) { Log.Write("Card " + type.Name + ": " + ex.Message); }
                return Registry.Picture(first, common ? null : ctxOf(first, type.Code), mixed?.Invoke(first) == true);
            }
            var codes = type.Slots.Select(s => Registry.Code(s.Kind) ?? Lang.T(Registry.Types[s.Kind].Title)).ToList();
            return new ReadyCard
            {
                Tag = r, Name = type.Name, Sizes = r.Sizes, Title = common ? string.Join(" + ", codes) : Lang.T(first.Title), Why = r.Why, Note = r.Norms.Count == 0 ? null : string.Join("; ", r.Norms.Take(2).Select(x => Plain.Say(x).head)) + (r.Norms.Count > 2 ? " (+" + (r.Norms.Count - 2) + ")" : ""), ByHand = type.ByHand, Picture = Draw,
                Count = r.Count == 0 ? Lang.T("Not placed at the moment") : Lang.T("In the project") + ": " + r.Count, Places = selected > 1 ? Lang.T("Fits here") + ": " + r.Places.Count : null
            };
        }).ToList();

        /// <summary>Places a type of the project without the sizes window: every connection with the values of the type, then the corrections made by hand.
        /// A place where something fails stays as it was.</summary>
        static Result PlaceReady(Document doc, ReadyType ready, Highlight mark, List<IList<Element>> selected = null)
        {
            var type = ready.Type; if (!Obstacles.Ask(doc, ready.Places.SelectMany(p => p.members))) return Result.Cancelled;
            if (ready.Places.Count == 1 && type.Slots.Count == 1 && !type.ByHand)
            {
                var m = ready.Places[0].members[0]; if (NodeTypes.Trouble(doc, type.Slots[0], m, out var p) is string why) throw new OokException(why);
                var ct = Registry.Types[type.Slots[0].Kind]; return Finish(doc, Run(doc, ct, m, p, null, ct.Title), m, false, mark);
            }
            int done = 0; bool stopped = false; var failed = new List<string>(); var over = new List<string>();
            using (var progress = ready.Places.Count > 1 && !Quiet ? new ProgressWindow(ready.Places.Count, "Building connections") : null)
            using (var tg = new TransactionGroup(doc, "Ook: " + type.Name + (ready.Places.Count > 1 ? " ×" + ready.Places.Count : "")))
            {
                tg.Start(); Batch = true; BatchNotes.Clear();
                using (NodeTypes.Hold(doc))
                    try
                    {
                        for (int i = 0; i < ready.Places.Count; i++)
                        {
                            if (progress?.StopRequested == true) { stopped = true; break; }
                            progress?.Report(i, i + " / " + ready.Places.Count);
                            var place = ready.Places[i]; string where = Pairs.Where(place.members[0].Take(1).Concat(place.members.SelectMany(m => m.Skip(1))).ToList());
                            using (var one = new TransactionGroup(doc, "Ook: " + type.Name))
                            {
                                one.Start();
                                try
                                {
                                    var wrong = BuildReady(doc, type, place.rot, place.members); one.Assimilate(); done++;
                                    if (wrong.Count > 0) over.Add(where + ": " + Lang.T(string.Join("; ", wrong)));
                                }
                                catch (OokException ex) { one.RollBack(); failed.Add(where + ": " + Lang.T(ex.Message)); }
                                catch (Exception ex) { one.RollBack(); Log.Write(ex.ToString()); failed.Add(where + ": " + ex.Message); }
                            }
                        }
                    }
                    finally { Batch = false; }
                RefreshWelds(doc);
                if (done > 0) tg.Assimilate(); else tg.RollBack();
            }
            string head = type.Name + ": " + Lang.T("nodes placed") + " " + done + (ready.Places.Count > 1 ? " / " + ready.Places.Count : "");
            if (over.Count > 0) failed.Insert(0, Lang.T("Built, but the parts overlap (red status)") + ":\n" + string.Join("\n", over) + "\n");
            var taken = new HashSet<string>(ready.Places.SelectMany(p => p.members).SelectMany(m => m.Skip(1).Select(b => Pairs.Key(m[0].Id, b.Id))));
            var left = selected?.Where(m => !taken.Contains(Pairs.Key(m[0].Id, m[1].Id))).Select(Pairs.Where).ToList() ?? new List<string>();
            if (failed.Count == 0 && left.Count == 0 && !stopped && BatchNotes.Count == 0) { Log.Write(head); if (!Quiet) Msg.Toast(head + ". " + Lang.T("Undo: Ctrl+Z")); }
            else
            {
                if (left.Count > 0) failed.Add((failed.Count > 0 ? "\n" : "") + Lang.T("The type does not suit these beams") + ":\n" + string.Join("\n", left.Take(15)) + (left.Count > 15 ? "\n…" : ""));
                Report(head, stopped, failed);
            }
            return done > 0 ? Result.Succeeded : Result.Cancelled;
        }

        /// <summary>One node of a type at one place, inside an open group; returns the overlaps. Throws when it cannot be built as it is in the type.</summary>
        internal static List<string> BuildReady(Document doc, NodeType type, double rot, List<IList<Element>> places)
        {
            var node = Guid.NewGuid().ToString("N"); var wrong = new List<string>(); var recs = new List<ConnectionRecord>();
            for (int i = 0; i < type.Slots.Count; i++)
            {
                var s = type.Slots[i]; var m = places[i].Select(e => doc.GetElement(e.Id)).ToList();
                if (NodeTypes.Trouble(doc, s, m, out var p) is string why) throw new OokException(why);
                recs.Add(Run(doc, Registry.Types[s.Kind], m, NodeTypes.Join(p, node, i, type.Code), null, type.Name));
                wrong.AddRange(Neighbours.LastOverlaps);
            }
            for (int i = 0; i < recs.Count; i++) if (type.Slots[i].Hand.Any) Repeat(doc, recs[i], type.Slots[i].Hand.Rotated(rot));
            return wrong;
        }

        static void Repeat(Document doc, ConnectionRecord rec, HandEdits.Set set)
        {
            using (var t = new Transaction(doc, "Ook: corrections")) { Begin(t); HandEdits.Apply(doc, rec, set); Commit(t); }
        }

        /// <summary>A part made with Revit's own Copy was picked: it only looks like a connection.</summary>
        static void AboutCopy(Document doc, ConnectionRecord rec, ElementId picked)
        {
            // the copies of the same node beside the picked part, not those at other places
            XYZ At(ElementId id) => doc.GetElement(id)?.get_BoundingBox(null) is BoundingBoxXYZ b ? (b.Min + b.Max) / 2 : null;
            var node = NodeTypes.Of(doc, rec); var c = At(picked); var own = node.Recs.SelectMany(r => r.Parts).Select(At).Where(q => q != null).ToList();
            double reach = own.Count == 0 ? U.Ft(1000) : own.Max(a => own.Max(b => a.DistanceTo(b))) + U.Ft(50);
            var copies = node.Recs.SelectMany(r => r.Copies).Where(id => id == picked || c != null && At(id) is XYZ q && q.DistanceTo(c) <= reach).Distinct().ToList();
            var td = new TaskDialog("Ook")
            {
                MainInstruction = Lang.T("These parts are a copy made with Revit"),
                MainContent = Lang.T("They look like a connection, but the beams here are not cut for it and it cannot be edited.") + "\n\n" + Lang.T("To get the same node here: delete the copied parts, select the column and the beams, press Beam to Column and take the type under \"Already in the project\"") + (node.Type != "" ? ": " + node.Type : "") + ".",
                CommonButtons = TaskDialogCommonButtons.Close
            };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Delete the copied parts") + ": " + copies.Count);
            if (td.Show() != TaskDialogResult.CommandLink1) return;
            using (var t = new Transaction(doc, "Ook: delete copied parts")) { Begin(t); doc.Delete(copies.Where(id => doc.GetElement(id) != null).ToList()); Commit(t); }
        }

        /// <summary>After the sizes window: only this connection, or every node of its type. null: cancelled. whole: the type itself changes.</summary>
        static (List<ConnectionRecord> recs, bool whole)? AskScope(Document doc, Node node, ConnectionRecord rec)
        {
            string Beams(ConnectionRecord r) => string.Join("|", r.Members.Skip(1).Select(m => doc.GetElement(m) is Element e ? Ids.Value(e.GetTypeId()).ToString() : "deleted"));
            bool Same(ConnectionRecord r) => r.Kind == rec.Kind && Beams(r) == Beams(rec) && !IsByHand(doc, r) && NodeTypes.SameSizes(r, rec);
            int at = node.Recs.FindIndex(r => r.Id == rec.Id); if (at < 0) return (new List<ConnectionRecord> { rec }, false);
            var twins = Enumerable.Range(0, node.Recs.Count).Where(i => i != at && Same(node.Recs[i])).ToList();
            var others = NodeTypes.Nodes(doc).Where(n => n.Type == node.Type && n.Id != node.Id && n.Recs.Count == node.Recs.Count).ToList();
            if (others.Count == 0 && twins.Count == 0) return (new List<ConnectionRecord> { rec }, false);
            string time(int n) => "≈ " + (n * 2 < 60 ? n * 2 + " " + Lang.T("seconds") : Math.Ceiling(n * 2 / 60.0) + " " + Lang.T("minutes"));
            var td = new TaskDialog("Ook") { CommonButtons = TaskDialogCommonButtons.Cancel };
            string equal = Lang.T("Also the same connections at the other beams of the node") + ": " + twins.Count;
            if (others.Count > 0)
            {
                td.MainInstruction = Lang.T("What to change?");
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Change all") + " " + node.Type + " (" + (others.Count + 1) + ")", Lang.T("The type changes, all its nodes are rebuilt") + ", " + time(others.Count + 1));
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Only this one, as a new type") + " " + NodeTypes.NextName(doc, node.Recs.Count == 1 ? Registry.Code(rec.Kind) ?? "N" : rec.Params.S(NodeTypes.CodeKey, "N")), Lang.T("The other nodes stay as they are") + ": " + others.Count);
                if (twins.Count > 0) td.VerificationText = equal;
            }
            else
            {
                td.MainInstruction = Lang.T("What to change in the node") + " " + node.Type + "?";
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, equal);
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Only this connection"));
            }
            var a = td.Show(); bool first = a == TaskDialogResult.CommandLink1;
            if (!first && a != TaskDialogResult.CommandLink2) return null;
            bool both = others.Count > 0 ? twins.Count > 0 && td.WasVerificationChecked() : first, whole = first && others.Count > 0;
            var slots = new List<int> { at }; if (both) slots.AddRange(twins);
            var recs = slots.Select(i => node.Recs[i]).ToList();
            if (whole) recs.AddRange(others.SelectMany(n => slots.Select(i => n.Recs[i])).Where(r => r.Kind == rec.Kind));
            return (recs, whole);
        }

        /// <summary>The three ways to go on after corrections made by hand. Closed without an answer: everything stays, the question comes back with Edit Node.</summary>
        static Result AskByHand(Document doc, Node node, Highlight mark = null)
        {
            var pend = node.Recs.Where(r => HandEdits.Pending(doc, r)).ToList(); if (pend.Count == 0) return Result.Succeeded;
            string code = node.Recs.Count == 1 ? Registry.Code(node.Recs[0].Kind) ?? "N" : node.Recs[0].Params.S(NodeTypes.CodeKey, "N"), name = node.Type != "" ? node.Type : code;
            var others = node.Type == "" ? new List<Node>() : NodeTypes.Nodes(doc).Where(n => n.Type == node.Type && n.Id != node.Id).ToList();
            var td = new TaskDialog("Ook") { MainInstruction = Lang.T("Changed by hand") + ": " + name, CommonButtons = TaskDialogCommonButtons.Cancel,
                MainContent = HandEdits.Describe(pend.Select(r => HandEdits.Diff(doc, r))) + ".\n" + Lang.T("The plugin does not check sizes that were changed by hand: look at bolts, edges and welds yourself.") };
            if (others.Count > 0) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Apply to all the same") + " " + name + " (" + (others.Count + 1) + ")", Lang.T("The same corrections are made in the other nodes of this type."));
            else td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Keep the changes in the type") + " " + name, Lang.T("There are no other nodes of this type."));
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Save as a new type") + " " + NodeTypes.NextName(doc, code), Lang.T("Only this node has the changes. The type can be placed at other columns and beams of the same sections and angles."));
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, Lang.T("Put it back as it was"), Lang.T("The changes made by hand are removed."));
            var a = td.Show();
            if (a != TaskDialogResult.CommandLink1 && a != TaskDialogResult.CommandLink2 && a != TaskDialogResult.CommandLink3) return Result.Cancelled;
            mark?.Clear();
            Settled(doc, node, a == TaskDialogResult.CommandLink3 ? HandChoice.Back : a == TaskDialogResult.CommandLink2 ? HandChoice.New : HandChoice.All);
            return Result.Succeeded;
        }

        static void Settled(Document doc, Node node, HandChoice choice)
        {
            string msg; List<string> failed;
            try { (msg, failed) = SettleByHand(doc, node, choice); }
            catch (NothingLeftException) { AskLost(doc, node.Recs.Where(r => HandEdits.Pending(doc, r)).ToList()); return; }
            if (failed.Count > 0) Msg.Info(msg + "\n\n" + Lang.T("Left unchanged") + ":\n" + string.Join("\n", failed.Take(30))); else Msg.Toast(msg + ". " + Lang.T("Undo: Ctrl+Z"));
        }

        internal enum HandChoice { All, New, Back }

        /// <summary>No part is left after the changes made by hand: the members are still cut to length for the connection. Deletes it or builds it again.</summary>
        static void AskLost(Document doc, List<ConnectionRecord> recs)
        {
            var td = new TaskDialog("Ook") { MainInstruction = Lang.T("Nothing is left of this connection."), CommonButtons = TaskDialogCommonButtons.Cancel };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Delete the connection here"), Lang.T("The beam and the column get their length back. Other nodes of this type are not changed."));
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Put it back as it was"), Lang.T("The changes made by hand are removed."));
            var a = td.Show();
            if (a == TaskDialogResult.CommandLink1 || a == TaskDialogResult.CommandLink2) SettleLost(doc, recs, a == TaskDialogResult.CommandLink2);
        }

        /// <summary>Deletes connections that have lost their parts, or builds them again.</summary>
        internal static void SettleLost(Document doc, List<ConnectionRecord> recs, bool back)
        {
            recs = recs.Where(r => Registry.Types.ContainsKey(r.Kind)).ToList(); if (recs.Count == 0) return;
            using (var tg = new TransactionGroup(doc, back ? "Ook: connection put back" : "Ook: delete connection"))
            {
                tg.Start(); Batch = true; BatchNotes.Clear();
                try
                {
                    foreach (var r in recs)
                        if (back) Run(doc, Registry.Types[r.Kind], r.Members.Select(doc.GetElement).ToList(), new ParamSet(r.Params), r, Registry.Types[r.Kind].Title, HandMode.Accepted);
                        else Remove(doc, Registry.Types[r.Kind], r);
                }
                finally { Batch = false; }
                tg.Assimilate();
            }
            var notes = BatchNotes.Distinct().Select(n => Lang.T(n)).ToList(); BatchNotes.Clear(); if (Quiet) return;
            string msg = Lang.T(back ? "The connection is put back" : "The connection is deleted") + ". " + Lang.T("Undo: Ctrl+Z");
            if (notes.Count > 0) Msg.Info(msg + "\n\n" + string.Join("\n", notes)); else Msg.Toast(msg);
        }

        /// <summary>Does it, as one undo step.</summary>
        internal static (string msg, List<string> failed) SettleByHand(Document doc, Node node, HandChoice choice)
        {
            var pend = node.Recs.Where(r => HandEdits.Pending(doc, r)).ToList(); var failed = new List<string>(); int done = 1; bool stopped = false;
            var follow = choice == HandChoice.All && node.Type != "" ? NodeTypes.Nodes(doc).Where(n => n.Type == node.Type && n.Id != node.Id).ToList() : new List<Node>();
            using (var progress = follow.Count > 0 && !Quiet ? new ProgressWindow(follow.Count + 1, "Rebuilding connections") : null)
            using (var tg = new TransactionGroup(doc, "Ook: corrections " + node.Type))
            {
                tg.Start(); Batch = true; BatchNotes.Clear();
                try
                {
                    using (NodeTypes.Hold(doc, choice == HandChoice.All && node.Type != "" ? node.Type : null, choice == HandChoice.New))
                        if (choice == HandChoice.Back)
                            foreach (var r in pend) Run(doc, Registry.Types[r.Kind], r.Members.Select(doc.GetElement).ToList(), new ParamSet(r.Params), r, Registry.Types[r.Kind].Title, HandMode.Accepted);
                        else
                        {
                            using (var t = new Transaction(doc, "Ook: corrections")) { Begin(t); foreach (var r in pend) { HandEdits.DropLoose(doc, r); HandEdits.Accept(doc, r); } Commit(t); }
                            foreach (var r in pend) NodeTypes.Touch(doc, r);
                            foreach (var o in follow)
                                {
                                    if (progress?.StopRequested == true) { stopped = true; break; }
                                    progress?.Report(done + failed.Count, done + failed.Count + " / " + (follow.Count + 1));
                                    using (var one = new TransactionGroup(doc, "Ook: corrections"))
                                    {
                                        one.Start();
                                        try
                                        {
                                            foreach (var r in pend)
                                            {
                                                int at = node.Recs.IndexOf(r); var to = at < o.Recs.Count && o.Recs[at].Kind == r.Kind ? o.Recs[at] : throw new OokException("The connection here is made of other parts, the corrections made by hand do not fit it.");
                                                if (HandEdits.Pending(doc, to)) throw new OokException("This node has its own changes made by hand.");
                                                var members = to.Members.Select(doc.GetElement).ToList(); if (members.Any(m => m == null)) throw new OokException("A member of this connection was deleted.");
                                                if (HandEdits.Accepted(to).Any) to = Run(doc, Registry.Types[to.Kind], members, new ParamSet(to.Params), to, Registry.Types[to.Kind].Title, HandMode.Drop);
                                                Repeat(doc, to, HandEdits.Accepted(r).Rotated(o.Rot - node.Rot)); NodeTypes.Touch(doc, to);
                                            }
                                            one.Assimilate(); done++;
                                        }
                                        catch (Exception ex)
                                        {
                                            if (!(ex is OokException)) Log.Write(ex.ToString());
                                            one.RollBack(); failed.Add(string.Join(" / ", o.Recs[0].Members.Select(Ids.Value)) + ": " + Lang.T(ex.Message));
                                        }
                                    }
                                }
                        }
                }
                finally { Batch = false; }
                RefreshWelds(doc); tg.Assimilate();
            }
            failed.AddRange(BatchNotes.Distinct().Select(n => Lang.T(n))); BatchNotes.Clear(); if (stopped) failed.Insert(0, Lang.T("Stopped by the user, the rest is unchanged."));
            string name = NodeTypes.Nodes(doc).FirstOrDefault(n => n.Id == node.Id)?.Type ?? "";
            string msg = choice == HandChoice.Back ? name + ": " + Lang.T("the changes made by hand are removed") : Lang.T("Node type") + " " + name + ": " + Lang.T("nodes with these changes") + " " + done;
            Log.Write(msg + (failed.Count > 0 ? "; " + string.Join("; ", failed) : "")); return (msg, failed);
        }

        /// <summary>A button of the panel "changed by hand": the choice holds for every node with changes that were not settled yet.</summary>
        internal static Result FinishByHand(UIApplication ui, IEnumerable<string> connections, HandChoice choice)
        {
            var uidoc = ui.ActiveUIDocument; if (uidoc == null) return Result.Cancelled; var doc = uidoc.Document; var seen = new HashSet<string>();
            var mark = new Highlight(uidoc);
            try
            {
                // connections without any part first: only "delete" and "put back" are offered for them
                var wanted = connections.ToList(); var lost = ConnectionStore.Lost(doc).Where(r => wanted.Contains(r.Id)).ToList();
                if (lost.Count > 0) { SettleLost(doc, lost, choice == HandChoice.Back); return Result.Succeeded; }
                foreach (var id in wanted)
                {
                    if (!(ConnectionStore.Load(doc, id) is ConnectionRecord rec)) continue;
                    var node = NodeTypes.Of(doc, rec); if (!seen.Add(node.Id == "" ? id : node.Id) || !node.Recs.Any(r => HandEdits.Pending(doc, r))) continue;
                    if (node.Recs.SelectMany(r => r.Members).Any(m => doc.GetElement(m) == null)) continue;
                    Settled(doc, node, choice);
                }
                return Result.Succeeded;
            }
            catch (OokException ex) { Msg.Info(Lang.T(ex.Message)); return Result.Cancelled; }
            finally { mark.Dispose(); }
        }

        /// <summary>Ribbon button "Select Node": all parts of the node, by any one of them.</summary>
        public static Result SelectNode(UIApplication ui)
        {
            var uidoc = ui.ActiveUIDocument; var doc = uidoc.Document;
            try
            {
                var picked = PickConnection(uidoc); if (picked == null) return Result.Cancelled;
                var node = NodeTypes.Of(doc, picked); var ids = node.Recs.SelectMany(r => r.Parts.Where(id => !r.Members.Contains(id))).Where(id => doc.GetElement(id) != null).Distinct().ToList();
                uidoc.Selection.SetElementIds(ids);
                int same = node.Type == "" ? 0 : NodeTypes.Nodes(doc).Count(n => n.Type == node.Type);
                Msg.Toast((node.Type != "" ? node.Type : Registry.Code(node.Recs[0].Kind) ?? "") + ": " + Lang.T("parts selected") + " " + ids.Count + (same > 0 ? ". " + Lang.T("Nodes of this type in the project") + ": " + same : ""));
                return Result.Succeeded;
            }
            catch (Autodesk.Revit.Exceptions.OperationCanceledException) { return Result.Cancelled; }
            catch (OokException ex) { Msg.Info(Lang.T(ex.Message)); return Result.Cancelled; }
        }
    }
}
