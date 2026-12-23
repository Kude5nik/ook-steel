using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;

namespace Ook.Steel.Core
{
    /// <summary>One schedule of the button: what it lists and the wording of its parts.</summary>
    public class SchedulePlan
    {
        public string Kind, Title;                     // Kind: English constant, Title: name of the schedule in the project
        public bool Make, Exists;                      // Exists: a schedule with this name is in the project and is left alone
        public string Standard = "", Prefix;           // Prefix: name before the size ("—", "PL ", "Bolt M"); null when the names have no size (welds)
        public string Standard0 = "", Prefix0;         // as found in the project: only a changed text is written
        public string Example = "";                    // size in a name, for the sample in the window
        public List<string> Standards = new List<string>();
        public List<FamilyInstance> Parts = new List<FamilyInstance>();
    }

    /// <summary>Button "Schedules" (Pavel 2026-12-23): ready schedules of plates, bolts, angles and welds. Standards and names can be changed for all
    /// parts of the project at once, and any parameter of the project can be added as a column.</summary>
    public static class Schedules
    {
        public const string Plates = "Plates", Bolts = "Bolts", Angles = "Angles", Welds = "Welds";
        static readonly string[] Kinds = { Plates, Bolts, Angles, Welds };

        static string KindOf(FamilyInstance fi, ConnectionRecord r) =>
            Probe.IsPlate(fi) ? Plates : Probe.IsBolt(fi) ? Bolts : Probe.IsWeld(fi) ? Welds : fi.Location is LocationCurve && !r.Members.Contains(fi.Id) ? Angles : null;

        static BuiltInCategory Cat(string kind) => kind == Plates || kind == Angles ? BuiltInCategory.OST_StructuralFraming : BuiltInCategory.OST_StructConnections;

        /// <summary>Standard or name of a part: a type value, or a value of the placed part when the project keeps it there.</summary>
        static Parameter Wording(FamilyInstance fi, Guid g) => fi.Symbol.get_Parameter(g) ?? fi.get_Parameter(g);
        static string TextOf(FamilyInstance fi, Guid g) => Wording(fi, g)?.AsString() ?? "";

        /// <summary>"PL 20" → "PL ", "20"; "Bolt M20" → "Bolt M", "20"; no digit → null.</summary>
        internal static (string prefix, string size)? Split(string name)
        {
            int i = (name ?? "").IndexOfAny("0123456789".ToCharArray());
            return i < 0 ? ((string, string)?)null : (name.Substring(0, i), name.Substring(i));
        }

        static string Most(IEnumerable<string> texts) => texts.Where(t => !string.IsNullOrEmpty(t)).GroupBy(t => t).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key;

        internal static List<SchedulePlan> Read(Document doc, List<ConnectionRecord> recs)
        {
            var names = new HashSet<string>(new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Select(v => v.Name), StringComparer.CurrentCultureIgnoreCase);
            var res = Kinds.Select(k => new SchedulePlan { Kind = k, Title = "Ook " + Lang.T(k) }).ToList();
            foreach (var r in recs)
                foreach (var fi in r.Parts.Select(doc.GetElement).OfType<FamilyInstance>())
                    if (KindOf(fi, r) is string k) res.First(p => p.Kind == k).Parts.Add(fi);
            foreach (var p in res)
            {
                p.Exists = names.Contains(p.Title); p.Make = !p.Exists && p.Parts.Count > 0;
                // a blind bolt keeps its own name and standard
                var parts = p.Parts.Where(fi => !BlindBolt.Is(fi.Symbol)).ToList();
                var std = parts.Select(fi => TextOf(fi, FamilyService.StandardGuid)).ToList();
                string def = p.Kind == Plates ? "EN 10029" : p.Kind == Bolts ? "EN ISO 4014" : p.Kind == Angles ? AngleFamily.EnStandard : Geometry.Place.WeldStandard;
                p.Standard = p.Standard0 = Most(std) ?? def;
                p.Standards = new[] { p.Standard, def }.Concat(std.Where(s => s != "").Distinct()).Distinct().ToList();
                if (p.Kind == Welds) continue;
                var split = parts.Select(fi => Split(TextOf(fi, FamilyService.NameGuid))).Where(s => s.HasValue).Select(s => s.Value).ToList();
                p.Prefix = p.Prefix0 = split.Count > 0 ? split.GroupBy(s => s.prefix).OrderByDescending(g => g.Count()).First().Key : p.Kind == Plates ? "—" : p.Kind == Bolts ? Lang.T("Bolt") + " M" : "L";
                p.Example = split.Count > 0 ? split[0].size : p.Kind == Angles ? "100x10" : "20";
            }
            return res;
        }

        /// <summary>Parameters of the project that can be further columns: shared and project parameters plus Mark and Comments. Revit tells them only for a
        /// schedule that exists, so one is made and rolled back.</summary>
        internal static List<string> MoreColumns(Document doc)
        {
            var res = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
            using (var t = new Transaction(doc, "Ook: columns"))
            {
                t.Start();
                foreach (var c in new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructConnections })
                {
                    var d = ViewSchedule.CreateSchedule(doc, new ElementId(c)).Definition;
                    var own = Own(doc);
                    foreach (var f in d.GetSchedulableFields()) if (IsMore(f, own)) res.Add(f.GetName(doc));
                }
                t.RollBack();
            }
            return res.ToList();
        }

        /// <summary>Parameters that are columns anyway.</summary>
        static HashSet<long> Own(Document doc) => new HashSet<long>(new[] { FamilyService.StandardGuid, FamilyService.NameGuid, ShopParams.SizeGuid, ShopParams.MassGuid, ShopParams.TotalGuid }
            .Select(g => SharedParameterElement.Lookup(doc, g)).Where(s => s != null).Select(s => Ids.Value(s.Id)));

        static bool IsMore(SchedulableField f, HashSet<long> own)
        {
            if (f.FieldType != ScheduleFieldType.Instance && f.FieldType != ScheduleFieldType.ElementType) return false;
            long id = Ids.Value(f.ParameterId);
            return id > 0 ? !own.Contains(id) : id == (long)BuiltInParameter.ALL_MODEL_MARK || id == (long)BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS;
        }

        /// <summary>Writes the changed standards and names to the parts. Returns the parts whose values are read-only.</summary>
        internal static int Apply(SchedulePlan p)
        {
            int locked = 0;
            foreach (var g in p.Parts.Where(fi => !BlindBolt.Is(fi.Symbol)).GroupBy(fi => Ids.Value(fi.Symbol.Id)))
                foreach (var fi in g)
                {
                    bool perPart = false;
                    void Write(Guid id, Func<string, string> text)
                    {
                        var q = Wording(fi, id); if (q == null) return;
                        perPart |= fi.Symbol.get_Parameter(id) == null;
                        var was = q.AsString() ?? ""; var now = text(was); if (now == was) return;
                        if (q.IsReadOnly) locked++; else q.Set(now);
                    }
                    if (p.Standard != p.Standard0) Write(FamilyService.StandardGuid, was => p.Standard);
                    if (p.Prefix != p.Prefix0) Write(FamilyService.NameGuid, was => Split(was) is (string, string) s ? p.Prefix + s.Item2 : was);
                    if (!perPart) break;     // type values: one part of the type is enough
                }
            return locked;
        }

        /// <summary>New schedule: standard, name, size, count, mass each and total; for welds the length instead of the count. The parts are found by
        /// "Ook Size", which only parts of the plugin have, so other plates, beams and bolts of the project stay out.</summary>
        internal static ViewSchedule Create(Document doc, SchedulePlan p, ICollection<string> more)
        {
            var v = ViewSchedule.CreateSchedule(doc, new ElementId(Cat(p.Kind))); v.Name = p.Title; var d = v.Definition;
            var all = d.GetSchedulableFields().ToList(); var own = Own(doc);
            ScheduleField Add(Guid g, string head)
            {
                var spe = SharedParameterElement.Lookup(doc, g); var f = spe == null ? null : all.FirstOrDefault(x => x.ParameterId == spe.Id);
                if (f == null) { Log.Write($"Schedule {p.Title}: no field for {head}"); return null; }
                var r = d.AddField(f); r.ColumnHeading = Lang.T(head); return r;
            }
            void Total(ScheduleField f) { if (f != null && f.CanTotal()) f.DisplayType = ScheduleFieldDisplayType.Totals; }

            var std = Add(FamilyService.StandardGuid, "Standard"); var name = Add(FamilyService.NameGuid, "Name"); var size = Add(ShopParams.SizeGuid, "Size, mm") ?? throw new OokException("The parameter Ook Size could not be added to this project.");
            var cls = p.Kind == Bolts ? Add(ShopParams.ClassGuid, "Class") : null;
            if (p.Kind == Welds) Total(Add(ShopParams.LengthGuid, "Total length"));
            else
            {
                var n = all.FirstOrDefault(f => f.FieldType == ScheduleFieldType.Count); if (n != null) { var f = d.AddField(n); f.ColumnHeading = Lang.T("Count"); Total(f); }
                Add(ShopParams.MassGuid, "Mass each");
            }
            Total(Add(ShopParams.TotalGuid, "Total mass"));
            var extra = new List<ScheduleField>();
            foreach (var f in all.Where(f => IsMore(f, own) && more.Contains(f.GetName(doc))).GroupBy(f => f.GetName(doc)).Select(g => g.First()))
                try { extra.Add(d.AddField(f)); } catch (Autodesk.Revit.Exceptions.ArgumentException) { }     // already a column: class of the bolts, length of the welds

            void Filter(ScheduleFilterType how, string text) => d.AddFilter(text == null ? new ScheduleFilter(size.FieldId, how) : new ScheduleFilter(size.FieldId, how, text));
            if (p.Kind == Plates) { Filter(ScheduleFilterType.Contains, "x"); Filter(ScheduleFilterType.NotContains, "L="); }
            else if (p.Kind == Angles) Filter(ScheduleFilterType.Contains, "L=");
            else if (p.Kind == Bolts) Filter(ScheduleFilterType.BeginsWith, "M");
            else { Filter(ScheduleFilterType.HasValue, null); Filter(ScheduleFilterType.NotBeginsWith, "M"); }

            d.IsItemized = false;
            // text columns of the user keep their rows apart (assembly marks, ship marks); Revit takes four sort columns
            foreach (var f in extra.Where(f => f.GetSpecTypeId() == SpecTypeId.String.Text).Take(cls == null ? 2 : 1).Concat(new[] { name, size, cls }).Where(f => f != null).Take(4))
                d.AddSortGroupField(new ScheduleSortGroupField(f.FieldId));
            d.ShowGrandTotal = true; d.ShowGrandTotalTitle = true;
            return v;
        }

        /// <summary>Everything after the window: values of all parts, wording, schedules. Own transactions in one undo step.</summary>
        internal static (List<ViewSchedule> made, int noData, int locked) Run(Document doc, List<ConnectionRecord> recs, List<SchedulePlan> plans, ICollection<string> more, bool quiet = false)
        {
            var made = new List<ViewSchedule>(); int noData = 0, locked = 0;
            using (var tg = new TransactionGroup(doc, "Ook: schedules"))
            {
                tg.Start(); ShopParams.Ensure(doc);
                using (var t = new Transaction(doc, "Ook: schedules"))
                {
                    if (quiet) SelfTest.Quiet(t);
                    t.Start();
                    foreach (var r in recs) ShopParams.Fill(doc, r);
                    foreach (var p in plans) locked += Apply(p);
                    doc.Regenerate();
                    foreach (var p in plans.Where(p => p.Make && !p.Exists)) made.Add(Create(doc, p, more));
                    noData = plans.SelectMany(p => p.Parts).Count(fi => string.IsNullOrEmpty(fi.get_Parameter(ShopParams.SizeGuid)?.AsString()));
                    if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit did not accept the schedules.");
                }
                tg.Assimilate();
            }
            return (made, noData, locked);
        }

        public static Result Command(UIApplication ui)
        {
            var uidoc = ui.ActiveUIDocument; var doc = uidoc.Document;
            try
            {
                if (doc.IsFamilyDocument) throw new OokException("Open a project: this tool does not work in the family editor.");
                var recs = ConnectionStore.All(doc);
                if (recs.Count == 0) { Msg.Info(Lang.T("There are no Ook connections in the model yet. Create one with Beam to Column first.")); return Result.Cancelled; }
                var plans = Read(doc, recs); var w = new SchedulesWindow(plans, MoreColumns(doc));
                if (w.ShowDialog() != true) return Result.Cancelled;
                var (made, noData, locked) = Run(doc, recs, plans, w.More);
                var msg = made.Count > 0 ? Lang.T("Schedules created") + ":\n" + string.Join("\n", made.Select(v => "• " + v.Name)) : Lang.T("Standards and names are updated.");
                if (made.Count > 0) msg += "\n\n" + Lang.T("Columns, headings and sorting can be changed in Revit as usual. The plugin does not touch the schedules again.");
                if (noData > 0) msg += "\n\n" + Lang.T("Parts without data, made by the first versions of the plugin") + ": " + noData + ". " + Lang.T("Open their connections with Edit Connection and press OK.");
                if (locked > 0) msg += "\n\n" + Lang.T("Values that cannot be changed in this project (read-only)") + ": " + locked;
                Log.Write("Schedules: " + msg.Replace("\n", " "));
                if (made.Count > 0) try { uidoc.ActiveView = made[0]; } catch (Exception ex) { Log.Write("Schedule not opened: " + ex.Message); }
                Msg.Info(msg);
                return Result.Succeeded;
            }
            catch (OokException ex) { Msg.Error(Lang.T(ex.Message)); return Result.Failed; }
            catch (Exception ex) { Log.Write("Schedules: " + ex); Msg.Error(Lang.T("Unexpected error") + ": " + ex.Message); return Result.Failed; }
        }

        /// <summary>Developer command "SchedulesTest" (command file): makes the four schedules with a changed wording and two more columns, writes their
        /// cells to the log and rolls everything back.</summary>
        public static Result Test(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; var recs = ConnectionStore.All(doc);
            using (var tg = new TransactionGroup(doc, "Ook schedules test"))
            {
                tg.Start();
                try
                {
                    var plans = Read(doc, recs); var more = MoreColumns(doc);
                    Log.Write("SCHEDTEST columns offered: " + string.Join("; ", more));
                    foreach (var p in plans)
                    {
                        Log.Write($"SCHEDTEST {p.Title}: {p.Parts.Count} parts, standard '{p.Standard}', prefix '{p.Prefix}', offers {string.Join(" | ", p.Standards)}");
                        p.Title += " TEST"; p.Exists = false; p.Make = true; p.Standard = "TEST " + p.Kind; if (p.Prefix != null) p.Prefix = "T-" + p.Prefix;
                    }
                    var (made, noData, locked) = Run(doc, recs, plans, new[] { ShopParams.MarkName, ShopParams.RoleName }, true);
                    Log.Write($"SCHEDTEST made {made.Count}, parts without data {noData}, read-only {locked}");
                    foreach (var v in made)
                    {
                        doc.Regenerate(); var s = v.GetTableData().GetSectionData(SectionType.Body);
                        for (int r = s.FirstRowNumber; r <= Math.Min(s.LastRowNumber, 25); r++)
                            Log.Write($"SCHEDTEST {v.Name} | " + string.Join(" | ", Enumerable.Range(s.FirstColumnNumber, s.NumberOfColumns).Select(c => v.GetCellText(SectionType.Body, r, c))));
                    }
                }
                catch (Exception ex) { Log.Write("SCHEDTEST failed: " + ex); }
                finally { tg.RollBack(); }
            }
            return Result.Succeeded;
        }
    }
}
