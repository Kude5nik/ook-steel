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
        public static Result Run(UIApplication uiapp, bool dialog = true)
        {
            var doc = uiapp.ActiveUIDocument.Document;
            var errs = new List<string>();
            int n = 0;
            using (var tg = new TransactionGroup(doc, "Ook: colors test"))
            {
                tg.Start();
                try
                {
                    ShopParams.Ensure(doc);
                    using (var t = new Transaction(doc, "test"))
                    {
                        t.Start();
                        var mode = ColorService.ModeOf(doc) ?? ColorMode.Role;
                        var map = ColorService.Load(doc);
                        var targets = ColorService.AllTargets(doc, mode).Where(x => x.Count > 0).ToList();
                        foreach (var tg2 in targets)
                        {
                            if (map.ContainsKey(tg2.Key)) continue;
                            map[tg2.Key] = ColorService.CreateFilter(doc, tg2, ColorService.NextColor(tg2, map, mode));
                        }
                        if (mode == ColorMode.Role) ColorService.CompleteRoles(doc, map, new HashSet<string>());
                        if (mode == ColorMode.Role && PartRole.All.Any(r => !map.ContainsKey("R|" + r))) errs.Add("a role has no filter");
                        ColorService.Save(doc, map, mode);
                        var again = ColorService.Load(doc);
                        if (again.Count != map.Count) errs.Add($"storage: saved {map.Count}, loaded {again.Count}");
                        var colors = map.Values.Where(v => v.Key.StartsWith("T|", StringComparison.Ordinal)).GroupBy(v => v.Color.Packed).Where(g => g.Count() > 1).ToList();
                        if (colors.Count > 0) errs.Add("duplicate colours: " + string.Join("; ", colors.Select(g => string.Join(",", g.Select(v => v.Key)))));

                        foreach (var x in targets)
                        {
                            var f = (ParameterFilterElement)doc.GetElement(map[x.Key].FilterId);
                            var flt = f.GetElementFilter();
                            var hit = new FilteredElementCollector(doc).OfCategoryId(x.CategoryId).WhereElementIsNotElementType().WherePasses(flt).ToElements();
                            var expect = new FilteredElementCollector(doc).OfCategoryId(x.CategoryId).WhereElementIsNotElementType().ToElements()
                                .Where(e => ColorService.TargetOf(e, doc.GetElement(e.GetTypeId()) as FamilySymbol, mode)?.Key == x.Key).Select(e => Ids.Value(e.Id)).ToList();
                            var got = hit.Select(e => Ids.Value(e.Id)).ToList();
                            if (got.Count != expect.Count || got.Except(expect).Any())
                                errs.Add($"{x.Key}: filter '{f.Name}' matches {got.Count}, expected {expect.Count}");
                            n++;
                        }
                        // "Plates without a role" must leave every part with a role alone, also when it was made before the first role
                        if (map.TryGetValue("R|", out var none))
                        {
                            var flt = ((ParameterFilterElement)doc.GetElement(none.FilterId)).GetElementFilter();
                            int bad = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructConnections).WhereElementIsNotElementType().WherePasses(flt).ToElements()
                                .Count(e => !string.IsNullOrEmpty(e.get_Parameter(ShopParams.RoleGuid)?.AsString()));
                            Log.Write($"TEST colors: 'without a role' filter present, {bad} part(s) with a role in it");
                            if (bad > 0) errs.Add($"'without a role' filter takes {bad} parts that have a role");
                        }
                        else Log.Write("TEST colors: no 'without a role' filter in the model");
                        Log.Write("TEST colors: parts by role: " + string.Join(", ", targets.Where(x => x.Role != null).Select(x => $"{x.Role}={x.Count}")));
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

                    // the after-build hook on a fake connection: one column, one beam and every bolt/weld/plate instance
                    var doc2 = doc;
                    var rec = new Ook.Steel.Core.Storage.ConnectionRecord();
                    foreach (var bic in new[] { BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructuralFraming })
                    {
                        var m = new FilteredElementCollector(doc2).OfCategory(bic).WhereElementIsNotElementType().FirstElementId();
                        if (m != null && m != ElementId.InvalidElementId) rec.Members.Add(m);
                    }
                    rec.Parts.AddRange(new FilteredElementCollector(doc2).OfCategory(BuiltInCategory.OST_StructConnections).WhereElementIsNotElementType().ToElementIds());
                    using (var t = new Transaction(doc2, "reset"))
                    {
                        // start from a clean state: only the member types coloured in the active view
                        t.Start();
                        var old = ColorService.Load(doc2);
                        if (old.Count > 0) doc2.Delete(old.Values.Select(v => v.FilterId).ToList());
                        var start = new Dictionary<string, ColorEntry>();
                        foreach (var id in rec.Members)
                        {
                            var tg0 = ColorService.TargetOf(doc2.GetElement(id), doc2.GetElement(doc2.GetElement(id).GetTypeId()) as FamilySymbol, ColorMode.Role);
                            if (tg0 != null && !start.ContainsKey(tg0.Key)) start[tg0.Key] = ColorService.CreateFilter(doc2, tg0, ColorService.NextColor(tg0, start, ColorMode.Role));
                        }
                        ColorService.Save(doc2, start, ColorMode.Role, new string[0]);
                        if (ColorService.CanColor(doc2.ActiveView)) ColorService.ApplyTo(doc2, ColorService.FilterHolder(doc2, doc2.ActiveView), start.Values, true);
                        t.Commit();
                    }
                    ColorService.AfterBuild(doc2, rec);
                    var after = ColorService.Load(doc2);
                    var want = new HashSet<string>(rec.Members.Concat(rec.Parts).Select(id => ColorService.TargetOf(doc2.GetElement(id), doc2.GetElement(doc2.GetElement(id).GetTypeId()) as FamilySymbol, ColorMode.Role)?.Key).Where(k => k != null));
                    if (!want.SetEquals(after.Keys)) errs.Add($"after build: colours for [{string.Join(", ", after.Keys)}], expected [{string.Join(", ", want)}]");
                    var av = doc2.ActiveView;
                    if (ColorService.CanColor(av))
                    {
                        var h2 = ColorService.FilterHolder(doc2, av);
                        var on2 = new HashSet<long>(h2.GetFilters().Select(Ids.Value));
                        if (after.Values.Any(v => !on2.Contains(Ids.Value(v.FilterId)))) errs.Add("after build: filters not added to the active view");
                    }
                }
                catch (Exception ex) { errs.Add("exception: " + ex); }
                finally { tg.RollBack(); }
            }
            foreach (var e in errs) Log.Write("TEST colors FAIL " + e);
            Log.Write($"TEST colors: {n} types checked, {errs.Count} errors");
            if (dialog) TaskDialog.Show("Ook colors test", $"{n} types checked, {errs.Count} errors." + (errs.Count > 0 ? "\n\n" + string.Join("\n", errs.Take(15)) : "") + "\n\nThe model was not changed.");
            return Result.Succeeded;
        }
    }
}
