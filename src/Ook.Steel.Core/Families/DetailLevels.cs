using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.Core.Families
{
    /// <summary>Bolts and welds are shown at the Medium and Fine detail levels, not at Coarse, where members are lines (Pavel 2026-12-22).
    /// New families are made so; families of a project from an older build are corrected once, after the next connection is built.</summary>
    public static class DetailLevels
    {
        /// <summary>Bits of the "Visibility/Graphics Overrides" value of a family element: Coarse, Medium, Fine.</summary>
        const int Coarse = 1 << 13, Medium = 1 << 14, Fine = 1 << 15;

        class KeepValues : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool inUse, out bool overwrite) { overwrite = false; return true; }
            public bool OnSharedFamilyFound(Family f, bool inUse, out FamilySource source, out bool overwrite) { source = FamilySource.Family; overwrite = false; return true; }
        }

        /// <summary>Solids and nested families of an open family document. Inside a transaction.</summary>
        public static int Set(Document fd)
        {
            int n = 0;
            var elems = new FilteredElementCollector(fd).OfClass(typeof(GenericForm)).Cast<GenericForm>().Where(g => g.IsSolid).Cast<Element>()
                .Concat(new FilteredElementCollector(fd).OfClass(typeof(FamilyInstance)));
            foreach (var e in elems.ToList())
            {
                var p = e.get_Parameter(BuiltInParameter.GEOM_VISIBILITY_PARAM);
                if (p == null || p.IsReadOnly) { Log.Write($"Detail levels: {e.GetType().Name} {e.Id} has no visibility setting"); continue; }
                int v = p.AsInteger(), w = (v & ~Coarse) | Medium | Fine;
                if (v != w) { p.Set(w); n++; }
            }
            return n;
        }

        /// <summary>The same with the nested families. Outside a transaction.</summary>
        public static void SetDeep(Document fd)
        {
            var nested = new FilteredElementCollector(fd).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Select(i => i.Symbol.Family).GroupBy(f => f.Id).Select(g => g.First()).ToList();
            foreach (var nf in nested)
            {
                string name = nf.Name; var nd = fd.EditFamily(nf);
                try { SetDeep(nd); nd.LoadFamily(fd, new KeepValues()); }
                catch (Exception ex) { Log.Write("Detail levels, nested " + name + ": " + ex.Message); }
                finally { nd.Close(false); }
            }
            using (var t = new Transaction(fd, "Detail levels")) { SelfTest.Quiet(t); t.Start(); int n = Set(fd); t.Commit(); Log.Write($"Detail levels {fd.Title}: {n} changed"); }
        }

        static bool Shown(Element e, ViewDetailLevel level)
        {
            var g = e.get_Geometry(new Options { DetailLevel = level });
            return g != null && Any(g);
        }
        static bool Any(GeometryElement g) => g.Any(o => o is Solid s ? s.Volume > 1e-9 : o is GeometryInstance i && Any(i.GetInstanceGeometry()));

        /// <summary>For the self test: what is wrong with the visibility of a placed bolt or weld, or null.</summary>
        public static string Problem(FamilyInstance i, bool bolt) => bolt ? (Shown(i, ViewDetailLevel.Medium) ? null : "not shown at Medium") : Shown(i, ViewDetailLevel.Coarse) ? "shown at Coarse" : !Shown(i, ViewDetailLevel.Medium) ? "not shown at Medium" : null;

        /// <summary>Corrects the bolt and weld families of the project that have placed instances. Outside a transaction.</summary>
        public static void Update(Document doc)
        {
            try
            {
                var fams = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).OfCategory(BuiltInCategory.OST_StructConnections).Cast<FamilyInstance>()
                    .GroupBy(i => i.Symbol.Family.Id).Select(g => g.First()).ToList();
                foreach (var i in fams)
                {
                    var f = i.Symbol.Family; bool bolt = f.Name == FamilyService.BoltFamily;
                    if (!bolt && f.Name != FamilyService.WeldName && !WeldRingFamily.IsRing(f.Name) && !WeldButtFamily.IsButt(f.Name)) continue;
                    if (!Shown(i, ViewDetailLevel.Fine) || (bolt ? Shown(i, ViewDetailLevel.Medium) : !Shown(i, ViewDetailLevel.Coarse)) || !f.IsEditable) continue;
                    string name = f.Name;
                    if (bolt)   // the plugin's own corrected file: editing the family in the project could spoil its size table
                    {
                        using (var t = new Transaction(doc, "Ook: bolt family")) { SelfTest.Quiet(t); t.Start(); bool ok = doc.LoadFamily(FamilyService.ExtractResource("Bolts.rfa", name + ".rfa"), new KeepValues(), out _); t.Commit(); Log.Write("Detail levels: " + name + (ok ? " loaded again" : " not loaded")); }
                        continue;
                    }
                    var fd = doc.EditFamily(f);
                    try { SetDeep(fd); fd.LoadFamily(doc, new KeepValues()); Log.Write("Detail levels: " + name + " corrected"); }
                    finally { fd.Close(false); }
                }
            }
            catch (Exception ex) { Log.Write("Detail levels: " + ex); }
        }

        /// <summary>Developer command "BoltFamilyDetail": corrects the bolt family file next to the log (it becomes Resources/Bolts.rfa)
        /// and logs what the open project shows at each level.</summary>
        public static Result Make(UIApplication ui)
        {
            var path = Path.Combine(Path.GetDirectoryName(Log.PathName), FamilyService.BoltFamily + ".rfa");
            var fd = ui.Application.OpenDocumentFile(path);
            try { SetDeep(fd); bool ok = FamilyProbe.SetSizes(fd, x => Log.Write("DETAIL " + x)); fd.Save(); Log.Write("DETAIL saved, sizes " + (ok ? "right" : "WRONG")); } finally { fd.Close(false); }
            FamilyProbe.Inspect(ui, path);
            var doc = ui.ActiveUIDocument.Document;
            foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).OfCategory(BuiltInCategory.OST_StructConnections).Cast<FamilyInstance>().GroupBy(x => x.Symbol.FamilyName))
                Log.Write($"Detail levels in the model: {g.Key} ({g.Count()}): coarse {Shown(g.First(), ViewDetailLevel.Coarse)}, medium {Shown(g.First(), ViewDetailLevel.Medium)}, fine {Shown(g.First(), ViewDetailLevel.Fine)}");
            return Result.Succeeded;
        }
    }
}
