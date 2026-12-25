using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>One line of the menu "Add schedule" in Connection Templates.</summary>
    public class ScheduleOffer { public string Key, Label; public bool Enabled; }

    /// <summary>Schedules of plates, bolts, angles and welds (Pavel 2026-12-23): added on request in Connection Templates, in English and in the form of
    /// Pavel's own ones. A project whose schedules already show the parts needs nothing: that is seen from what a schedule lists, not from its name, so
    /// a renamed, edited or copied schedule counts too. Once added, a schedule belongs to the user; standards and names are changed in it.</summary>
    public static class Schedules
    {
        public const string Plates = "Plates", Bolts = "Bolts", Angles = "Angles", Welds = "Welds";
        static readonly string[] Kinds = { Bolts, Plates, Angles, Welds };
        /// <summary>Keys of the menu: a kind, "Angles each" (every length on its own line), "All" (kinds that no schedule shows).</summary>
        const string Each = "Angles each", All = "All";

        static string KindOf(FamilyInstance fi, ConnectionRecord r) =>
            Probe.IsPlate(fi) ? Plates : Probe.IsBolt(fi) ? Bolts : Probe.IsWeld(fi) || Probe.IsRing(fi) ? Welds : fi.Location is LocationCurve && !r.Members.Contains(fi.Id) ? Angles : null;

        static BuiltInCategory Cat(string kind) => kind == Plates || kind == Angles ? BuiltInCategory.OST_StructuralFraming : BuiltInCategory.OST_StructConnections;

        /// <summary>The angles are counted by running metres: the tick in the angle families that also Pavel's own schedules calculate with.</summary>
        internal static bool ByMetres(IEnumerable<FamilyInstance> angles) => angles.Any(fi => fi.get_Parameter(ShopParams.MetresGuid)?.AsInteger() == 1);
        static void SetMetres(FamilyInstance fi, bool on)
        {
            var p = fi.get_Parameter(ShopParams.MetresGuid); int v = on ? 1 : 0;
            if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Integer && p.AsInteger() != v) p.Set(v);
        }
        /// <summary>The connection that is being built anew had such angles; they are deleted before the new ones are placed.</summary>
        static bool _rebuilt;
        internal static void Rebuilding(Document doc, ConnectionRecord old) => _rebuilt = old != null && ByMetres(old.Parts.Select(doc.GetElement).OfType<FamilyInstance>());

        /// <summary>A new angle is counted like the other angles of the project.</summary>
        internal static void KeepMetres(Document doc, FamilyInstance made)
        {
            if (_rebuilt || ByMetres(new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).OfCategory(BuiltInCategory.OST_StructuralFraming).Cast<FamilyInstance>()
                .Where(fi => fi.Id != made.Id && AngleFamily.Is(fi.Symbol?.FamilyName)))) SetMetres(made, true);
        }

        /// <summary>"PL 20" → "PL ", "20"; "Bolt M20" → "Bolt M", "20"; no digit → null.</summary>
        internal static (string prefix, string size)? Split(string name)
        {
            int i = (name ?? "").IndexOfAny("0123456789".ToCharArray());
            return i < 0 ? ((string, string)?)null : (name.Substring(0, i), name.Substring(i));
        }

        static Dictionary<string, List<FamilyInstance>> Parts(Document doc, List<ConnectionRecord> recs)
        {
            var res = Kinds.ToDictionary(k => k, k => new List<FamilyInstance>());
            foreach (var r in recs) foreach (var fi in r.Parts.Select(doc.GetElement).OfType<FamilyInstance>()) if (KindOf(fi, r) is string k) res[k].Add(fi);
            return res;
        }

        static List<ViewSchedule> Existing(Document doc) => new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>()
            .Where(v => !v.IsTemplate && !v.IsTitleblockRevisionSchedule && !v.Definition.IsMaterialTakeoff && !v.Definition.IsKeySchedule
                && new[] { Cat(Plates), Cat(Bolts) }.Any(c => Ids.Value(v.Definition.CategoryId) == (long)c)).OrderBy(v => v.Name).ToList();

        /// <summary>Kind → schedules of the project that list at least one of its parts.</summary>
        static Dictionary<string, List<string>> Shown(Document doc, Dictionary<string, List<FamilyInstance>> parts)
        {
            var res = Kinds.ToDictionary(k => k, k => new List<string>()); var ids = parts.ToDictionary(p => p.Key, p => new HashSet<ElementId>(p.Value.Select(fi => fi.Id)));
            foreach (var v in Existing(doc))
                try
                {
                    var shown = new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType().ToElementIds();
                    foreach (var k in Kinds) if (shown.Any(ids[k].Contains)) res[k].Add(v.Name);
                }
                catch (Exception ex) { Log.Write($"Schedule '{v.Name}' could not be read: {ex.Message}"); }
            return res;
        }

        public static List<ScheduleOffer> Offers(Document doc)
        {
            var parts = Parts(doc, ConnectionStore.All(doc)); var shown = Shown(doc, parts); var res = new List<ScheduleOffer>();
            string Note(string k) => parts[k].Count == 0 ? " (" + Lang.T("none in the model") + ")"
                : shown[k].Count == 0 ? "" : "  (" + Lang.T("already in the schedule") + " \"" + shown[k][0] + "\"" + (shown[k].Count > 1 ? " +" + (shown[k].Count - 1) : "") + ")";
            foreach (var k in Kinds)
            {
                res.Add(new ScheduleOffer { Key = k, Enabled = parts[k].Count > 0, Label = Lang.T(k == Angles ? "Angles, total length in metres" : k) + Note(k) });
                if (k == Angles) res.Add(new ScheduleOffer { Key = Each, Enabled = parts[k].Count > 0, Label = Lang.T("Angles, every length") + Note(k) });
            }
            res.Add(new ScheduleOffer { Key = All, Enabled = Kinds.Any(k => parts[k].Count > 0 && shown[k].Count == 0), Label = Lang.T("All that the project does not have yet") });
            Log.Write("Schedules found: " + string.Join("; ", Kinds.Select(k => $"{k} {parts[k].Count} parts in [{string.Join(", ", shown[k])}]")));
            return res;
        }

        /// <summary>Width of the columns on a sheet, mm, from Pavel's schedules (ScheduleProbe, 2026-12-23): bolts 15/60/65/10/15/20, profiles
        /// 15/60/34/31/10/15/20. Every schedule is 185 mm wide like the title block; the total mass is the last column, as in his.</summary>
        const double WMark = 15, WStandard = 60, WName = 34, WLength = 31, WCount = 10, WMass = 15, WTotal = 20, WClass = 15, WBolt = 50, WAngle = 55, WAngleTotal = 35, WWeld = 65, WSize = 10, WWeldTotal = 15;

        /// <summary>New schedule in the form mark, standard, name, length, count, mass each, total mass. Welds, and angles by metres, have the total
        /// length instead of the count. The parts are found by "Ook Size", which only parts of the plugin have, so other plates, beams and bolts of the
        /// project stay out.</summary>
        static ViewSchedule Create(Document doc, Document b, string kind, bool metres)
        {
            var v = ScheduleBase.New(doc, b, Cat(kind)); var d = v.Definition;
            var names = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Select(x => x.Name), StringComparer.CurrentCultureIgnoreCase);
            string title = "Ook " + kind; for (int n = 2; names.Contains(title); n++) title = "Ook " + kind + " " + n;
            v.Name = title; ScheduleBase.Title(v);
            var all = d.GetSchedulableFields().ToList();
            SchedulableField Find(Guid g) { var s = SharedParameterElement.Lookup(doc, g); return s == null ? null : all.FirstOrDefault(x => x.ParameterId == s.Id); }
            SchedulableField Own(BuiltInParameter p) => all.FirstOrDefault(x => Ids.Value(x.ParameterId) == (long)p);
            ScheduleField Add(SchedulableField f, string head, double mm)
            {
                if (f == null) { Log.Write($"Schedule {title}: no field for {head}"); return null; }
                var r = d.AddField(f); if (mm > 0) { r.ColumnHeading = head; r.SheetColumnWidth = U.Ft(mm); r.HorizontalAlignment = head == "Name" ? ScheduleHorizontalAlignment.Left : ScheduleHorizontalAlignment.Center; } else r.IsHidden = true;
                return r;
            }
            void Total(ScheduleField f) { if (f != null && f.CanTotal()) f.DisplayType = ScheduleFieldDisplayType.Totals; }
            // the unit stands in the heading: Revit would write it in its own language
            ScheduleField In(ScheduleField f, ForgeTypeId unit, double step)
            {
                if (f != null) try { f.SetFormatOptions(new FormatOptions(unit) { UseDefault = false, Accuracy = step }); } catch (Exception ex) { Log.Write($"Schedule {title}: unit of {f.ColumnHeading}: {ex.Message}"); }
                return f;
            }
            void Metres(ScheduleField f) { Total(f); In(f, UnitTypeId.Meters, 0.01); }
            // "PL20" x width, "Bolt M20" x length in one column, as in Pavel's schedules
            void Joined(SchedulableField second)
            {
                var name = Find(FamilyService.NameGuid);
                try
                {
                    if (name == null || second == null) throw new OokException("no field");
                    var data = new[] { name, second }.Select(f => { var c = TableCellCombinedParameterData.Create(); c.ParamId = f.ParameterId; c.CategoryId = d.CategoryId; c.Separator = f == name ? "x" : ""; return c; }).ToList();
                    var r = d.InsertCombinedParameterField(data, "Name", d.GetFieldCount()); r.ColumnHeading = "Name"; r.SheetColumnWidth = U.Ft(kind == Bolts ? WBolt : WName);
                }
                catch (Exception ex) { Log.Write($"Schedule {title}: joined name: {ex.Message}"); Add(name, "Name", kind == Bolts ? WBolt : WName); }
            }

            var sort = new List<ScheduleField>(); bool total = kind == Welds || kind == Angles && metres;
            Add(Own(BuiltInParameter.ALL_MODEL_MARK), "Mark", WMark);
            var std = Add(Find(kind == Welds ? ShopParams.WeldStandardGuid : FamilyService.StandardGuid), "Standard", WStandard);
            if (kind == Plates)
            {
                Joined(Find(ShopParams.WidthGuid)); var len = In(Add(Find(ShopParams.LengthGuid), "Length, mm", WLength), UnitTypeId.Millimeters, 1);
                sort.AddRange(new[] { Add(Find(FamilyService.ThicknessGuid), "Thickness", 0), Add(Find(ShopParams.WidthGuid), "Width", 0), len });
            }
            else if (kind == Bolts) { Joined(Find(ShopParams.LengthGuid)); sort.Add(Add(Find(ShopParams.ClassGuid), "Class", WClass)); }
            else if (kind == Angles)
            {
                Add(Find(FamilyService.NameGuid), "Name", metres ? WAngle : WName); var len = Add(Find(ShopParams.TrueLengthGuid), metres ? "Total length, m" : "Length, mm", metres ? WAngleTotal : WLength);
                if (metres) Metres(len); else sort.Add(In(len, UnitTypeId.Millimeters, 1));
            }
            else sort.Add(Add(Find(ShopParams.WeldNameGuid), "Name", WWeld));
            var size = Add(Find(ShopParams.SizeGuid), "Size", kind == Welds ? WSize : 0) ?? throw new OokException("The parameter Ook Size could not be added to this project.");
            if (kind != Plates) sort.Insert(kind == Welds ? 1 : 0, size);
            if (kind == Welds) Metres(Add(Find(ShopParams.LengthGuid), "Total length, m", WWeldTotal));
            ScheduleField mass = null;
            if (!total) { Total(Add(all.FirstOrDefault(f => f.FieldType == ScheduleFieldType.Count), "Count", WCount)); mass = In(Add(Find(ShopParams.MassGuid), "Mass each, kg", WMass), UnitTypeId.Kilograms, 0.01); }
            Total(In(Add(Find(ShopParams.TotalGuid), "Total mass, kg", WTotal), UnitTypeId.Kilograms, 0.01));

            void Filter(ScheduleFilterType how, string text) => d.AddFilter(text == null ? new ScheduleFilter(size.FieldId, how) : new ScheduleFilter(size.FieldId, how, text));
            if (kind == Plates) { Filter(ScheduleFilterType.Contains, "x"); Filter(ScheduleFilterType.NotBeginsWith, "L"); }
            else if (kind == Angles) Filter(ScheduleFilterType.BeginsWith, "L");
            else if (kind == Bolts) Filter(ScheduleFilterType.BeginsWith, "M");
            else { Filter(ScheduleFilterType.HasValue, null); Filter(ScheduleFilterType.NotBeginsWith, "M"); }

            d.IsItemized = false;
            // Parts of one size with different holes or cuts have different masses: each mass its own line, otherwise "<varies>" stands there. Revit takes four
            // fields: with plates the standard gives way.
            foreach (var f in (kind == Plates ? sort : new[] { std }.Concat(sort)).Append(mass).Where(f => f != null).Take(4)) d.AddSortGroupField(new ScheduleSortGroupField(f.FieldId));
            d.ShowGrandTotal = true; d.ShowGrandTotalTitle = true; d.GrandTotalTitle = "Total";
            d.ShowTitle = d.ShowHeaders = true;
            return v;
        }

        /// <summary>Values of all parts, then the schedules; one undo step.</summary>
        static (List<ViewSchedule> made, int noData) Run(Document doc, string key, bool quiet = false)
        {
            var recs = ConnectionStore.All(doc); var made = new List<ViewSchedule>(); int noData;
            var parts = Parts(doc, recs); Document b = null;
            if (key != All || Offers(doc).Last().Enabled) b = ScheduleBase.Open(doc);
            try
            {
                using (var tg = new TransactionGroup(doc, "Ook: schedules"))
                {
                    tg.Start(); ShopParams.Ensure(doc);
                    using (var t = new Transaction(doc, "Ook: schedules"))
                    {
                        if (quiet) SelfTest.Quiet(t);
                        t.Start();
                        foreach (var r in recs) ShopParams.Fill(doc, r);
                        doc.Regenerate();
                        var shown = key == All ? Shown(doc, parts) : null;
                        var kinds = key == All ? Kinds.Where(k => parts[k].Count > 0 && shown[k].Count == 0).ToList() : new List<string> { key == Each ? Angles : key };
                        foreach (var k in kinds) made.Add(Create(doc, b, k, key != Each));
                        noData = kinds.SelectMany(k => parts[k]).Count(fi => string.IsNullOrEmpty(fi.get_Parameter(ShopParams.SizeGuid)?.AsString()));
                        if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit did not accept the schedules.");
                    }
                    tg.Assimilate();
                }
            }
            finally { ScheduleBase.Close(b); }
            return (made, noData);
        }

        /// <summary>A line of the menu was chosen. The new schedule opens when the window is closed.</summary>
        public static void Make(UIDocument uidoc, string key, System.Windows.Window owner)
        {
            var (made, noData) = Run(uidoc.Document, key);
            if (made.Count == 0) { UI.Msg.Info(Lang.T("The project already has schedules for all parts."), null, owner); return; }
            var msg = Lang.T("Schedules added") + ":\n" + string.Join("\n", made.Select(v => "• " + v.Name)) + "\n\n" + Lang.T("They are ordinary Revit schedules: rename them, change columns, standards and names as you like.");
            if (noData > 0) msg += "\n\n" + Lang.T("Parts without data, made by the first versions of the plugin") + ": " + noData + ". " + Lang.T("Open their connections with Edit Connection and press Rebuild.");
            Log.Write("Schedules: " + msg.Replace("\n", " "));
            try { uidoc.RequestViewChange(made[0]); } catch (Exception ex) { Log.Write("Schedule not opened: " + ex.Message); }
            UI.Msg.Info(msg, null, owner);
        }

        /// <summary>The schedules on one sheet as a picture next to the log.</summary>
        static void Picture(Document doc, List<ViewSchedule> all)
        {
            try
            {
                ViewSheet sheet;
                using (var t = new Transaction(doc, "sheet"))
                {
                    SelfTest.Quiet(t); t.Start(); sheet = ViewSheet.Create(doc, ElementId.InvalidElementId); double y = 0;
                    foreach (var v in all) { var on = ScheduleSheetInstance.Create(doc, sheet.Id, v.Id, new XYZ(0, y, 0)); doc.Regenerate(); var b = on.get_BoundingBox(sheet); Log.Write($"SCHEDTEST {v.Name}: {U.F(Math.Round(U.Mm(b.Max.X - b.Min.X)))} mm wide"); y -= b.Max.Y - b.Min.Y + U.Ft(8); }
                    t.Commit();
                }
                var path = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Log.PathName), "schedules"); System.IO.Directory.CreateDirectory(path);
                foreach (var f in System.IO.Directory.GetFiles(path, "*.png")) System.IO.File.Delete(f);
                var opt = new ImageExportOptions { ExportRange = ExportRange.SetOfViews, FilePath = System.IO.Path.Combine(path, "s"), HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ZoomType = ZoomFitType.FitToPage, PixelSize = 1600 };
                opt.SetViewsAndSheets(new List<ElementId> { sheet.Id }); doc.ExportImage(opt);
                foreach (var f in System.IO.Directory.GetFiles(path, "*.png")) System.IO.File.Move(f, System.IO.Path.Combine(path, "sheet.png"));
            }
            catch (Exception ex) { Log.Write("SCHEDTEST picture: " + ex); }
        }

        static void Cells(ViewSchedule v, int max)
        {
            var h = v.GetTableData().GetSectionData(SectionType.Header);
            for (int r = h.FirstRowNumber; r <= h.LastRowNumber; r++) Log.Write($"SCHEDTEST {v.Name} head | " + string.Join(" | ", Enumerable.Range(h.FirstColumnNumber, h.NumberOfColumns).Select(c => v.GetCellText(SectionType.Header, r, c))));
            var s = v.GetTableData().GetSectionData(SectionType.Body);
            for (int r = s.FirstRowNumber; r <= Math.Min(s.LastRowNumber, max); r++)
                Log.Write($"SCHEDTEST {v.Name} | " + string.Join(" | ", Enumerable.Range(s.FirstColumnNumber, s.NumberOfColumns).Select(c => v.GetCellText(SectionType.Body, r, c))));
        }

        /// <summary>What the user's own schedules of framing and connections show of the parts.</summary>
        static void Foreign(Document doc, List<ConnectionRecord> recs)
        {
            var kind = new Dictionary<long, string>();
            foreach (var r in recs) foreach (var fi in r.Parts.Select(doc.GetElement).OfType<FamilyInstance>()) if (KindOf(fi, r) is string k) kind[Ids.Value(fi.Id)] = k + " (" + fi.Symbol.FamilyName + ")";
            foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>().Where(v => !v.IsTemplate && !v.IsTitleblockRevisionSchedule
                && (v.Definition.CategoryId == new ElementId(BuiltInCategory.OST_StructuralFraming) || v.Definition.CategoryId == new ElementId(BuiltInCategory.OST_StructConnections))).ToList())
                try
                {
                    var shown = new FilteredElementCollector(doc, v.Id).WhereElementIsNotElementType().ToElementIds();
                    Log.Write($"SCHEDTEST foreign '{v.Name}': {shown.Count} elements, " + string.Join(", ", shown.GroupBy(i => kind.TryGetValue(Ids.Value(i), out var k) ? k : "not ours").Select(g => g.Key + " " + g.Count()))
                        + " | of ours in the model: " + string.Join(", ", kind.Values.GroupBy(k => k).Select(g => g.Key + " " + g.Count())));
                    if (shown.Any(i => kind.ContainsKey(Ids.Value(i)))) Cells(v, 30);
                }
                catch (Exception ex) { Log.Write($"SCHEDTEST foreign '{v.Name}': {ex.Message}"); }
        }

        /// <summary>Developer command "SchedulesTest" (command file): builds the last connections anew, reads the user's own schedules, adds all of the
        /// plugin, writes the cells to the log and rolls everything back.</summary>
        public static Result Test(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; var recs = ConnectionStore.All(doc); bool quiet = Flow.Quiet; Flow.Quiet = true;
            using (new Unattended(ui))
            using (var tg = new TransactionGroup(doc, "Ook schedules test"))
            {
                tg.Start();
                try
                {
                    if (recs.Count == 0) SelfTest.Samples(ui);
                    else foreach (var was in Enumerable.Reverse(recs).Where(r => r.Members.All(m => doc.GetElement(m) != null)).GroupBy(r => r.Kind).Select(g => g.First()).Take(4).ToList())
                        try { Flow.Run(doc, Registry.Types[was.Kind], was.Members.Select(doc.GetElement).ToList(), new ParamSet(was.Params), was, "rebuild"); } catch (Exception ex) { Log.Write("SCHEDTEST not rebuilt: " + ex.Message); }
                    recs = ConnectionStore.All(doc);
                    using (var t = new Transaction(doc, "values")) { SelfTest.Quiet(t); t.Start(); foreach (var r in recs) ShopParams.Fill(doc, r); t.Commit(); }
                    Foreign(doc, recs);
                    foreach (var o in Offers(doc)) Log.Write($"SCHEDTEST menu: {o.Key} | {o.Label} | {o.Enabled}");
                    var all = new List<ViewSchedule>();
                    foreach (var key in new[] { Bolts, Plates, Angles, Each, Welds }) try { all.AddRange(Run(doc, key, true).made); } catch (Exception ex) { Log.Write($"SCHEDTEST {key} FAILED: {ex}"); }
                    foreach (var v in all) Cells(v, 25);
                    Picture(doc, all);
                    using (var t = new Transaction(doc, "rename")) { SelfTest.Quiet(t); t.Start(); foreach (var v in all) v.Name = "renamed " + v.Name; t.Commit(); }
                    foreach (var o in Offers(doc)) Log.Write($"SCHEDTEST menu after renaming: {o.Key} | {o.Label} | {o.Enabled}");
                }
                catch (Exception ex) { Log.Write("SCHEDTEST failed: " + ex); }
                finally { Flow.Quiet = quiet; Flow.Warnings.Clear(); tg.RollBack(); }
            }
            return Result.Succeeded;
        }
    }
}
