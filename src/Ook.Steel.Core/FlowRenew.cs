using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;

namespace Ook.Steel.Core
{
    /// <summary>A node as a whole (Pavel 2026-12-25): the old connections are taken away, the types are offered as at an empty place, and Cancel brings
    /// everything back. Used to replace a node, to add beams at a place that has one, and by the Node Manager.</summary>
    public static partial class Flow
    {
        /// <summary>Beams whose ends lie closer than this along the column belong to one node, mm.</summary>
        const double NodeReach = 800;

        /// <summary>Height along the column at which a beam comes nearest to its axis, mm. NaN: a member without a straight axis.</summary>
        static double LevelAt(Element column, Element beam)
        {
            try
            {
                var a = Section.AxisOf(column, out var o, out _); var b = Section.AxisOf(beam, out var q, out var curve); double len = curve.Length;
                XYZ Flat(XYZ v) => v - a * v.DotProduct(a);
                var w = Flat(q - o); var d = Flat(b); double dd = d.DotProduct(d), s = dd < 1e-9 ? 0 : Math.Max(0, Math.Min(len, -w.DotProduct(d) / dd));
                return U.Mm((q + b * s - o).DotProduct(a));
            }
            catch (Exception) { return double.NaN; }
        }

        /// <summary>The connections that these beams meet at the column: theirs and those of the beams at the same height, whole nodes.</summary>
        static List<ConnectionRecord> AtPlace(Document doc, Element column, IEnumerable<Element> beams)
        {
            var zs = beams.Select(b => LevelAt(column, b)).ToList();
            bool Here(ElementId id) => doc.GetElement(id) is Element b && LevelAt(column, b) is var z && zs.Any(x => Math.Abs(x - z) <= NodeReach);
            var all = ConnectionStore.All(doc).Where(r => r.Members.Count > 1 && r.Members[0] == column.Id && Registry.Types.ContainsKey(r.Kind)).ToList();
            var here = all.Where(r => r.Members.Skip(1).Any(Here)).ToList();
            var nodes = new HashSet<string>(here.Select(r => r.Params.S(NodeTypes.NodeKey) ?? "").Where(n => n != ""));
            return all.Where(r => here.Contains(r) || nodes.Contains(r.Params.S(NodeTypes.NodeKey) ?? "")).ToList();
        }

        static string NamesOf(IEnumerable<ConnectionRecord> recs) => string.Join(", ", recs.Select(r => r.Params.S(NodeTypes.TypeKey) is string t && t != "" ? t : Registry.Code(r.Kind) ?? r.Kind).Distinct());

        static List<IList<Element>> PairsOf(Document doc, IEnumerable<ConnectionRecord> recs, IEnumerable<IList<Element>> more = null)
        {
            var sets = recs.SelectMany(r => r.Members.Skip(1).Select(b => (IList<Element>)new List<Element> { doc.GetElement(r.Members[0]), doc.GetElement(b) })).Where(m => m.All(e => e != null)).ToList();
            foreach (var m in more ?? Enumerable.Empty<IList<Element>>()) sets.Add(new List<Element> { m[0], m[1] });
            return sets.GroupBy(m => Pairs.Key(m[0].Id, m[1].Id)).Select(g => g.First()).ToList();
        }

        /// <summary>Beams were added at a place that has a node: rebuild it as a whole, keep its types and fit them, or build beside it. null: go on beside it.</summary>
        static Result? AskPlace(Document doc, string title, List<IConnectionType> list, List<IList<Element>> fresh, Highlight mark)
        {
            if (Registry.Beside == null || fresh.Count == 0 || fresh.Any(m => m[0].Id != fresh[0][0].Id)) return null;
            var old = AtPlace(doc, fresh[0][0], fresh.Select(m => m[1])); if (old.Count == 0) return null;
            var sets = PairsOf(doc, old, fresh); if (sets.Count > 6) return null;
            mark.Show(old.SelectMany(r => r.Parts).Select(doc.GetElement).Where(e => e != null).Concat(sets.SelectMany(m => m)));
            string hand = old.Any(r => IsByHand(doc, r)) ? "\n\n" + Lang.T("It was corrected by hand: these corrections are lost when it is built again.") : "";
            var td = new TaskDialog("Ook")
            {
                MainInstruction = Lang.T("There is a node at this place already") + ": " + NamesOf(old),
                MainContent = Lang.T("Beams of the old node") + ": " + (sets.Count - fresh.Count) + ", " + Lang.T("new beams") + ": " + fresh.Count + "." + hand,
                CommonButtons = TaskDialogCommonButtons.Cancel
            };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Build one node for all the beams (recommended)"), Lang.T("The types are offered as at an empty place. Cancel brings the old node back."));
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Keep the types of the old node"), Lang.T("You choose the new beams only. The old connections are fitted to them and built again."));
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, Lang.T("Build only the new beams"), Lang.T("The old node stays as it is: the parts of the two can overlap."));
            var a = td.Show();
            if (a == TaskDialogResult.CommandLink3) return null;
            if (a != TaskDialogResult.CommandLink1 && a != TaskDialogResult.CommandLink2) return Result.Cancelled;
            return Renew(doc, title, list, old, sets, mark, a == TaskDialogResult.CommandLink2).res;
        }

        /// <summary>All selected beams have connections already, at one column: the node can be built again as a whole. null: something else is meant.</summary>
        static Result? AskAgain(Document doc, string title, List<IConnectionType> list, List<IList<Element>> sets, Highlight mark)
        {
            if (sets.Count == 0 || sets.Any(m => m[0].Id != sets[0][0].Id)) return null;
            var old = AtPlace(doc, sets[0][0], sets.Select(m => m[1])); var all = PairsOf(doc, old); if (old.Count == 0 || all.Count > 6) return null;
            mark.Show(old.SelectMany(r => r.Parts).Select(doc.GetElement).Where(e => e != null).Concat(all.SelectMany(m => m)));
            var td = new TaskDialog("Ook")
            {
                MainInstruction = Lang.T("All these beams have connections already") + ": " + NamesOf(old),
                MainContent = Lang.T("To change the sizes of one connection, use Edit Node.") + (old.Any(r => IsByHand(doc, r)) ? "\n\n" + Lang.T("It was corrected by hand: these corrections are lost when it is built again.") : ""),
                CommonButtons = TaskDialogCommonButtons.Cancel
            };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Choose another node for all the beams"), Lang.T("The types are offered as at an empty place. Cancel brings the old node back."));
            return td.Show() == TaskDialogResult.CommandLink1 ? Renew(doc, title, list, old, all, mark, false).res : Result.Cancelled;
        }

        /// <summary>Takes the old connections away (inside a group of its own) and starts the ordinary way of building for all the beams. Anything but success
        /// brings the old ones back. made: the ids of the new connections.</summary>
        static (Result res, List<string> made) Renew(Document doc, string title, List<IConnectionType> list, List<ConnectionRecord> old, List<IList<Element>> sets, Highlight mark, bool keep)
        {
            var had = new HashSet<string>(ConnectionStore.All(doc).Select(r => r.Id)); var withViews = old.Where(r => NodeViews.HasViews(doc, r.Id)).ToList();
            using (var tg = new TransactionGroup(doc, "Ook: node"))
            {
                tg.Start();
                try
                {
                    Take(doc, old);
                    var now = sets.Select(m => (IList<Element>)m.Select(e => doc.GetElement(e.Id)).ToList()).ToList();
                    var res = now.Count == 1 ? CreateOne(doc, title, list, now[0].ToList(), mark) : CreateEach(doc, title, list, now, mark, keep ? old : null);
                    if (res != Result.Succeeded) { tg.RollBack(); mark.Clear(); return (res, null); }
                    var made = ConnectionStore.All(doc).Where(r => !had.Contains(r.Id)).ToList();
                    HandViews(doc, withViews, made);
                    Neighbours.Refresh(doc);
                    tg.Assimilate();
                    return (Result.Succeeded, made.Select(r => r.Id).ToList());
                }
                catch { if (tg.HasStarted() && !tg.HasEnded()) tg.RollBack(); throw; }
            }
        }

        /// <summary>Removes connections, the members go back to their state before them. The last one built goes first: a column top set by two of them.</summary>
        static void Take(Document doc, List<ConnectionRecord> old)
        {
            using (NodeTypes.Hold(doc, fresh: true))
            {
                using (var t = new Transaction(doc, "Ook: remove old node"))
                {
                    Begin(t);
                    foreach (var r in Enumerable.Reverse(old)) { Registry.Types[r.Kind].Restore(doc, r.Copy()); DeleteParts(doc, r); }
                    Commit(t);
                }
                foreach (var r in old) NodeTypes.Touch(doc, r);
            }
        }

        /// <summary>The views made for the old connections belong to the new ones at the same beams.</summary>
        static void HandViews(Document doc, List<ConnectionRecord> old, List<ConnectionRecord> made)
        {
            if (old.Count == 0 || made.Count == 0) return;
            using (var t = new Transaction(doc, "Ook: node views"))
            {
                t.Start();
                foreach (var r in old) NodeViews.Handover(doc, r.Id, (made.FirstOrDefault(n => n.Members.Skip(1).Intersect(r.Members.Skip(1)).Any()) ?? made[0]).Id);
                t.Commit();
            }
            if (!Quiet) foreach (var r in made.Where(r => NodeViews.HasViews(doc, r.Id))) NodeViews.RefreshWelds(doc, r.Id);
        }

        /// <summary>"Replace" on one connection of a node with several beams: the whole node, all nodes of its type, or this connection only. null: this one only.</summary>
        static Result? AskWhole(Document doc, ConnectionRecord rec, Highlight mark)
        {
            if (Registry.Beside == null || !(doc.GetElement(rec.Members[0]) is Element col)) return null;
            var old = AtPlace(doc, col, rec.Members.Skip(1).Select(doc.GetElement).Where(e => e != null)); var sets = PairsOf(doc, old);
            if (sets.Count < 2 || sets.Count > 6) return null;
            var node = NodeTypes.Of(doc, rec); bool one = node.Recs.Count == old.Count;   // everything here is one node
            var rest = node.Type == "" || !one ? new List<Node>() : NodeTypes.Nodes(doc).Where(n => n.Type == node.Type && n.Id != node.Id).ToList();
            mark.Show(old.SelectMany(r => r.Parts).Select(doc.GetElement).Where(e => e != null).Concat(sets.SelectMany(m => m)));
            var td = new TaskDialog("Ook")
            {
                MainInstruction = Lang.T("What is replaced?"),
                MainContent = Lang.T("Beams of the node") + ": " + sets.Count + (old.Any(r => IsByHand(doc, r)) ? "\n\n" + Lang.T("It was corrected by hand: these corrections are lost when it is built again.") : ""),
                CommonButtons = TaskDialogCommonButtons.Cancel
            };
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("The whole node") + ": " + NamesOf(old), Lang.T("The types are offered as at an empty place. Cancel brings the old node back."));
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Only this connection") + ": " + (Registry.Code(rec.Kind) ?? Lang.T(Registry.Types[rec.Kind].Title)), Lang.T("The other connections of the node stay."));
            if (rest.Count > 0) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, Lang.T("All nodes of this type") + ": " + node.Type + " (" + (rest.Count + 1) + ")", Lang.T("You set the first one, the others follow. Places where the new node does not fit keep the old one and are listed."));
            var a = td.Show();
            if (a == TaskDialogResult.CommandLink2) return null;
            if (a == TaskDialogResult.CommandLink3) return RenewAll(doc, node, rest, mark);
            return a == TaskDialogResult.CommandLink1 ? Renew(doc, Title(rec), Category(rec.Kind), old, sets, mark, false).res : Result.Cancelled;
        }

        static List<IConnectionType> Category(string kind) { string cat = kind.Split('.')[0] + "."; return Registry.Types.Values.Where(x => x.Kind.StartsWith(cat, StringComparison.Ordinal)).ToList(); }
        static string Title(ConnectionRecord rec) => "Replace node";

        /// <summary>Node Manager, "Replace node…": every node of a type. The first one is set in the windows, the others get the same types.</summary>
        internal static Result RenewType(Document doc, string type)
        {
            var nodes = NodeTypes.Nodes(doc).Where(n => n.Type == type && n.Recs.All(r => r.Members.All(m => doc.GetElement(m) != null))).ToList(); if (nodes.Count == 0) return Result.Cancelled;
            int hand = nodes.Count(n => n.Recs.Any(r => IsByHand(doc, r)));
            if (hand > 0)
            {
                var td = new TaskDialog("Ook") { MainInstruction = Lang.T("Corrected by hand") + ": " + hand, MainContent = Lang.T("Their corrections are lost when they are replaced. Go on?"), CommonButtons = TaskDialogCommonButtons.Yes | TaskDialogCommonButtons.No };
                if (td.Show() != TaskDialogResult.Yes) return Result.Cancelled;
            }
            using (var mark = new Highlight(new UIDocument(doc)))
                try { return RenewAll(doc, nodes[0], nodes.Skip(1).ToList(), mark); }
                catch (OokException ex) { Msg.Info(Lang.T(ex.Message)); return Result.Cancelled; }
        }

        static Result RenewAll(Document doc, Node first, List<Node> rest, Highlight mark)
        {
            using (var tg = new TransactionGroup(doc, "Ook: replace nodes " + first.Type))
            {
                tg.Start();
                try
                {
                    var (res, made) = Renew(doc, "Replace node", Category(first.Recs[0].Kind), first.Recs, PairsOf(doc, first.Recs), mark, false);
                    if (res != Result.Succeeded) { tg.RollBack(); return res; }
                    if (rest.Count == 0) { tg.Assimilate(); return res; }
                    // the types that the first node has now: one for all its beams, or one for each connection
                    var types = NodeTypes.Nodes(doc).Where(n => n.Recs.Any(r => made.Contains(r.Id))).Select(n => n.Type).ToList();
                    int done = 1; bool stopped = false; var failed = new List<string>(); Batch = true; BatchNotes.Clear();
                    using (var progress = Quiet ? null : new ProgressWindow(rest.Count, "Replacing nodes"))
                    using (NodeTypes.Hold(doc))
                        try
                        {
                            for (int i = 0; i < rest.Count; i++)
                            {
                                if (progress?.StopRequested == true) { stopped = true; break; }
                                progress?.Report(i, i + " / " + rest.Count);
                                var recs = rest[i].Recs; string where = Pairs.Where(recs[0].Members.Take(1).Concat(recs.SelectMany(r => r.Members.Skip(1))).Select(doc.GetElement).Where(e => e != null).ToList());
                                using (var one = new TransactionGroup(doc, "Ook: node"))
                                {
                                    one.Start();
                                    try
                                    {
                                        if (recs.Any(r => r.Members.Any(m => doc.GetElement(m) == null))) throw new OokException("A member of this connection was deleted.");
                                        var had = new HashSet<string>(ConnectionStore.All(doc).Select(r => r.Id)); var withViews = recs.Where(r => NodeViews.HasViews(doc, r.Id)).ToList();
                                        var sets = PairsOf(doc, recs); Take(doc, recs);
                                        foreach (var (t, rot, members) in Assign(doc, types, sets))
                                            foreach (var text in BuildReady(doc, t, rot, members)) BatchNotes.Add(where + ": " + text);
                                        HandViews(doc, withViews, ConnectionStore.All(doc).Where(r => !had.Contains(r.Id)).ToList());
                                        one.Assimilate(); done++;
                                    }
                                    catch (OokException ex) { one.RollBack(); failed.Add(where + ": " + Lang.T(ex.Message)); }
                                    catch (Exception ex) { one.RollBack(); Log.Write(ex.ToString()); failed.Add(where + ": " + ex.Message); }
                                }
                            }
                        }
                        finally { Batch = false; }
                    Neighbours.Refresh(doc); RefreshWelds(doc);
                    tg.Assimilate();
                    Report(Lang.T("Nodes replaced") + ": " + done + " / " + (rest.Count + 1) + "  →  " + string.Join(", ", types.Distinct()), stopped, failed);
                    return Result.Succeeded;
                }
                catch { if (tg.HasStarted() && !tg.HasEnded()) tg.RollBack(); throw; }
            }
        }

        /// <summary>The same types for the beams of another place; throws when a beam is left without one.</summary>
        static List<(NodeType type, double rot, List<IList<Element>> members)> Assign(Document doc, List<string> types, List<IList<Element>> sets)
        {
            var res = new List<(NodeType, double, List<IList<Element>>)>(); var free = new HashSet<string>(sets.Select(m => Pairs.Key(m[0].Id, m[1].Id)));
            var ready = NodeTypes.Suitable(doc, sets);
            foreach (string name in types)
            {
                IEnumerable<string> Of(List<IList<Element>> l) => l.SelectMany(m => m.Skip(1).Select(b => Pairs.Key(m[0].Id, b.Id)));
                var r = ready.FirstOrDefault(x => x.Type.Name == name); var place = r?.Places.FirstOrDefault(p => Of(p.members).All(free.Contains));
                if (place?.members == null) throw new OokException("The new node does not suit the beams at this place.");
                res.Add((r.Type, place.Value.rot, place.Value.members)); free.ExceptWith(Of(place.Value.members));
            }
            if (free.Count > 0) throw new OokException("The new node does not suit the beams at this place.");
            return res;
        }
    }
}
