using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Bolt holes: the bolt family has a void of the hole diameter (EN 1090-2 normal holes) through the clamped package. After a connection
    /// is built every bolt cuts the plates and members its shank passes. Deleting the bolt closes the holes again, so nothing is stored.
    /// </summary>
    public static class BoltHoles
    {
        static bool Through(Solid s, Line axis)
        {
            try { var r = s.IntersectWithCurve(axis, new SolidCurveIntersectionOptions()); return r != null && Enumerable.Range(0, r.SegmentCount).Sum(i => U.Mm(r.GetCurveSegment(i).Length)) > 1; }
            catch (Autodesk.Revit.Exceptions.ApplicationException) { return false; }
        }

        /// <summary>Must be called inside the build transaction, when all parts are there. Returns notes for the status.</summary>
        public static List<string> Cut(Document doc, ConnectionRecord rec)
        {
            var notes = new List<string>();
            var elems = rec.Members.Concat(rec.Parts).Select(doc.GetElement).Where(e => e != null).ToList();
            var bolts = elems.OfType<FamilyInstance>().Where(b => FamilyService.HoleBolts.Contains(b.Symbol.FamilyName)).ToList();
            if (bolts.Count == 0) return notes;
            var solid = elems.Where(e => !Probe.IsBolt(e) && !Probe.IsWeld(e)).Select(e => e.Id).Distinct().ToList();
            doc.Regenerate();
            // what each shank passes is found on the uncut parts, then all holes are cut at once
            var todo = new List<(FamilyInstance b, Element e)>();
            foreach (var b in bolts)
            {
                double grip = U.Mm(ParamNames.Get(b, ParamNames.Grip)?.AsDouble() ?? 0), d = U.Mm(FamilyService.TypeLength(b.Symbol, "d") ?? 0);
                if (grip < 2 || d <= 0) continue;
                var z = b.GetTransform().BasisZ.Normalize(); var p = ((LocationPoint)b.Location).Point;
                var shank = Probe.Cylinder(p - z * U.Ft(0.5), -z, d / 2 - 0.5, grip - 1);
                var hit = new FilteredElementCollector(doc, solid).WherePasses(new ElementIntersectsSolidFilter(shank)).ToList();
                // Revit can miss a part with sloped cuts (its solid operation fails without a word): the bolt axis tells then
                if (hit.Count < 2)
                {
                    var axis = Line.CreateBound(p - z * U.Ft(0.5), p - z * U.Ft(grip - 0.5));
                    hit.AddRange(solid.Where(i => hit.All(h => h.Id != i)).Select(doc.GetElement).Where(e => GeoUtil.Solids(e).Any(s => Through(s, axis))));
                }
                foreach (var e in hit) todo.Add((b, e));
            }
            int n = 0; var failed = new HashSet<string>();
            foreach (var (b, e) in todo)
                try
                {
                    if (InstanceVoidCutUtils.InstanceVoidCutExists(e, b)) continue;
                    if (!InstanceVoidCutUtils.CanBeCutWithVoid(e)) throw new OokException("Revit does not cut this element with voids");
                    InstanceVoidCutUtils.AddInstanceVoidCut(doc, e, b); n++;
                }
                catch (Exception ex) { Log.Write($"Bolt hole {Ids.Value(b.Id)} in {Ids.Value(e.Id)}: {ex.Message}"); failed.Add(Ids.Value(e.Id).ToString()); }
            doc.Regenerate();
            Log.Write($"Bolt holes: {bolts.Count} bolt(s), {n} hole(s)");
            if (failed.Count > 0) notes.Add("Bolt holes were not made in: " + string.Join(", ", failed));
            return notes;
        }
    }
}
