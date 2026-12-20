using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core;

namespace Ook.Steel.Colors
{
    /// <summary>
    /// Developer test (command "ColorsTest"): gives every placed type a colour, applies the filters to the active view,
    /// checks that each filter matches exactly the instances of its type, then rolls everything back. Results go to the log as "TEST".
    /// </summary>
    public static class ColorsTest
    {
        public static Result Run(UIApplication uiapp)
        {
            var doc = uiapp.ActiveUIDocument.Document;
            var errs = new List<string>();
            int n = 0;
            using (var tg = new TransactionGroup(doc, "Ook: colors test"))
            {
                tg.Start();
                try
                {
                    using (var t = new Transaction(doc, "test"))
                    {
                        t.Start();
                        var map = ColorService.Load(doc);
                        var targets = ColorService.AllTargets(doc).Where(x => x.Count > 0).ToList();
                        foreach (var tg2 in targets)
                        {
                            if (map.ContainsKey(tg2.Key)) continue;
                            map[tg2.Key] = ColorService.CreateFilter(doc, tg2, ColorService.NextColor(tg2.Group, map, doc));
                        }
                        ColorService.Save(doc, map);
                        var again = ColorService.Load(doc);
                        if (again.Count != map.Count) errs.Add($"storage: saved {map.Count}, loaded {again.Count}");
                        var colors = map.Values.Where(v => !v.Key.StartsWith("F|")).GroupBy(v => v.Color.Packed).Where(g => g.Count() > 1).ToList();
                        if (colors.Count > 0) errs.Add("duplicate colours: " + string.Join("; ", colors.Select(g => string.Join(",", g.Select(v => v.Key)))));

                        foreach (var x in targets)
                        {
                            var f = (ParameterFilterElement)doc.GetElement(map[x.Key].FilterId);
                            var flt = f.GetElementFilter();
                            var hit = new FilteredElementCollector(doc).OfCategoryId(x.CategoryId).WhereElementIsNotElementType().WherePasses(flt).ToElements();
                            var expect = new FilteredElementCollector(doc).OfCategoryId(x.CategoryId).WhereElementIsNotElementType().ToElements()
                                .Where(e => ColorService.TargetOf(doc.GetElement(e.GetTypeId()) as FamilySymbol)?.Key == x.Key).Select(e => Ids.Value(e.Id)).ToList();
                            var got = hit.Select(e => Ids.Value(e.Id)).ToList();
                            if (got.Count != expect.Count || got.Except(expect).Any())
                                errs.Add($"{x.Key}: filter '{f.Name}' matches {got.Count}, expected {expect.Count}");
                            n++;
                        }
                        var view = doc.ActiveView;
                        if (ColorService.CanColor(view))
                        {
                            var h = ColorService.FilterHolder(doc, view);
                            ColorService.ApplyTo(doc, h, map.Values, true);
                            var on = new HashSet<long>(h.GetFilters().Select(Ids.Value));
                            foreach (var v in map.Values)
                            {
                                if (!on.Contains(Ids.Value(v.FilterId))) { errs.Add($"{v.Key}: not added to view '{h.Name}'"); continue; }
                                var o = h.GetFilterOverrides(v.FilterId);
                                var c = o.SurfaceForegroundPatternColor;
                                if (!c.IsValid || c.Red != v.Color.R || c.Green != v.Color.G || c.Blue != v.Color.B) errs.Add($"{v.Key}: wrong colour in view");
                            }
                        }
                        else errs.Add($"active view '{view?.Name}' cannot show filters");
                        t.Commit();
                    }
                }
                catch (Exception ex) { errs.Add("exception: " + ex); }
                finally { tg.RollBack(); }
            }
            foreach (var e in errs) Log.Write("TEST colors FAIL " + e);
            Log.Write($"TEST colors: {n} types checked, {errs.Count} errors");
            TaskDialog.Show("Ook colors test", $"{n} types checked, {errs.Count} errors." + (errs.Count > 0 ? "\n\n" + string.Join("\n", errs.Take(15)) : "") + "\n\nThe model was not changed.");
            return Result.Succeeded;
        }
    }
}
