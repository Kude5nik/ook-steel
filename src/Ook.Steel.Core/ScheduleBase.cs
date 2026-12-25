using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Families;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Empty schedules without the empty row between the headings and the data. The tick "Blank row before data" is not in the API and a new schedule
    /// always has it on, so the plugin carries a small project (Resources/Schedules.rvt, Revit 2022) with one schedule per category that has it off,
    /// and copies that one. Without it the schedule is made the ordinary way, with the empty row.
    /// </summary>
    static class ScheduleBase
    {
        const string Prefix = "OOK BASE ";
        internal sealed class Types : IDuplicateTypeNamesHandler { public DuplicateTypeAction OnDuplicateTypeNamesFound(DuplicateTypeNamesHandlerArgs args) => DuplicateTypeAction.UseDestinationTypes; }

        /// <summary>Opens the base; null when that fails. OUTSIDE a transaction; close it with Close.</summary>
        public static Document Open(Document doc)
        {
            try
            {
                var path = FamilyService.ExtractResource("Schedules.rvt", "OOK_Schedules.rvt"); var time = System.Diagnostics.Stopwatch.StartNew();
                var d = doc.Application.OpenDocumentFile(path); Log.Write($"Schedule base opened, {time.ElapsedMilliseconds} ms"); return d;
            }
            catch (Exception ex) { Log.Write("Schedule base: " + ex.Message); return null; }
        }
        /// <summary>The title row of a copied schedule shows the name of the view, like in a new one; also after it is renamed.</summary>
        public static void Title(ViewSchedule v)
        {
            try
            {
                var h = v.GetTableData().GetSectionData(SectionType.Header); int r = h.FirstRowNumber, c = h.FirstColumnNumber;
                if (v.GetCellText(SectionType.Header, r, c) == v.Name) return;
                h.ClearCell(r, c); var cleared = v.GetCellText(SectionType.Header, r, c);
                if (cleared != v.Name) h.SetCellText(r, c, v.Name);
                Log.Write($"Schedule {v.Name}: title cell cleared '{cleared}', now '{v.GetCellText(SectionType.Header, r, c)}'");
            }
            catch (Exception ex) { Log.Write($"Schedule {v.Name}: title: {ex.Message}"); }
        }
        public static void Close(Document b) { try { b?.Close(false); } catch (Exception ex) { Log.Write("Schedule base not closed: " + ex.Message); } }

        /// <summary>A schedule of the category without fields. Inside a transaction.</summary>
        public static ViewSchedule New(Document doc, Document b, BuiltInCategory cat)
        {
            var plain = ViewSchedule.CreateSchedule(doc, new ElementId(cat)); if (b == null) return plain;
            try
            {
                var from = new FilteredElementCollector(b).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().First(v => v.Name.StartsWith(Prefix, StringComparison.Ordinal) && Ids.Value(v.Definition.CategoryId) == (long)cat);
                var opt = new CopyPasteOptions(); opt.SetDuplicateTypeNamesHandler(new Types());
                var made = ElementTransformUtils.CopyElements(b, new List<ElementId> { from.Id }, doc, Transform.Identity, opt).Select(doc.GetElement).OfType<ViewSchedule>().First();
                made.TitleTextTypeId = plain.TitleTextTypeId; made.HeaderTextTypeId = plain.HeaderTextTypeId; made.BodyTextTypeId = plain.BodyTextTypeId;
                doc.Delete(plain.Id); return made;
            }
            catch (Exception ex) { Log.Write("Schedule base not copied: " + ex); return plain; }
        }

        /// <summary>True when the first row of data is not empty.</summary>
        static bool NoBlank(ViewSchedule v)
        {
            var s = v.GetTableData().GetSectionData(SectionType.Body); int r = s.FirstRowNumber + (v.Definition.ShowHeaders ? 1 : 0);
            return r <= s.LastRowNumber && Enumerable.Range(s.FirstColumnNumber, s.NumberOfColumns).Any(c => !string.IsNullOrEmpty(v.GetCellText(SectionType.Body, r, c)));
        }

        /// <summary>Developer command "ScheduleBaseMake": writes the base next to the log from two schedules of the open model that have the tick off.
        /// The model is not changed. Then copy the file to Resources.</summary>
        public static Result Make(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; Document b = null; var path = Path.Combine(Path.GetDirectoryName(Log.PathName), "schedules", "Schedules.rvt"); Directory.CreateDirectory(Path.GetDirectoryName(path));
            using (new Unattended(ui))
            using (var tg = new TransactionGroup(doc, "Ook schedule base"))
                try
                {
                    tg.Start(); b = doc.Application.NewProjectDocument(UnitSystem.Metric);
                    foreach (var cat in new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructConnections })
                    {
                        var src = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && !v.IsTitleblockRevisionSchedule && !v.Definition.IsKeySchedule && !v.Definition.IsMaterialTakeoff
                            && Ids.Value(v.Definition.CategoryId) == (long)cat).First(NoBlank);
                        ViewSchedule dup;
                        using (var t = new Transaction(doc, "copy"))
                        {
                            SelfTest.Quiet(t); t.Start(); dup = (ViewSchedule)doc.GetElement(src.Duplicate(ViewDuplicateOption.Duplicate)); dup.ViewTemplateId = ElementId.InvalidElementId; dup.Name = Prefix + cat;
                            var d = dup.Definition; d.ClearSortGroupFields(); d.ClearFilters();
                            var h = dup.GetTableData().GetSectionData(SectionType.Header);
                            while (h.NumberOfRows > 1) h.RemoveRow(h.LastRowNumber);
                            Log.Write($"SCHEDBASE {src.Name}: title columns {h.NumberOfColumns}, rows {h.NumberOfRows}");
                            d.ClearFields(); doc.Regenerate(); h = dup.GetTableData().GetSectionData(SectionType.Header); Log.Write($"SCHEDBASE fields {d.GetFieldCount()}, title columns {h.NumberOfColumns}");
                            t.Commit();
                        }
                        using (var t = new Transaction(b, "paste"))
                        {
                            SelfTest.Quiet(t); t.Start(); var opt = new CopyPasteOptions(); opt.SetDuplicateTypeNamesHandler(new Types());
                            var plain = ViewSchedule.CreateSchedule(b, new ElementId(cat)); b.Regenerate();
                            var made = ElementTransformUtils.CopyElements(doc, new List<ElementId> { dup.Id }, b, Transform.Identity, opt).Select(b.GetElement).OfType<ViewSchedule>().First();
                            var h = made.GetTableData().GetSectionData(SectionType.Header); var p = plain.GetTableData().GetSectionData(SectionType.Header);
                            while (h.NumberOfColumns > 1) h.RemoveColumn(h.LastColumnNumber);
                            made.Name = Prefix + cat; made.TitleTextTypeId = plain.TitleTextTypeId; made.HeaderTextTypeId = plain.HeaderTextTypeId; made.BodyTextTypeId = plain.BodyTextTypeId;
                            h.ResetCellOverride(h.FirstRowNumber, h.FirstColumnNumber); h.SetRowHeight(h.FirstRowNumber, p.GetRowHeight(p.FirstRowNumber));
                            b.Delete(plain.Id); t.Commit();
                            Log.Write($"SCHEDBASE pasted {made.Name}: fields {made.Definition.GetFieldCount()}, title '{made.GetCellText(SectionType.Header, h.FirstRowNumber, h.FirstColumnNumber)}'");
                        }
                    }
                    if (File.Exists(path)) File.Delete(path);
                    b.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true, Compact = true, MaximumBackups = 1 });
                    Log.Write($"SCHEDBASE saved {path}, {new FileInfo(path).Length / 1024} KB; text types: " + string.Join(", ", new FilteredElementCollector(b).OfClass(typeof(TextNoteType)).Select(x => x.Name)));
                }
                catch (Exception ex) { Log.Write("SCHEDBASE failed: " + ex); }
                finally { Close(b); tg.RollBack(); }
            return Result.Succeeded;
        }
    }
}
