using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Families
{
    /// <summary>
    /// Weld symbol as one element (Pavel 2026-12-23): line based detail family "OOK_WeldLine Shop 1-10" (ticks) / "… Site 1-10" (crosses),
    /// one per view scale, because size and step are fixed on paper. The number of marks follows the length of the line (an array with a formula),
    /// so a symbol can be stretched by its end. Marks stand to the left of the line, seen from its start to its end.
    /// Taken from the plugin when it holds that file, else built on first use from the Revit template "line based detail item" (found by what it
    /// is, not by its name, which depends on the language) and cached. When neither works the marks are drawn as a detail group (WeldSymbols).
    /// </summary>
    public static class WeldLineFamily
    {
        public const string Prefix = "OOK_WeldLine";
        /// <summary>On paper, mm (half of the first version, Pavel 2026-12-23).</summary>
        public const double Step = 1.0, Tick = 1.0, Cross = 0.7;
        /// <summary>Shorter lines (in steps) are not drawn with the family: an array needs two members.</summary>
        public const int MinMarks = 2;

        public static string Name(int scale, bool site) => $"{Prefix} {(site ? "Site" : "Shop")} 1-{scale}";
        public static bool Is(string family) => family != null && family.StartsWith(Prefix, StringComparison.Ordinal);
        static string CachePath(string name) => Path.Combine(Path.GetDirectoryName(WeldFamily.CachePath), name + ".rfa");

        /// <summary>The type for a scale, or null: then the marks are drawn as a group.</summary>
        public static FamilySymbol Type(Document doc, int scale, bool site)
        {
            var f = FamilyService.Find(doc, new[] { Name(scale, site) }); if (f == null) return null;
            var s = FamilyService.Symbols(f).FirstOrDefault(); if (s != null && !s.IsActive) s.Activate();
            return s;
        }

        static string _template; static bool _searched, _failed;

        /// <summary>Loads both families for a scale. OUTSIDE a transaction. A failure is only logged.</summary>
        public static void Ensure(Document doc, int scale)
        {
            if (scale < 1) return;
            foreach (bool site in new[] { false, true })
            {
                string name = Name(scale, site);
                if (FamilyService.Find(doc, new[] { name }) != null) continue;
                try
                {
                    if (FamilyService.HasResource(name + ".rfa"))
                    {
                        var path = FamilyService.ExtractResource(name + ".rfa", name + ".rfa");
                        using (var t = new Transaction(doc, "Load weld symbols")) { t.Start(); doc.LoadFamily(path, out _); t.Commit(); }
                        continue;
                    }
                    if (_failed && !File.Exists(CachePath(name))) return;
                    var f = FamilyService.LoadBuilt(doc, CachePath(name), "Load weld symbols", () => FamilyService.Find(doc, new[] { name }), () =>
                    {
                        var tpl = Template(doc.Application);
                        try { if (tpl == null) throw new OokException("no line based detail template"); Build(doc.Application, tpl, CachePath(name), scale, site); }
                        catch (Exception ex) { Log.Write("Weld symbols: " + ex.Message + " The base in the plugin is used."); Build(doc.Application, null, CachePath(name), scale, site); }
                    });
                    if (f == null) throw new OokException("Revit did not load the family.");
                }
                catch (Exception ex) { _failed = true; Log.Write("Weld symbol family " + name + ", groups are used: " + ex); return; }
            }
        }

        static string Template(Application app)
        {
            if (_searched) return _template;
            _searched = true;
            try
            {
                var root = app.FamilyTemplatePath;
                if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return null;
                // names in the languages of Revit; the opened file decides
                var words = new[] { "line", "лини", "linie", "ligne", "línea", "linea", "linii", "linha", "线", "線", "ライン", "선" };
                var files = Directory.GetFiles(root, "*.rft", SearchOption.AllDirectories)
                    .Where(x => words.Any(w => Path.GetFileNameWithoutExtension(x).IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)).Take(40).ToList();
                foreach (var file in files)
                {
                    Document fd = null;
                    try
                    {
                        fd = app.NewFamilyDocument(file);
                        if (fd.OwnerFamily.FamilyPlacementType == FamilyPlacementType.CurveBasedDetail
                            && Ids.Value(fd.OwnerFamily.FamilyCategory.Id) == (long)BuiltInCategory.OST_DetailComponents) { _template = file; break; }
                    }
                    catch (Exception ex) { Log.Write("Template " + Path.GetFileName(file) + ": " + ex.Message); }
                    finally { try { fd?.Close(false); } catch { } }
                }
            }
            catch (Exception ex) { Log.Write("Line based template: " + ex.Message); }
            Log.Write("Line based detail template: " + (_template ?? "none"));
            return _template;
        }

        /// <summary>Developer command "WeldLineTest 10": builds both families for a scale from the template of the computer and from the base in the plugin.</summary>
        public static void Test(Autodesk.Revit.UI.UIApplication ui, int scale)
        {
            foreach (var tpl in new[] { Template(ui.Application), null })
                foreach (bool site in new[] { false, true })
                    try { Build(ui.Application, tpl, Path.Combine(Path.GetTempPath(), "OokSteel", "test " + Name(scale, site) + ".rfa"), scale, site); Log.Write($"WELDLINE {(tpl == null ? "base" : "template")} {Name(scale, site)} OK"); }
                    catch (Exception ex) { Log.Write($"WELDLINE {(tpl == null ? "base" : "template")} {Name(scale, site)} FAILED: {ex}"); }
        }

        /// <summary>A line based detail family without its drawing: the break line family of the plugin, for computers without family templates.</summary>
        static Document Base(Application app)
        {
            var fd = app.OpenDocumentFile(FamilyService.ExtractBase("BreakLine.rfa", "OOK_LineBase_"));
            using (var t = new Transaction(fd, "Empty base"))
            {
                SelfTest.Quiet(t); t.Start();
                var drawn = new FilteredElementCollector(fd).WhereElementIsNotElementType().Where(e => e is CurveElement || e is FilledRegion || e is FamilyInstance).Select(e => e.Id).ToList();
                foreach (var id in drawn) try { if (fd.GetElement(id) != null) fd.Delete(id); } catch { }
                if (t.Commit() != TransactionStatus.Committed) { fd.Close(false); throw new OokException("The base of the weld symbols could not be emptied."); }
            }
            return fd;
        }

        /// <param name="tpl">Revit template; null: the base inside the plugin</param>
        static void Build(Application app, string tpl, string path, int scale, bool site)
        {
            var fd = tpl == null ? Base(app) : app.NewFamilyDocument(tpl);
            try
            {
                using (var t = new Transaction(fd, "Weld symbol"))
                {
                    SelfTest.Quiet(t); t.Start();
                    var fm = fd.FamilyManager; if (fm.CurrentType == null) fm.NewType(site ? "Site" : "Shop");
                    var v = new FilteredElementCollector(fd).OfClass(typeof(View)).Cast<View>().First(x => !x.IsTemplate && (x.ViewType == ViewType.FloorPlan || x.ViewType == ViewType.CeilingPlan || x.ViewType == ViewType.EngineeringPlan || x.ViewType == ViewType.DrawingSheet || x.ViewType == ViewType.Detail));
                    // the length of the line: the only instance length of the template
                    var len = fm.Parameters.Cast<FamilyParameter>().Where(p => p.IsInstance && p.StorageType == StorageType.Double && p.Definition.GetDataType() == SpecTypeId.Length
                        && (tpl != null || p.Definition is InternalDefinition d && d.BuiltInParameter != BuiltInParameter.INVALID)).ToList();   // the base has lengths of the break line too
                    if (len.Count != 1) throw new OokException($"The template has {len.Count} instance lengths instead of 1.");
                    double step = U.Ft(Step * scale), tick = U.Ft(Tick * scale), c = U.Ft(Cross * scale);
                    fm.Set(len[0], 10 * step);
                    // start of the line: the leftmost upright reference plane
                    double x0 = new FilteredElementCollector(fd).OfClass(typeof(ReferencePlane)).Cast<ReferencePlane>().Where(r => Math.Abs(r.Normal.X) > 0.99).Select(r => r.BubbleEnd.X).DefaultIfEmpty(0).Min();
                    double x = x0 + step / 2;
                    var lines = site ? new[] { Line.CreateBound(new XYZ(x - c / 2, 0, 0), new XYZ(x + c / 2, c, 0)), Line.CreateBound(new XYZ(x - c / 2, c, 0), new XYZ(x + c / 2, 0, 0)) }
                                     : new[] { Line.CreateBound(new XYZ(x, 0, 0), new XYZ(x, tick, 0)) };
                    var ids = lines.Select(l => fd.FamilyCreate.NewDetailCurve(v, l).Id).ToList();
                    var count = fm.AddParameter("Marks", GroupTypeId.Geometry, SpecTypeId.Int.Integer, true);
                    fm.Set(count, 10);
                    var arr = LinearArray.Create(fd, v, ids, 10, new XYZ(step, 0, 0), ArrayAnchorMember.Second);
                    arr.Label = count;
                    // no units, decimals or unusual functions in the formula: their spelling depends on the language of Revit (Pavel's Russian 2022)
                    var one = fm.AddParameter("Mark Step", GroupTypeId.Geometry, SpecTypeId.Length, false); fm.Set(one, 0.999 * step);
                    string name = len[0].Definition.Name; Exception last = null; bool set = false;
                    foreach (var q in new[] { "[" + name + "]", name })
                        foreach (var f in new[] { $"if(rounddown({q} / Mark Step) < 2, 2, rounddown({q} / Mark Step))", $"if({q} < 2 * Mark Step, 2, ({q} - Mark Step / 2) / Mark Step)", $"({q} - Mark Step / 2) / Mark Step" })
                        {
                            if (set) break;
                            try { fm.SetFormula(count, f); set = true; Log.Write("Weld symbol formula: " + f); } catch (Exception ex) { last = ex; Log.Write("Weld symbol formula " + f + ": " + ex.Message); }
                        }
                    if (!set) throw last;
                    // proof before it is used anywhere: another length gives another number of marks
                    fm.Set(len[0], 4.2 * step); fd.Regenerate();
                    if (fm.CurrentType.AsInteger(count) != 4) throw new OokException("The marks do not follow the length.");
                    fm.Set(len[0], 10 * step);
                    if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit did not accept the family.");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                fd.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
            }
            finally { fd.Close(false); }
            Log.Write("Weld symbol family saved to " + path);
        }
    }
}
