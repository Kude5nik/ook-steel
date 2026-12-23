using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.Core.Families
{
    /// <summary>Developer command "FamilyEnglish" (run in Revit 2022, the oldest version): gives the embedded families English parameter, type and
    /// material names and saves them to the folder "english" next to the log; from there they go to Resources. Nothing is saved when a value,
    /// a link or a volume differs from the original. The angle families keep one type, the others are made from the EN table.</summary>
    public static class FamilyEnglish
    {
        static void Line(string s) => Log.Write("ENGLISH " + s);

        class Overwrite : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool inUse, out bool overwrite) { overwrite = true; return true; }
            public bool OnSharedFamilyFound(Family f, bool inUse, out FamilySource source, out bool overwrite) { source = FamilySource.Family; overwrite = true; return true; }
        }

        static void Do(Document d, string what, Action a)
        {
            using (var t = new Transaction(d, what))
            {
                SelfTest.Quiet(t); t.Start(); a(); d.Regenerate();
                if (t.Commit() != TransactionStatus.Committed) throw new OokException(what + ": rolled back");
            }
        }

        /// <summary>What is drawn in a detail family.</summary>
        static void Dump(Document fd)
        {
            Line($"{fd.Title}: {fd.OwnerFamily.FamilyPlacementType}, category {fd.OwnerFamily.FamilyCategory?.Name}");
            foreach (FamilyParameter p in fd.FamilyManager.Parameters) Line($"  parameter '{p.Definition.Name}' {(p.IsInstance ? "instance" : "type")} {p.StorageType} [{p.Formula}] {fd.FamilyManager.CurrentType?.AsValueString(p)}, {p.AssociatedParameters.Size} link(s)");
            foreach (var e in new FilteredElementCollector(fd).WhereElementIsNotElementType().Where(e => e is CurveElement || e is FilledRegion || e is FamilyInstance || e is ReferencePlane || e is Dimension || e is Group))
            {
                string s = e is CurveElement c ? $"{c.LineStyle?.Name} {Log.P(c.GeometryCurve.IsBound ? c.GeometryCurve.GetEndPoint(0) : null)} .. {Log.P(c.GeometryCurve.IsBound ? c.GeometryCurve.GetEndPoint(1) : null)} {c.GeometryCurve.GetType().Name}"
                    : e is FilledRegion r ? $"mask {r.IsMasking}, " + string.Join(" | ", r.GetBoundaries().SelectMany(l => l).Select(l => Log.P(l.GetEndPoint(0))))
                    : e is FamilyInstance i ? $"{i.Symbol.FamilyName} : {i.Symbol.Name} at {Log.P((i.Location as LocationPoint)?.Point)}"
                    : e is ReferencePlane q ? $"'{q.Name}' {Log.P(q.BubbleEnd)} .. {Log.P(q.FreeEnd)}" : e is Dimension d ? $"label {(LabelOf(d))}, {d.ValueString}, equal {(d.NumberOfSegments > 1 ? d.AreSegmentsEqual.ToString() : "-")}" : e.Name;
                Line($"  {e.GetType().Name} {e.Id} {s}");
            }
        }
        static string LabelOf(Dimension d) { try { return d.FamilyLabel?.Definition.Name ?? "-"; } catch { return "-"; } }

        public static Result Run(UIApplication ui) => Run(ui, null);
        /// <param name="only">resource names; null: all</param>
        public static Result Run(UIApplication ui, string[] only)
        {
            var dir = Path.Combine(Path.GetDirectoryName(Log.PathName), "english"); Directory.CreateDirectory(dir);
            int bad = 0; bool keepNested = false;
            foreach (var res in only ?? new[] { "Plate", "Bolts", "AngleEqual", "AngleUnequal", "Cutter", "WeldBase", "BreakLine" })
            {
                keepNested = res == "Bolts";     // its nested families are linked through shared parameters, see Convert
            again:
                Document fd = null; var dst = Path.Combine(dir, res + ".rfa");
                try
                {
                    if (File.Exists(dst)) File.Delete(dst);
                    fd = ui.Application.OpenDocumentFile(FamilyService.ExtractResource(res + ".rfa", "src_" + res + ".rfa"));
                    // names and standards are typed in the project, not made by a formula (Pavel 2026-12-23)
                    if (res == "Plate" || res.StartsWith("Angle", StringComparison.Ordinal)) Do(fd, "free texts", () =>
                    {
                        foreach (var n in new[] { ParamNames.Standard, ParamNames.ProfileName, ParamNames.Profile, ParamNames.Description })
                            if (ParamNames.Get(fd.FamilyManager, n) is FamilyParameter q && q.IsDeterminedByFormula) { Line($"{res}: formula of '{n}' removed: {q.Formula}"); fd.FamilyManager.SetFormula(q, null); }
                    });
                    if (res == "BreakLine") Dump(fd);
                    // start values of a placed bolt, the same for all types: the plugin sets them for every bolt
                    if (res == "Bolts") foreach (var n in fd.FamilyManager.Types.Cast<FamilyType>().Select(t => t.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList())
                    {
                        Do(fd, "type", () => fd.FamilyManager.CurrentType = fd.FamilyManager.Types.Cast<FamilyType>().First(t => t.Name == n));
                        Do(fd, "start values", () => { foreach (var (q, v) in new[] { (ParamNames.Grip, U.Ft(50)), (ParamNames.BoltLength, U.Ft(150)), (ParamNames.BoltMass, 0.0) }) fd.FamilyManager.Set(ParamNames.Get(fd.FamilyManager, q), v); });
                    }
                    if (res.StartsWith("Angle", StringComparison.Ordinal)) OneAngle(fd, res == "AngleEqual");
                    var before = Snapshot(fd);
                    Convert(ui.Application, fd, false, keepNested);
                    bool ok = res != "Bolts" || FamilyProbe.SetSizes(fd, Line);
                    if (!ok) Line("Bolts: sizes are WRONG");
                    ok &= Same(res, before, Snapshot(fd));
                    if (res == "Plate") Do(fd, "texts", () =>
                    {
                        foreach (var t in fd.FamilyManager.Types.Cast<FamilyType>().ToList())
                        {
                            fd.FamilyManager.CurrentType = t;
                            fd.FamilyManager.Set(ParamNames.Get(fd.FamilyManager, ParamNames.Standard), FamilyService.PlateStandard);
                            Line($"plate type {t.Name}: " + string.Join("; ", new[] { ParamNames.ProfileName, ParamNames.Profile }.Select(n => n + " = " + (ParamNames.Get(fd.FamilyManager, n) is FamilyParameter q ? t.AsString(q) : "-"))));
                            fd.FamilyManager.Set(ParamNames.Get(fd.FamilyManager, ParamNames.Description), "Hot-rolled steel plate");
                        }
                    });
                    if (res == "Bolts") BlindBolt.AddSwitch(fd);
                    // the two texts of schedules live in the bolt family itself, with the GUIDs of plates and angles, so that a bolt stands in every schedule
                    // that asks for them and a weld does not
                    if (res == "Bolts") foreach (var (g, n) in new[] { (FamilyService.StandardGuid, ParamNames.Standard), (FamilyService.NameGuid, ParamNames.ProfileName) })
                    {
                        // a nested family keeps the definition under its old name, and Revit would give the new parameter that name
                        if (SharedParameterElement.Lookup(fd, g) is SharedParameterElement old && old.Name != n)
                        {
                            var held = new FilteredElementCollector(fd).OfClass(typeof(Family)).Cast<Family>().Where(f => Elements(fd, f).Any(e => e.get_Parameter(g) != null)).Select(f => f.Name).ToList();
                            string was = old.Name; if (held.Count > 0) throw new OokException($"'{was}' is still in {string.Join(", ", held)}");
                            var kept = Snapshot(fd); int gone = 0;
                            // the snapshot ends on the last type and is rolled back: without a type set anew its sizes would go into another type
                            Do(fd, "current type", () => fd.FamilyManager.CurrentType = fd.FamilyManager.Types.Cast<FamilyType>().First(t => t.Name == "M24"));
                            Do(fd, "current type", () => fd.FamilyManager.CurrentType = fd.FamilyManager.Types.Cast<FamilyType>().First(t => t.Name == "M20"));
                            Do(fd, "drop old definition", () => gone = fd.Delete(old.Id).Count);
                            Line($"Bolts: definition '{was}' removed, {gone} element(s)");
                            if (!Same("Bolts without " + was, kept, Snapshot(fd))) throw new OokException($"the bolt changed without '{was}'");
                        }
                        WithDefinition(ui.Application, n, SpecTypeId.String.Text, g, def => Do(fd, "schedule text", () => fd.FamilyManager.AddParameter(def, GroupTypeId.IdentityData, false)));
                        var made = fd.FamilyManager.get_Parameter(g); if (made?.Definition.Name != n) throw new OokException($"schedule text '{n}' is '{made?.Definition.Name}'"); Line($"Bolts: shared parameter '{n}' added");
                    }
                    if (res == "Bolts") Do(fd, "references", () =>
                    {
                        // dimensions hold on to the axes of the bolt: both centre planes have to be references of their kind
                        foreach (var rp in new FilteredElementCollector(fd).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>())
                        {
                            var q = rp.get_Parameter(BuiltInParameter.ELEM_REFERENCE_NAME); int was = q?.AsInteger() ?? -1; int want = rp.Name == "Center (Left/Right)" ? 1 : rp.Name == "Center (Front/Back)" ? 4 : was;
                            if (q != null && !q.IsReadOnly && want != was) q.Set(want);
                            Line($"Bolts: plane '{rp.Name}' normal {Log.P(rp.Normal)} at {Log.P(rp.BubbleEnd)}, reference {was} -> {q?.AsInteger()}");
                        }
                    });
                    if (!ok && !keepNested)
                    {
                        // once more from the start: the shared parameters inside the nested families keep their names (nobody sees them in a project)
                        Line(res + ": again, nested shared parameters stay as they are"); fd.Close(false); fd = null; keepNested = true; goto again;
                    }
                    if (!ok) { bad++; Line(res + " NOT saved"); continue; }
                    fd.SaveAs(dst, new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1, Compact = true });
                    Line($"{res} saved: {dst}");
                }
                catch (Exception ex) { bad++; Line(res + " FAILED: " + ex); }
                finally { try { fd?.Close(false); } catch { } }
            }
            try { InNewProject(ui.Application, dir); } catch (Exception ex) { bad++; Line("new project: " + ex); }
            Line(bad == 0 ? "done, all right" : $"done, {bad} PROBLEM(S)");
            return bad == 0 ? Result.Succeeded : Result.Failed;
        }

        // ---------- conversion ----------
        /// <summary>nested: shared parameters of a nested family become ordinary ones, so that they do not meet those of the host family.</summary>
        static void Convert(Application app, Document fd, bool nested, bool keepNested)
        {
            var fm = fd.FamilyManager;
            var inner = new FilteredElementCollector(fd).OfClass(typeof(Family)).Cast<Family>().Where(f => f.IsEditable && !string.IsNullOrEmpty(f.Name)).ToList();
            // the bolt (keepNested): its shared parameters become ordinary ones and the definitions inside the nested families stay untouched. Making them
            // anew under English names deletes the links. What schedules need comes from the project (ShopParams), the same way for bolts and welds.
            var links = inner.ToDictionary(f => f.Id, f => Links(fd, f, keepNested));
            foreach (var nf in inner) Nested(app, fd, nf, keepNested, links[nf.Id]);
            foreach (var p in fm.Parameters.Cast<FamilyParameter>().Where(p => ParamNames.HasCyrillic(p.Definition.Name) && !BuiltIn(p)).ToList())
            {
                string old = p.Definition.Name, en = ParamNames.English(old); bool shared = p.IsShared, inst = p.IsInstance;
                if (nested && shared && keepNested) { en = InnerText(p); if (en == null) continue; }
                if (en == null) { Line($"{fd.Title}: LEFT parameter '{old}'"); continue; }
                if (!shared) Do(fd, "rename", () => fm.RenameParameter(p, en));
                else if (nested) Do(fd, "rename", () => fm.ReplaceParameter(p, en, p.Definition.GetGroupTypeId(), inst));
                else if (keepNested) Do(fd, "rename", () => fm.ReplaceParameter(p, en = Inner(old, en), p.Definition.GetGroupTypeId(), inst));
                else Shared(app, fd, p, en);
                Line($"{fd.Title}: parameter '{old}' -> '{en}'{(shared ? " (shared)" : "")}");
            }
            foreach (var n in fm.Types.Cast<FamilyType>().Select(t => t.Name).Where(ParamNames.HasCyrillic).ToList())
            {
                string en = ParamNames.English(n) ?? n.Replace('х', 'x').Replace('М', 'M');
                if (ParamNames.HasCyrillic(en)) { Line($"{fd.Title}: LEFT type '{n}'"); continue; }
                Do(fd, "rename type", () => { fm.CurrentType = fm.Types.Cast<FamilyType>().First(t => t.Name == n); fm.RenameCurrentType(en); });
                Line($"{fd.Title}: type '{n}' -> '{en}'");
            }
            foreach (var e in new FilteredElementCollector(fd).OfClass(typeof(Material)).Concat(new FilteredElementCollector(fd).OfClass(typeof(ReferencePlane))).Where(e => ParamNames.HasCyrillic(e.Name)).ToList())
            {
                string old = e.Name, en = ParamNames.English(old), kind = e.GetType().Name;
                if (en == null) { Line($"{fd.Title}: LEFT {kind} '{old}'"); continue; }
                try { Do(fd, "rename element", () => e.Name = en); Line($"{fd.Title}: {kind} '{old}' -> '{en}'"); }
                catch (Exception ex) { Line($"{fd.Title}: LEFT {kind} '{old}': {ex.Message}"); }
            }
            // subcategories made by hand would be loaded into the project; Revit cannot rename them by the API
            var cat = fd.OwnerFamily.FamilyCategory;
            if (cat != null) foreach (Category c in cat.SubCategories) if (Ids.Value(c.Id) > 0 && ParamNames.HasCyrillic(c.Name)) Line($"{fd.Title}: LEFT subcategory '{c.Name}'");
        }

        /// <summary>The two texts of schedules: the host bolt has its own, so inside its nested families they become ordinary parameters.</summary>
        static string InnerText(FamilyParameter p) => p.IsShared ? InnerText(p.GUID) : null;
        static string InnerText(Guid g) => g == FamilyService.StandardGuid ? "Inner Standard" : g == FamilyService.NameGuid ? "Inner Name" : null;

        /// <summary>Names inside the bolt family that must not look like the schedule parameters of the project.</summary>
        static string Inner(string old, string en) => old == "Рзм.Длина" ? ParamNames.ShankLength : old == "Мрк.МаркаКонструкции" ? "Inner Mark" : old == "Мтрл.КлассПрочности" ? ParamNames.BoltGrade : en;

        static bool BuiltIn(FamilyParameter p) => p.Definition is InternalDefinition d && d.BuiltInParameter != BuiltInParameter.INVALID;

        /// <summary>Same GUID, English name. ReplaceParameter does nothing when the GUID is the same, so it goes through an ordinary parameter, and the
        /// old shared definition is deleted between the steps (Revit would take its name again).</summary>
        static void Shared(Application app, Document fd, FamilyParameter p, string en)
        {
            var guid = p.GUID; var type = p.Definition.GetDataType(); var group = p.Definition.GetGroupTypeId(); bool inst = p.IsInstance;
            WithDefinition(app, en, type, guid, def =>
            {
                FamilyParameter tmp = null;
                Do(fd, "to family parameter", () => tmp = fd.FamilyManager.ReplaceParameter(p, "ook_tmp", group, inst));
                Do(fd, "drop old definition", () => { var s = SharedParameterElement.Lookup(fd, guid); if (s != null) fd.Delete(s.Id); });
                FamilyParameter made = null;
                Do(fd, "to shared parameter", () => made = fd.FamilyManager.ReplaceParameter(fd.FamilyManager.get_Parameter("ook_tmp"), def, group, inst));
                if (made.Definition.Name != en || !made.IsShared || made.GUID != guid) throw new OokException($"shared parameter is '{made.Definition.Name}' {(made.IsShared ? made.GUID.ToString() : "not shared")} instead of '{en}' {guid}");
            });
        }

        /// <summary>Shared parameter definition with a given GUID from a temporary file; the file of the user is set again.</summary>
        static void WithDefinition(Application app, string name, ForgeTypeId type, Guid guid, Action<ExternalDefinition> use)
        {
            var file = Path.Combine(Path.GetTempPath(), "ook-english.txt"); string user = null;
            try
            {
                try { user = app.SharedParametersFilename; } catch { }
                File.WriteAllText(file, ""); app.SharedParametersFilename = file;
                var def = (ExternalDefinition)app.OpenSharedParameterFile().Groups.Create("Ook").Definitions.Create(new ExternalDefinitionCreationOptions(name, type) { GUID = guid });
                use(def);
            }
            finally { try { if (user != null) app.SharedParametersFilename = user; } catch (Exception ex) { Line("shared parameter file not restored: " + ex.Message); } }
        }

        class Link { public ElementId Id; public string Name, Assoc; public Guid? Guid; public object Val; }

        /// <summary>Links and own values of the parameters of a nested family that change their names or are shared: Revit finds them by name after
        /// loading and would lose them.</summary>
        static List<Link> Links(Document fd, Family nf, bool shared)
        {
            var keep = new List<Link>(); var fm = fd.FamilyManager;
            foreach (var e in Elements(fd, nf))
                foreach (Parameter p in e.Parameters)
                {
                    if (p.Definition is InternalDefinition d && d.BuiltInParameter != BuiltInParameter.INVALID) continue;
                    bool guid = shared && p.IsShared; string en = guid && InnerText(p.GUID) is string t ? t : ParamNames.English(p.Definition.Name);
                    if (guid && en == InnerText(p.GUID)) guid = false;    // found by its new name
                    if (!guid && !ParamNames.HasCyrillic(p.Definition.Name) && en == p.Definition.Name) continue;
                    keep.Add(new Link { Id = e.Id, Name = en ?? p.Definition.Name, Guid = guid ? p.GUID : (Guid?)null, Assoc = Assoc(fm, p),
                        Val = p.IsReadOnly ? null : p.StorageType == StorageType.Double ? p.AsDouble() : p.StorageType == StorageType.Integer ? p.AsInteger() : p.StorageType == StorageType.String ? p.AsString() : (object)null });
                }
            return keep;
        }
        static List<Element> Elements(Document fd, Family nf) =>
            FamilyService.Symbols(nf).Cast<Element>().Concat(new FilteredElementCollector(fd).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(i => i.Symbol.Family.Id == nf.Id)).ToList();

        static void Nested(Application app, Document fd, Family nf, bool keepShared, List<Link> keep)
        {
            string name = nf.Name; var nd = fd.EditFamily(nf);
            try
            {
                var pars = nd.FamilyManager.Parameters.Cast<FamilyParameter>().Where(p => !BuiltIn(p) && !(keepShared && p.IsShared)).Select(p => p.Definition.Name).Where(ParamNames.HasCyrillic).ToList();
                bool inside = pars.Count > 0 || nd.FamilyManager.Types.Cast<FamilyType>().Any(t => ParamNames.HasCyrillic(t.Name));
                if (!inside && !keepShared && !ParamNames.HasCyrillic(name)) return;
                var fm = fd.FamilyManager;
                if (pars.Count > 0 || inside || keepShared && keep.Count > 0)
                {
                    Convert(app, nd, true, keepShared);
                    Do(fd, "nested types", () => { foreach (var s in FamilyService.Symbols(nf)) if (ParamNames.HasCyrillic(s.Name) && ParamNames.English(s.Name) is string en) s.Name = en; });
                    nd.LoadFamily(fd, new Overwrite());
                    Do(fd, "links of " + name, () =>
                    {
                        foreach (var k in keep)
                        {
                            var e = fd.GetElement(k.Id); var q = k.Guid is Guid g ? e?.get_Parameter(g) : e?.LookupParameter(k.Name); string to = k.Assoc == null ? null : ParamNames.English(k.Assoc) ?? k.Assoc;
                            if (q == null) { Line($"{name}: no '{k.Name}' after loading"); continue; }
                            try
                            {
                                if (to != null) { if (fm.get_Parameter(to) == null) to = k.Assoc; if (Assoc(fm, q) != to) { fm.AssociateElementParameterToFamilyParameter(q, fm.get_Parameter(to)); Line($"{name}: '{k.Name}' linked to '{to}' again"); } }
                                else if (!q.IsReadOnly && k.Val is double d) q.Set(d);
                                else if (!q.IsReadOnly && k.Val is int i) q.Set(i);
                                else if (!q.IsReadOnly && k.Val is string s) q.Set(s);
                            }
                            catch (Exception ex) { Line($"{name}: '{k.Name}' <- {k.Assoc ?? "value"}: {ex.Message} (can {fm.CanElementParameterBeAssociated(q)}, read-only {q.IsReadOnly}, shared {q.IsShared}, {e.GetType().Name})"); }
                        }
                    });
                }
                if (ParamNames.HasCyrillic(name))
                {
                    var f = new FilteredElementCollector(fd).OfClass(typeof(Family)).Cast<Family>().First(x => x.Name == name);
                    string en = ParamNames.English(name) ?? "Ook " + fd.OwnerFamily.FamilyCategory?.BuiltInCategoryName() + " " + Ids.Value(f.Id);
                    Do(fd, "nested name", () => f.Name = en); Line($"{fd.Title}: nested family '{name}' -> '{en}'");
                }
            }
            finally { nd.Close(false); }
        }

        static string BuiltInCategoryName(this Category c) => ((BuiltInCategory)Ids.Value(c.Id)).ToString().Replace("OST_", "");

        static string Assoc(FamilyManager fm, Parameter p) { try { return fm.GetAssociatedFamilyParameter(p)?.Definition.Name; } catch { return null; } }

        /// <summary>One EN 10056-1 type instead of the DSTU sizes.</summary>
        static void OneAngle(Document fd, bool equal)
        {
            var fm = fd.FamilyManager; var a = AngleFamily.Parse(equal ? "L100x10" : "L150x100x12"); string name = AngleFamily.EnTypeName(a);
            Do(fd, "new type", () => fm.NewType(name));
            Do(fd, "delete types", () => { foreach (var t in fm.Types.Cast<FamilyType>().Where(t => t.Name != name).ToList()) { fm.CurrentType = t; fm.DeleteCurrentType(); } });
            Do(fd, "values", () =>
            {
                fm.CurrentType = fm.Types.Cast<FamilyType>().Single();
                var (num, txt) = AngleFamily.EnValues(a);
                foreach (var kv in num) { var p = ParamNames.Get(fm, kv.Key); if (p != null && !p.IsDeterminedByFormula) fm.Set(p, kv.Value); else Line($"{fd.Title}: '{kv.Key}' not set"); }
                foreach (var kv in txt) { var p = ParamNames.Get(fm, kv.Key); if (p != null && !p.IsDeterminedByFormula) fm.Set(p, kv.Value); else Line($"{fd.Title}: '{kv.Key}' not set"); }
            });
        }

        // ---------- checks ----------
        /// <summary>Per type: every value by the English parameter name, the number of links of every parameter, the volume and the extents.</summary>
        static Dictionary<string, string> Snapshot(Document fd)
        {
            var res = new Dictionary<string, string>(); var fm = fd.FamilyManager;
            foreach (var n in fm.Types.Cast<FamilyType>().Select(t => t.Name).ToList())
                using (var t = new Transaction(fd, "snapshot"))
                {
                    SelfTest.Quiet(t); t.Start();
                    var ft = fm.Types.Cast<FamilyType>().First(x => x.Name == n); fm.CurrentType = ft; fd.Regenerate();
                    string tn = (ParamNames.English(n) ?? n).Replace('х', 'x').Replace('М', 'M') + " / ";
                    foreach (FamilyParameter p in fm.Parameters)
                    {
                        if (BuiltIn(p) || p.StorageType == StorageType.ElementId) continue;
                        object v = p.StorageType == StorageType.Double ? (object)(ft.AsDouble(p) is double d ? Math.Round(d, 7) : 0) : p.StorageType == StorageType.Integer ? ft.AsInteger(p) ?? 0 : (object)(ft.AsString(p) ?? "");
                        string pn = p.Definition.Name; if (pn == ParamNames.BoltMass || pn == "МассаБолта") v = "start value";   // set by the plugin for every bolt
                        // texts that only named the nut and the washer inside the bolt: Revit does not let the link be made again and nobody sees them there
                        bool text = (ParamNames.English(pn) ?? pn) is string q0 && (q0 == "Nut Designation" || q0 == "Washer Designation");
                        bool bolt = pn == "Рзм.Длина" || pn == "Мрк.МаркаКонструкции" || pn == "Мтрл.КлассПрочности" ? fm.get_Parameter("ТолщинаКрепления") != null : pn == ParamNames.ShankLength || pn == "Inner Mark" || pn == ParamNames.BoltGrade;
                        res[tn + (bolt ? Inner(pn, pn) : ParamNames.English(pn) ?? pn)] = $"{v}, {(text ? "any" : p.AssociatedParameters.Size.ToString())} link(s), {(p.IsInstance ? "instance" : "type")}{(p.IsDeterminedByFormula ? ", formula" : "")}{(p.IsShared && !bolt ? ", " + p.GUID : "")}";
                    }
                    var solids = new FilteredElementCollector(fd).WherePasses(new LogicalOrFilter(new ElementClassFilter(typeof(GenericForm)), new ElementClassFilter(typeof(FamilyInstance)))).SelectMany(e => GeoUtil.Solids(e)).Where(s => s.Volume > 1e-9).ToList();
                    var pts = solids.SelectMany(s => s.Edges.Cast<Edge>().SelectMany(e => e.Tessellate())).ToList();
                    res[tn + "geometry"] = $"{solids.Count} solid(s), {solids.Sum(s => s.Volume):0.000000}" + (pts.Count == 0 ? "" : $", {pts.Max(q => q.X) - pts.Min(q => q.X):0.0000} x {pts.Max(q => q.Y) - pts.Min(q => q.Y):0.0000} x {pts.Max(q => q.Z) - pts.Min(q => q.Z):0.0000}");
                    t.RollBack();
                }
            return res;
        }

        static bool Same(string res, Dictionary<string, string> a, Dictionary<string, string> b)
        {
            var diff = a.Keys.Union(b.Keys).Where(k => !a.TryGetValue(k, out var x) || !b.TryGetValue(k, out var y) || x != y).ToList();
            foreach (var k in diff.Take(40)) Line($"{res}: DIFFERS {k}: {(a.TryGetValue(k, out var x) ? x : "-")} -> {(b.TryGetValue(k, out var y) ? y : "-")}");
            Line($"{res}: {a.Count} values compared, {diff.Count} differ");
            return diff.Count == 0;
        }

        /// <summary>What a user sees after loading the families into an empty project: names with Cyrillic letters that are not Revit's own.</summary>
        static void InNewProject(Application app, string dir)
        {
            var doc = app.NewProjectDocument(UnitSystem.Metric);
            try
            {
                var had = new HashSet<ElementId>(new FilteredElementCollector(doc).OfClass(typeof(Material)).ToElementIds());
                foreach (var file in Directory.GetFiles(dir, "*.rfa"))
                {
                    Family f = null; Do(doc, "load", () => { if (!doc.LoadFamily(file, out f)) throw new OokException("not loaded " + file); });
                    foreach (var s in FamilyService.Symbols(f))
                        foreach (Parameter p in s.Parameters)
                        {
                            bool own = !(p.Definition is InternalDefinition d) || d.BuiltInParameter == BuiltInParameter.INVALID;
                            if (own && (ParamNames.HasCyrillic(p.Definition.Name) || p.StorageType == StorageType.String && ParamNames.HasCyrillic(p.AsString()))) Line($"in a project: {f.Name} : {s.Name}: '{p.Definition.Name}' = {p.AsString()}");
                        }
                    Line($"in a project: {f.Name}, types {string.Join(", ", FamilyService.Symbols(f).Select(s => s.Name))}");
                }
                foreach (var m in new FilteredElementCollector(doc).OfClass(typeof(Material)).Where(m => !had.Contains(m.Id))) Line("in a project: material " + m.Name);
                foreach (var s in new FilteredElementCollector(doc).OfClass(typeof(SharedParameterElement))) Line("in a project: shared parameter " + s.Name + " " + ((SharedParameterElement)s).GuidValue);
                foreach (var f in new FilteredElementCollector(doc).OfClass(typeof(Family)).Where(f => ParamNames.HasCyrillic(f.Name))) Line("in a project: family " + f.Name);
            }
            finally { doc.Close(false); }
        }
    }
}
