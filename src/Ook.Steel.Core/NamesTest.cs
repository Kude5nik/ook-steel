using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.Core
{
    /// <summary>Developer command "NamesTest" (Pavel 2026-12-25: Russian names among the parameters of a plate): one part of each of our families in a new empty
    /// project, which is closed without saving. Lists the parameters that come from the families and from the plugin; Revit's own ones are in the language of Revit.</summary>
    public static class NamesTest
    {
        public static Result Run(UIApplication ui)
        {
            var doc = ui.Application.NewProjectDocument(UnitSystem.Metric); int bad = 0;
            try
            {
                FamilyService.PrepareStandard(doc, true); ShopParams.Ensure(doc);
                using (var t = new Transaction(doc, "names"))
                {
                    SelfTest.Quiet(t); t.Start();
                    var plane = doc.Create.NewReferencePlane(XYZ.Zero, XYZ.BasisX, XYZ.BasisY, new FilteredElementCollector(doc).OfClass(typeof(View3D)).Cast<View>().Concat(new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<View>()).First(v => !v.IsTemplate));
                    doc.Regenerate();
                    foreach (var f in new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Where(f => f.FamilyPlacementType == FamilyPlacementType.WorkPlaneBased).ToList())
                    {
                        var sym = FamilyService.Symbols(f).First(); if (!sym.IsActive) { sym.Activate(); doc.Regenerate(); }
                        FamilyInstance fi = null;
                        try { fi = doc.Create.NewFamilyInstance(plane.GetReference(), XYZ.Zero, XYZ.BasisX, sym); doc.Regenerate(); } catch (Exception ex) { Log.Write($"NAMES {f.Name}: not placed: {ex.Message}"); }
                        foreach (var (what, e) in new[] { ("type", (Element)sym), ("instance", fi) }.Where(x => x.Item2 != null))
                        {
                            var own = e.Parameters.Cast<Parameter>().Where(p => !(p.Definition is InternalDefinition d) || d.BuiltInParameter == BuiltInParameter.INVALID).Select(p => p.Definition.Name).OrderBy(n => n).ToList();
                            var cyr = own.Where(ParamNames.HasCyrillic).ToList(); bad += cyr.Count;
                            Log.Write($"NAMES {f.Name} {what}: {string.Join(", ", own)}{(cyr.Count > 0 ? "; CYRILLIC: " + string.Join(", ", cyr) : "")}");
                        }
                    }
                    t.RollBack();
                }
                Log.Write($"NAMES done: {bad} names with Cyrillic letters");
            }
            catch (Exception ex) { Log.Write("NAMES " + ex); }
            finally { doc.Close(false); }
            return Result.Succeeded;
        }
    }
}
