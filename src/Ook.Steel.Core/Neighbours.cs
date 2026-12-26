using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Connections built one after another at one place of a column (Pavel 2026-12-23): column stiffeners that a neighbouring connection
    /// already has are used in common instead of being built twice, and parts that overlap a neighbouring connection are reported with advice.
    /// The connection that built a stiffener owns it; the other one keeps a claim on it (record state, SharedKey). When the owner is
    /// deleted, replaced or rebuilt without it, Refresh rebuilds the connections whose claims came to nothing, so they get their own.
    /// </summary>
    public static class Neighbours
    {
        /// <summary>Record state: ids of the stiffeners of other connections used by this one, "id,id".</summary>
        public const string SharedKey = "shared";
        /// <summary>Smallest overlap volume that counts, mm³ (parts that only touch have none).</summary>
        const double MinVolume = 1000;
        /// <summary>Beam flanges at this distance or less have one column stiffener in common (Pavel 2026-12-25: two of them at one place, no room to weld).
        /// The same limit as for a stiffener moved off its flange (RibPlan.Most: AISC Design Guide 13, 2 in.).</summary>
        public const double Together = 50;

        static List<ConnectionRecord> _others = new List<ConnectionRecord>();
        static readonly List<ElementId> _claims = new List<ElementId>();

        /// <summary>Overlaps found by the last build (Flow shows them with the advice); empty: none.</summary>
        public static readonly List<string> LastOverlaps = new List<string>();
        public static readonly List<string> LastAdvice = new List<string>();

        /// <summary>The other connections that share a member with these.</summary>
        static List<ConnectionRecord> Around(Document doc, IList<ElementId> members, string ownId) =>
            ConnectionStore.All(doc).Where(r => r.Id != ownId && r.Members.Any(members.Contains)).ToList();

        /// <summary>Before type.Build: reads the neighbouring connections once.</summary>
        internal static void Begin(Document doc, ConnectionRecord rec)
        {
            _claims.Clear(); LastOverlaps.Clear(); LastAdvice.Clear();
            // a neighbour that has just lost a shared stiffener (this connection was removed for rebuilding) is rebuilt after this one:
            // it takes from here, so the claims never point both ways
            _others = Around(doc, rec.Members, rec.Id).Where(r => !Lost(doc, r)).ToList();
        }

        /// <summary>After type.Build: stores the claims.</summary>
        internal static void End(ConnectionRecord rec)
        {
            if (_claims.Count > 0) rec.State[SharedKey] = string.Join(",", _claims.Distinct().Select(Ids.Value));
            else rec.State.Remove(SharedKey);
            _others = new List<ConnectionRecord>();
        }

        static string Code(ConnectionRecord r) => (Registry.Code(r.Kind) ?? r.Kind) + " (" + string.Join(" + ", r.Members.Skip(1).Select(m => "beam " + Ids.Value(m))) + ")";
        static bool IsRib(Element e) => e != null && Probe.IsPlate(e) && e.get_Parameter(ShopParams.RoleGuid)?.AsString() == PartRole.Rib;

        /// <summary>Is there a stiffener of a neighbouring connection where one of this size is wanted? Then it is used in common.
        /// centre: middle of the wanted plate; u, v: its long and short directions, n: its normal; sizes in mm.</summary>
        public static bool UseShared(Document doc, ElementId column, XYZ centre, XYZ u, XYZ v, XYZ n, double lenMm, double widMm, double tMm, double legMm)
        {
            foreach (var r in _others.Where(r => r.Members.Count > 0 && r.Members[0] == column))
                foreach (var e in r.Parts.Select(doc.GetElement).Where(e => IsRib(e) || IsCap(e) && r.Kind.EndsWith(".CapEaves", StringComparison.Ordinal) || Probe.IsPlate(e) && r.Kind.EndsWith(".FlangePlatesWeb", StringComparison.Ordinal)))   // R4w: its flange plates are welded in between the column flanges
                {
                    var (mn, mx) = GeoUtil.Extents(e, centre, u, v, n);
                    if (mn[0] > mx[0]) continue;
                    double Over(int i, double size) => U.Mm(Math.Min(mx[i], U.Ft(size / 2)) - Math.Max(mn[i], -U.Ft(size / 2)));
                    if (Over(0, lenMm) < 0.8 * lenMm || Over(1, widMm) < 0.6 * widMm) continue;   // another place, or a part plate only
                    double t = U.Mm(mx[2] - mn[2]), dz = Math.Abs(U.Mm((mx[2] + mn[2]) / 2));
                    if (t > 2 * tMm + 40) continue;                                              // not parallel to the wanted one
                    double limit = Math.Max(t, tMm), most = IsCap(e) ? limit : Math.Max(limit, Together);
                    if (dz > most)
                    {
                        double room = Math.Ceiling(limit + 2 * legMm + 50);
                        if (dz < room) Note($"Column stiffeners of this connection and of {Code(r)}: close together, {U.F(Math.Round(dz, 1))} mm apart (< {U.F(room)}, no room to weld): use beams of one depth or a haunch");
                        continue;
                    }
                    _claims.Add(e.Id);
                    if (dz > limit / 2) Note($"Column stiffener shared with {Code(r)}, levels of the beam flanges differ by {U.F(Math.Round(dz, 1))} mm: check the eccentricity");
                    if (t < tMm - 0.5) Note($"The column stiffener shared with {Code(r)} is {U.F(Math.Round(t, 1))} mm thick, this beam needs {U.F(tMm)} mm: change it in that connection");
                    return true;
                }
            return false;
        }
        /// <summary>Stiffeners and cap plates of the other connections at this column.</summary>
        public static List<(Element rib, ConnectionRecord of)> Ribs(Document doc, ElementId column) =>
            _others.Where(r => r.Members.Count > 0 && r.Members[0] == column).SelectMany(r => r.Parts.Select(doc.GetElement).Where(e => IsRib(e) || IsCap(e)).Select(e => (e, r))).ToList();
        /// <summary>A stiffener or a cap plate: another connection may be welded to it.</summary>
        internal static bool Holds(Element e) => e != null && (IsRib(e) || IsCap(e));
        public static bool IsCap(Element e) => e != null && Probe.IsPlate(e) && e.get_Parameter(ShopParams.RoleGuid)?.AsString() == PartRole.Cap;
        /// <summary>This connection is built onto a stiffener of another one: rebuilt when that goes.</summary>
        public static void Claim(Element rib) { if (rib != null) _claims.Add(rib.Id); }
        static void Note(string s) { if (!Flow.Warnings.Contains(s)) Flow.Warnings.Add(s); }

        static List<ElementId> Claims(ConnectionRecord r) => r.State.S(SharedKey).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => long.TryParse(x, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? Ids.Make(n) : null).Where(i => i != null).ToList();

        static bool Lost(Document doc, ConnectionRecord r) => Claims(r).Any(c => doc.GetElement(c) == null);

        static bool _busy;
        /// <summary>After connections were removed or rebuilt (outside a transaction): the connections that used their stiffeners are
        /// rebuilt; they take the new ones or build their own. Returns the texts of those that could not be rebuilt.</summary>
        public static List<string> Refresh(Document doc)
        {
            var failed = new List<string>();
            if (_busy) return failed;
            _busy = true;
            bool batch = Flow.Batch; var kept = Flow.Warnings.ToList(); var over = LastOverlaps.ToList(); var advice = LastAdvice.ToList();
            try
            {
                // a rebuilt neighbour may itself have had stiffeners used by a third one; each connection once
                var seen = new HashSet<string>();
                while (ConnectionStore.All(doc).FirstOrDefault(x => Lost(doc, x) && !seen.Contains(x.Id)) is ConnectionRecord r)
                {
                    seen.Add(r.Id);
                    if (!Registry.Types.TryGetValue(r.Kind, out var type)) continue;
                    var members = r.Members.Select(doc.GetElement).ToList();
                    if (members.Any(m => m == null)) continue;
                    try { Flow.Batch = true; Flow.Run(doc, type, members, r.Params, r, type.Title); }
                    catch (Exception ex) { Log.Write("Neighbour " + r.Id + ": " + ex); failed.Add($"The neighbouring connection {Code(r)} lost a shared column stiffener and was not rebuilt: rebuild it with Edit Node"); }
                }
            }
            finally
            {
                _busy = false; Flow.Batch = batch;
                if (!batch) Flow.BatchNotes.Clear();
                Flow.Warnings.Clear(); Flow.Warnings.AddRange(kept); Flow.Warnings.AddRange(failed);
                LastOverlaps.Clear(); LastOverlaps.AddRange(over); LastAdvice.Clear(); LastAdvice.AddRange(advice);
            }
            return failed;
        }

        // ---------------- overlaps ----------------
        static string What(ConnectionRecord r, Element e)
        {
            if (r.Members.Contains(e.Id)) return "beam";
            if (Probe.IsBolt(e)) return "bolt";
            switch (e.get_Parameter(ShopParams.RoleGuid)?.AsString())
            {
                case PartRole.Rib: return "stiffener";
                case PartRole.End: return "end plate";
                case PartRole.Cap: return "cap plate";
                case PartRole.Angle: return "angle";
                case PartRole.Haunch: return "haunch or stub";
                default: return "connection plate";
            }
        }

        /// <summary>Beams, plates, angles and bolts of a connection; not the column, welds and cutters.</summary>
        static List<Element> Bodies(Document doc, ConnectionRecord r) =>
            r.Members.Skip(1).Concat(r.Parts.Where(p => !r.Members.Contains(p))).Select(doc.GetElement)
                .Where(e => e is FamilyInstance && !Probe.IsWeld(e) && !WeldRingFamily.IsRing(((FamilyInstance)e).Symbol?.FamilyName) && !CutterFamily.Is(e)).ToList();

        static bool Overlap(Element a, Element b)
        {
            foreach (var x in GeoUtil.Solids(a))
                foreach (var y in GeoUtil.Solids(b))
                    try
                    {
                        var s = Native.Keep(BooleanOperationsUtils.ExecuteBooleanOperation(x, y, BooleanOperationsType.Intersect));
                        if (s != null && s.Volume > MinVolume * Math.Pow(U.Ft(1), 3)) return true;
                    }
                    catch (Exception ex) { Log.Write($"Overlap {Ids.Value(a.Id)} / {Ids.Value(b.Id)}: {ex.Message}"); }
            return false;
        }

        /// <summary>Parts of this connection that overlap parts or beams of other connections at the same members: one error per
        /// neighbouring connection. advice: what to do about them.</summary>
        public static List<Check> Check(Document doc, ConnectionRecord rec, List<string> advice = null)
        {
            var res = new List<Check>();
            var mine = Bodies(doc, rec).Select(e => (e, bb: e.get_BoundingBox(null))).Where(x => x.bb != null).ToList();
            foreach (var r in Around(doc, rec.Members, rec.Id))
            {
                var pairs = new Dictionary<string, int>();
                foreach (var o in Bodies(doc, r))
                {
                    if (rec.Members.Contains(o.Id)) continue;
                    var bb = o.get_BoundingBox(null); if (bb == null) continue;
                    foreach (var (e, me) in mine)
                    {
                        if (r.Members.Contains(e.Id) || me.Min.X > bb.Max.X || me.Max.X < bb.Min.X || me.Min.Y > bb.Max.Y || me.Max.Y < bb.Min.Y || me.Min.Z > bb.Max.Z || me.Max.Z < bb.Min.Z) continue;
                        if (!Overlap(e, o)) continue;
                        string k = What(rec, e) + " / " + What(r, o);
                        pairs[k] = pairs.TryGetValue(k, out var n) ? n + 1 : 1;
                    }
                }
                if (pairs.Count == 0) continue;
                res.Add(new Check(Severity.Error, $"Overlap with the neighbouring connection {Code(r)}: " + string.Join(", ", pairs.Select(p => p.Key + (p.Value > 1 ? " ×" + p.Value : "")))));
                if (advice == null) continue;
                try { foreach (var a in Registry.Advice?.Invoke(rec, r, pairs.Keys) ?? new List<string>()) if (!advice.Contains(a)) advice.Add(a); }
                catch (Exception ex) { Log.Write("Advice: " + ex); }
            }
            return res;
        }

        /// <summary>After a build: the overlaps go to the status and are kept for the message.</summary>
        internal static List<Check> AfterBuild(Document doc, ConnectionRecord rec)
        {
            LastOverlaps.Clear(); LastAdvice.Clear();
            var res = Check(doc, rec, LastAdvice);
            LastOverlaps.AddRange(res.Select(c => c.Text));
            return res;
        }

        public enum Answer { Keep, Another, Remove }

        /// <summary>The message after a build with overlaps: what is wrong, what to do, and the choice.</summary>
        public static Answer Ask(IEnumerable<string> overlaps, IEnumerable<string> advice, IEnumerable<string> notes, bool rebuilt)
        {
            var tips = advice.ToList();
            var td = new TaskDialog("Ook")
            {
                MainInstruction = Lang.T("The connection overlaps a neighbouring one"),
                MainContent = Lang.T(string.Join("\n", overlaps)) + "\n\n" + Lang.T("What to do") + ":\n" + string.Join("\n", tips.Select((a, i) => (i + 1) + ". " + Lang.T(a))),
                CommonButtons = TaskDialogCommonButtons.None, AllowCancellation = true
            };
            var other = notes.Where(n => !overlaps.Contains(n)).Distinct().ToList();
            if (other.Count > 0) td.ExpandedContent = Lang.T("Notes") + ":\n" + Lang.T(string.Join("\n", other));
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Choose another connection type"), Lang.T("This connection is replaced; the window shows the types that fit these members."));
            if (!rebuilt) td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Remove this connection"), Lang.T("The members go back to their state before it."));
            td.AddCommandLink(TaskDialogCommandLinkId.CommandLink3, Lang.T("Keep it and correct it by hand"), Lang.T("The last resort, when no other type fits. The status stays red while the parts overlap."));
            var a1 = td.Show();
            return a1 == TaskDialogResult.CommandLink1 ? Answer.Another : a1 == TaskDialogResult.CommandLink2 ? Answer.Remove : Answer.Keep;
        }
    }
}
