using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.UI;

namespace Ook.Steel.Core
{
    /// <summary>What people have done to the members before the connection (Pavel 2026-12-25): cuts and joins the plugin did not make are named before
    /// anything is built and never removed. Copings are not here: the plugin takes them away and gives them back (TakeCopings, ColumnCopes).</summary>
    public static class Obstacles
    {
        const double Zone = 900;   // mm round the point where the beam meets the column
        /// <summary>Told once in a Revit session, not again at every connection of the same member.</summary>
        static readonly HashSet<string> _told = new HashSet<string>();

        /// <summary>Why a member cannot be changed at all now, or null.</summary>
        public static string Stop(Document doc, Element m)
        {
            string who = Named(m) + ": ";
            if (doc.IsWorkshared && WorksharingUtils.GetCheckoutStatus(doc, m.Id) == CheckoutStatus.OwnedByOtherUser)
            {
                string owner = ""; try { owner = WorksharingUtils.GetWorksharingTooltipInfo(doc, m.Id).Owner; } catch (Exception ex) { Log.Write("Owner: " + ex.Message); }
                return who + Lang.T("another user of the central model has it now") + (string.IsNullOrEmpty(owner) ? "" : " (" + owner + ")") + ". " + Lang.T("Ask them to synchronize and give it back, then build the connection.");
            }
            if (m.DesignOption is DesignOption o && o.Id != DesignOption.GetActiveDesignOptionId(doc))
                return who + Lang.T("it belongs to a design option that is not being edited now") + " (" + o.Name + "). " + Lang.T("Switch to this option (Manage, Design Options), then build the connection.");
            return null;
        }

        /// <summary>One line for every cut, join or state that is in the way at these places (column first, then its beam).</summary>
        public static List<string> Find(Document doc, IEnumerable<IList<Element>> sets)
        {
            var res = new List<string>(); var places = sets.Where(s => s.Count > 1).ToList(); if (places.Count == 0) return res;
            var ours = Pairs.Parts(doc); var option = DesignOption.GetActiveDesignOptionId(doc);
            void Add(Element m, string what, Element by = null)
            {
                string line = Named(m) + ": " + what + (by == null ? "" : " (" + Name(by) + ", " + Ids.Value(by.Id) + ")"); if (!res.Contains(line)) res.Add(line);
            }
            bool Ours(Element e) => ours.Contains(Ids.Value(e.Id)) || e is FamilyInstance f && f.Symbol?.FamilyName is string n && (n.StartsWith("OOK_", StringComparison.Ordinal) || FamilyService.BoltNames.Contains(n));

            foreach (var m in places.SelectMany(s => s).GroupBy(e => e.Id).Select(g => g.First()))
            {
                // a pinned member is trimmed like any other (built in Revit 2027), nothing to tell
                if (m.DemolishedPhaseId != ElementId.InvalidElementId) Add(m, Lang.T("it is to be demolished"), doc.GetElement(m.DemolishedPhaseId));
                if (m.DesignOption == null && option != ElementId.InvalidElementId) Add(m, Lang.T("it is in the main model, and a design option is being edited"), doc.GetElement(option));
            }

            var openings = new FilteredElementCollector(doc).OfClass(typeof(Opening)).Cast<Opening>().Where(o => o.Host != null).ToLookup(o => o.Host.Id);
            var handlers = new FilteredElementCollector(doc).OfClass(typeof(StructuralConnectionHandler)).Cast<StructuralConnectionHandler>().SelectMany(h => h.GetConnectedElementIds().Select(id => (id, h))).ToLookup(x => x.id, x => x.h);
            var steel = new ElementMulticategoryFilter(new[] { BuiltInCategory.OST_StructConnectionModifiers, BuiltInCategory.OST_StructConnectionHoles });
            foreach (var s in places)
                foreach (var beam in s.Skip(1))
                {
                    var box = Around(s[0], beam); if (box == null) continue;
                    bool Near(Element e) => !(e.get_BoundingBox(null) is BoundingBoxXYZ bb) || Meet(bb, box);
                    foreach (var m in new[] { s[0], beam })
                    {
                        foreach (var o in openings[m.Id].Where(Near)) Add(m, Lang.T("an opening here"), o);
                        foreach (var h in handlers[m.Id].Where(Near)) Add(m, Lang.T("a Revit steel connection or a cut of the Steel tab here"), h);
                        Try("steel cuts", () => { foreach (var e in m.GetDependentElements(steel).Select(doc.GetElement).Where(e => e != null && !(e is FamilyInstance) && Near(e))) Add(m, Lang.T("a cut of the Steel tab here"), e); });
                        Try("voids", () => { foreach (var e in InstanceVoidCutUtils.GetCuttingVoidInstances(m).Select(doc.GetElement).Where(e => e != null && !Ours(e) && Near(e))) Add(m, Lang.T("cut by a void family here"), e); });
                        Try("solids", () => { foreach (var e in SolidSolidCutUtils.GetCuttingSolids(m).Select(doc.GetElement).Where(e => e != null && !Ours(e) && Near(e) && !JoinGeometryUtils.AreElementsJoined(doc, e, m))) Add(m, Lang.T("cut with Cut Geometry here"), e); });
                        // only the member that loses steel in the join: a slab joined to a beam that stays whole does not matter
                        Try("joins", () => { foreach (var e in JoinGeometryUtils.GetJoinedElements(doc, m).Select(doc.GetElement).Where(e => e != null && !Ours(e) && Near(e) && JoinGeometryUtils.IsCuttingElementInJoin(doc, e, m))) Add(m, Lang.T("cut with Join Geometry here"), e); });
                    }
                    foreach (var e in new FilteredElementCollector(doc).WherePasses(steel).WhereElementIsNotElementType().WherePasses(new BoundingBoxIntersectsFilter(box)).Where(e => !(e is FamilyInstance) && !Ours(e)))
                        if (!res.Any(r => r.EndsWith(", " + Ids.Value(e.Id) + ")", StringComparison.Ordinal))) Add(beam, Lang.T("a cut of the Steel tab here"), e);
                }
            return res;
        }

        /// <summary>Before the windows: the user reads what is in the way and goes on or stops (false: the command ends as after Esc).</summary>
        public static bool Ask(Document doc, IEnumerable<IList<Element>> sets)
        {
            List<string> found;
            try { found = Find(doc, sets).Where(f => !_told.Contains(doc.Title + "|" + f)).ToList(); } catch (Exception ex) { Log.Write("Obstacles: " + ex); return true; }
            if (found.Count == 0) return true;
            Log.Write("Obstacles: " + string.Join("; ", found));
            const int most = 10;
            string text = Lang.T("Look at these members before building:") + "\n\n" + string.Join("\n", found.Take(most).Select(f => "• " + f)) + (found.Count > most ? "\n" + Lang.T("and more") + ": " + (found.Count - most) : "")
                + "\n\n" + Lang.T("The plugin does not remove such cuts and joins. Parts of the connection may not fit there, or the member may stay cut. Remove them first, or build anyway.");
            if (!Msg.Ask(text, "Build anyway")) return false;
            foreach (var f in found) _told.Add(doc.Title + "|" + f);
            return true;
        }

        static void Try(string what, Action look) { try { look(); } catch (Exception ex) { Log.Write("Obstacles, " + what + ": " + ex.Message); } }

        static string Named(Element m) => Lang.T(Pairs.IsColumn(m) ? "Column" : "Beam") + " " + Ids.Value(m.Id);
        static string Name(Element e) => e is FamilyInstance f && f.Symbol != null ? f.Symbol.FamilyName : string.IsNullOrEmpty(e.Name) ? e.Category?.Name ?? e.GetType().Name : e.Name;

        /// <summary>The space round the point where the beam meets the column axis.</summary>
        static Outline Around(Element col, Element beam)
        {
            if (!(beam.Location is LocationCurve lc && lc.Curve is Line l)) return null;
            var up = Section.AxisOf(col, out var at, out _); double Off(XYZ q) { var d = q - at; return (d - up * d.DotProduct(up)).GetLength(); }
            XYZ a = l.GetEndPoint(0), b = l.GetEndPoint(1), p = Off(a) < Off(b) ? a : b;
            // a beam that runs over the column: the point of its line nearest to the axis
            var dir = (b - a).Normalize(); var flat = dir - up * dir.DotProduct(up);
            if (flat.GetLength() > 0.1) { var q = a + dir * ((at - a).DotProduct(flat) / flat.DotProduct(flat)); if ((q - a).DotProduct(dir) > 0 && (b - q).DotProduct(dir) > 0) p = q; }
            var r = new XYZ(1, 1, 1) * U.Ft(Zone); return new Outline(p - r, p + r);
        }

        static bool Meet(BoundingBoxXYZ b, Outline o)
        {
            var t = b.Transform; XYZ mn = null, mx = null;
            foreach (double x in new[] { b.Min.X, b.Max.X }) foreach (double y in new[] { b.Min.Y, b.Max.Y }) foreach (double z in new[] { b.Min.Z, b.Max.Z })
            {
                var q = t.OfPoint(new XYZ(x, y, z));
                mn = mn == null ? q : new XYZ(Math.Min(mn.X, q.X), Math.Min(mn.Y, q.Y), Math.Min(mn.Z, q.Z)); mx = mx == null ? q : new XYZ(Math.Max(mx.X, q.X), Math.Max(mx.Y, q.Y), Math.Max(mx.Z, q.Z));
            }
            XYZ lo = o.MinimumPoint, hi = o.MaximumPoint;
            return mn.X <= hi.X && mx.X >= lo.X && mn.Y <= hi.Y && mx.Y >= lo.Y && mn.Z <= hi.Z && mx.Z >= lo.Z;
        }
    }
}
