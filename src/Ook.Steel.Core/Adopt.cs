using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Nodes copied with Revit (Copy, Array) together with their column and beams (Pavel 2026-12-24): cuts and holes come with the copy, only the data still
    /// belongs to the first node. Here the copies get a record of their own and are then edited, checked and counted like any other node.
    /// Only whole copies that are moved or turned about the vertical are taken over; the rest stays a copy (Flow.AboutCopy).
    /// </summary>
    internal static class Adopt
    {
        const double PlaceTol = 1;   // mm

        /// <summary>Takes over every whole copy in the model, one undo step. Outside a transaction. Returns the number of nodes.</summary>
        internal static int All(Document doc)
        {
            if (doc.IsModifiable || doc.IsReadOnly) return 0;
            var recs = ConnectionStore.All(doc).Where(r => r.Copies.Count > 0 && r.Members.Count > 1 && r.State.ContainsKey(ConnectionStore.IdsKey)).ToList();
            if (recs.Count == 0) return 0;
            var made = new List<ConnectionRecord>(); var nodes = new Dictionary<string, string>();
            try
            {
                using (var t = new Transaction(doc, "Ook: take over copied nodes"))
                {
                    Flow.Begin(t);
                    foreach (var r in recs)
                        try { One(doc, r, nodes, made); }
                        catch (Exception ex) { Log.Write("Copied node of " + r.Id + ": " + ex.Message); }
                    if (made.Count == 0) { t.RollBack(); return 0; }
                    Flow.Commit(t);
                }
            }
            catch (Exception ex) { Log.Write("Copied nodes: " + ex); return 0; }
            int n = nodes.Values.Distinct().Count(); Log.Write($"Copied with Revit and taken over: {n} node(s), {made.Count} connection(s)");
            if (!Flow.Quiet) Msg.Toast(Lang.T("Nodes copied with Revit are taken over") + ": " + n);
            return n;
        }

        static void One(Document doc, ConnectionRecord rec, Dictionary<string, string> nodes, List<ConnectionRecord> made)
        {
            var own = rec.Parts.Where(id => !rec.Members.Contains(id)).Select(doc.GetElement).ToList(); var members = rec.Members.Select(doc.GetElement).ToList();
            if (own.Count == 0 || own.Any(e => !(e is FamilyInstance)) || members.Any(m => m == null)) return;
            var left = new HashSet<ElementId>(rec.Copies.Where(id => doc.GetElement(id) is FamilyInstance));
            // the part of which there are the fewest leads: every copy of it stands for one copy of the node
            var lead = own.GroupBy(e => e.GetTypeId()).OrderBy(g => g.Count()).First().First(); var t0 = ((FamilyInstance)lead).GetTransform();
            var tried = 0;
            foreach (var id in left.Where(i => doc.GetElement(i).GetTypeId() == lead.GetTypeId()).ToList())
            {
                if (!left.Contains(id) || ++tried > 2000) continue;
                var x = ((FamilyInstance)doc.GetElement(id)).GetTransform().Multiply(t0.Inverse);
                if (x.Determinant < 0 || x.BasisZ.DistanceTo(XYZ.BasisZ) > 1e-6) continue;   // mirrored or tilted
                var map = new Dictionary<ElementId, ElementId>(); bool whole = true;
                foreach (var e in own)
                {
                    var twin = Twin(doc, e, x, left.Where(i => !map.ContainsValue(i)));
                    if (twin == null) { whole = false; break; }
                    map[e.Id] = twin;
                }
                if (!whole) continue;
                foreach (var m in members)
                {
                    var twin = TwinMember(doc, m, x); if (twin == null) { whole = false; break; }
                    map[m.Id] = twin;
                }
                if (!whole) continue;
                foreach (var e in own) left.Remove(map[e.Id]);
                made.Add(Take(doc, rec, x, map, nodes));
            }
        }

        static string Where(Transform x) => string.Join(",", new[] { U.Mm(x.Origin.X), U.Mm(x.Origin.Y), U.Mm(x.Origin.Z), x.BasisX.X * 1000, x.BasisX.Y * 1000 }.Select(v => Math.Round(v).ToString(CultureInfo.InvariantCulture)));

        static ElementId Twin(Document doc, Element e, Transform x, IEnumerable<ElementId> among)
        {
            var t = x.Multiply(((FamilyInstance)e).GetTransform());
            foreach (var id in among)
            {
                if (!(doc.GetElement(id) is FamilyInstance fi) || fi.GetTypeId() != e.GetTypeId()) continue;
                var q = fi.GetTransform();
                if (q.Origin.DistanceTo(t.Origin) < U.Ft(PlaceTol) && q.BasisX.DistanceTo(t.BasisX) < 0.002 && q.BasisZ.DistanceTo(t.BasisZ) < 0.002) return id;
            }
            return null;
        }

        static ElementId TwinMember(Document doc, Element m, Transform x)
        {
            XYZ[] Ends(Element e) => e.Location is LocationCurve lc && lc.Curve is Line l ? new[] { l.GetEndPoint(0), l.GetEndPoint(1) }
                : e is FamilyInstance fi ? new[] { fi.GetTransform().Origin, fi.GetTransform().Origin + fi.GetTransform().BasisX } : null;
            var goal = Ends(m)?.Select(x.OfPoint).ToArray(); if (goal == null) return null;
            foreach (var e in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).OfCategoryId(m.Category.Id).Where(e => e.GetTypeId() == m.GetTypeId() && e.Id != m.Id))
            {
                var at = Ends(e);
                if (at != null && at.Length == goal.Length && at[0].DistanceTo(goal[0]) < U.Ft(PlaceTol) && at[1].DistanceTo(goal[1]) < U.Ft(PlaceTol)) return e.Id;
            }
            return null;
        }

        /// <summary>The record of the copy: what stands in the state as a place or as an element is that of the copy.</summary>
        static ConnectionRecord Take(Document doc, ConnectionRecord from, Transform x, Dictionary<ElementId, ElementId> map, Dictionary<string, string> nodes)
        {
            var r = from.Copy(); r.Id = Guid.NewGuid().ToString("N"); r.Copies.Clear(); r.FromSpare = false;
            r.Members = from.Members.Select(m => map[m]).ToList(); r.Parts = from.Parts.Select(p => map[p]).ToList();
            // the connections of one node stay together, the type stays
            if (r.Params.S(NodeTypes.NodeKey) is string node && node != "")
            {
                string key = node + "|" + Where(x); if (!nodes.TryGetValue(key, out var fresh)) nodes[key] = fresh = Guid.NewGuid().ToString("N");
                r.Params[NodeTypes.NodeKey] = fresh;
            }
            else nodes[r.Id] = r.Id;

            void Point(string a, string b, string c)
            {
                if (!r.State.ContainsKey(a) || !r.State.ContainsKey(b) || !r.State.ContainsKey(c)) return;
                var q = x.OfPoint(new XYZ(r.State.D(a), r.State.D(b), r.State.D(c))); r.State.Set(a, q.X); r.State.Set(b, q.Y); r.State.Set(c, q.Z);
            }
            foreach (var pre in new[] { "", "b2." }) Point(pre + "ex", pre + "ey", pre + "ez");
            Point("col.x", "col.y", "col.z");
            ElementId Of(string s) => long.TryParse(s, out var v) && map.TryGetValue(Ids.Make(v), out var to) ? to : null;
            foreach (var key in r.State.Keys.Where(k => k == "pen" || k.EndsWith(".pen", StringComparison.Ordinal)).ToList())
                if (Of(r.State[key]) is ElementId pen) r.State[key] = Ids.Value(pen).ToString(CultureInfo.InvariantCulture); else r.State.Remove(key);
            r.State.Remove(Neighbours.SharedKey);   // set again by the next check
            if (r.State.TryGetValue(Marks.JointsKey, out var joints))
                r.State[Marks.JointsKey] = string.Join(";", joints.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(p => string.Join(",", p.Split(',').Select(s => Of(s) is ElementId to ? Ids.Value(to).ToString(CultureInfo.InvariantCulture) : s))));
            // the voids that cut a member to a slope came with it: they go with this connection
            if (r.State.TryGetValue(Flow.WorkPlanesKey, out var planes))
            {
                var cutters = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Where(CutterFamily.Is).Select(e => e.Id).ToList(); var mine = new List<ElementId>();
                foreach (var s in planes.Split(','))
                    if (long.TryParse(s, out var v) && doc.GetElement(Ids.Make(v)) is FamilyInstance cut && Twin(doc, cut, x, cutters.Where(i => i != cut.Id)) is ElementId twin) mine.Add(twin);
                if (mine.Count > 0) r.State[Flow.WorkPlanesKey] = string.Join(",", mine.Select(Ids.Value)); else r.State.Remove(Flow.WorkPlanesKey);
            }
            bool byHand = r.State.TryGetValue(HandEdits.HandKey, out var hand); string built = r.State.S(HandEdits.BuiltKey);
            if (byHand) { r.State[HandEdits.BuiltKey] = HandEdits.MovedStamp(built, x, id => map.TryGetValue(id, out var to) ? to : id); r.State[HandEdits.HandKey] = hand; }
            else HandEdits.Stamp(doc, r);
            ConnectionStore.Save(doc, r, doc.GetElement(r.Parts.First(id => !r.Members.Contains(id))));
            return r;
        }
    }
}
