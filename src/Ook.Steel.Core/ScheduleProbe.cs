using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Families;

namespace Ook.Steel.Core
{
    /// <summary>Developer command "ScheduleProbe": what schedules can show of the plates, bolts, welds and angles in the open model. Logs every
    /// parameter of one part of each kind and the existing schedules with their fields and filters. Changes nothing.</summary>
    static class ScheduleProbe
    {
        public static Result Run(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document;
            var parts = Storage.ConnectionStore.All(doc).SelectMany(r => r.Parts).Select(doc.GetElement).OfType<FamilyInstance>().ToList();
            Log.Write($"SCHED '{doc.Title}': {parts.Count} parts");
            foreach (var g in parts.GroupBy(p => p.Symbol.FamilyName))
            {
                var e = g.First();
                Log.Write($"SCHED family {g.Key}, {e.Category?.Name}, {g.Count()} pcs, {g.Select(x => x.GetTypeId()).Distinct().Count()} types, first: {e.Symbol.Name}");
                foreach (var (where, el) in new[] { ("instance", (Element)e), ("type", e.Symbol) })
                    foreach (Parameter p in el.Parameters)
                    {
                        if (p.Definition == null || Ids.Value(p.Id) < 0) continue;     // Revit's own parameters are in every schedule
                        Log.Write($"SCHED   {where} {p.Definition.Name} | {(p.IsShared ? p.GUID.ToString() : "NOT SHARED")} | {(p.IsReadOnly ? "read-only" : "editable")} | {p.AsValueString() ?? p.AsString()}");
                    }
            }
            foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && !v.IsTitleblockRevisionSchedule))
            {
                try
                {
                    var d = v.Definition; string Name(ScheduleFieldId id) { var f = d.GetField(id); return f.GetName(); }
                    Log.Write($"SCHED schedule '{v.Name}' category {Ids.Value(d.CategoryId)}: " + string.Join("; ", d.GetFieldOrder().Select(id => { var f = d.GetField(id); return f.GetName() + (f.ColumnHeading == f.GetName() ? "" : " [" + f.ColumnHeading + "]") + (f.IsHidden ? " (hidden)" : $" <{U.F(Math.Round(U.Mm(f.SheetColumnWidth), 1))} mm, {f.HorizontalAlignment}>"); }))
                        + " | filters: " + string.Join("; ", d.GetFilters().Select(f => Name(f.FieldId) + " " + f.FilterType + (f.IsStringValue ? " '" + f.GetStringValue() + "'" : f.IsDoubleValue ? " " + f.GetDoubleValue() : f.IsIntegerValue ? " " + f.GetIntegerValue() : ""))));
                }
                catch (Exception ex) { Log.Write($"SCHED schedule '{v.Name}': {ex.Message}"); }
            }
            return Result.Succeeded;
        }
    }
}
