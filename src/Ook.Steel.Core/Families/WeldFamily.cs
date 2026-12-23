using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Families
{
    /// <summary>
    /// Builds the simple weld family "OOK_Weld": face based, category Structural Connections,
    /// triangular section (leg x leg) extruded along local X by "Length". Leg is an integer (mm), 3..20;
    /// one light extrusion per leg size, only the matching one is visible. Types: Shop, Site.
    /// Local axes: X along the weld, Y along the host face, Z out of the host face.
    /// </summary>
    public static class WeldFamily
    {
        public const int MinLeg = 3, MaxLeg = 20;

        /// <summary>v2: welds not shown at the Coarse detail level (DetailLevels). v3: light grey weld material.</summary>
        /// <summary>One folder per Revit version: an older Revit cannot open a family that a newer one saved (RevitAPI 22.x = Revit 2022).</summary>
        public static string CachePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ook", "SteelConnections", "v3",
            "20" + typeof(Document).Assembly.GetName().Version.Major, "OOK_Weld.rfa");

        /// <summary>The material "Weld" of a weld family: light grey, so that a seam does not read as a dark gap in an uncoloured view
        /// (Pavel 2026-12-22). A material that the project already has keeps its own colour.</summary>
        internal static ElementId Metal(Document fd)
        {
            var m = new FilteredElementCollector(fd).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(x => x.Name == "Weld")
                    ?? (Material)fd.GetElement(Material.Create(fd, "Weld"));
            m.UseRenderAppearanceForShading = false;
            m.Color = new Color(200, 202, 205);
            return m.Id;
        }

        /// <summary>Loads the weld family into doc (building it first if needed). Must be called OUTSIDE a transaction.</summary>
        public static Family Ensure(Document doc)
        {
            var f = FamilyService.Find(doc, new[] { FamilyService.WeldName });
            if (f != null) return f;
            var path = CachePath;
            if (!File.Exists(path)) Build(doc.Application, path);
            using (var t = new Transaction(doc, "Load weld family"))
            {
                t.Start();
                if (!doc.LoadFamily(path, out f)) f = FamilyService.Find(doc, new[] { FamilyService.WeldName });
                t.Commit();
            }
            if (f == null) throw new OokException("Could not load the weld family from " + path);
            return f;
        }

        public static FamilySymbol Type(Document doc, bool site)
        {
            var f = FamilyService.Find(doc, new[] { FamilyService.WeldName }) ?? throw new OokException("Weld family is not loaded.");
            var s = FamilyService.Symbols(f).FirstOrDefault(x => x.Name == (site ? "Site" : "Shop")) ?? FamilyService.Symbols(f).First();
            if (!s.IsActive) s.Activate();
            return s;
        }

        /// <summary>A new face based family document (category Structural Connections) to build a weld in. It comes from a family inside the
        /// plugin, so nothing depends on the Revit family templates: many installations have none, and their names follow the Revit language.
        /// The template of the computer is only the fallback.</summary>
        internal static Document NewDoc(Application app)
        {
            Document fd = null;
            try
            {
                var path = FamilyService.ExtractResource("WeldBase.rfa", "OOK_Base_" + System.Diagnostics.Process.GetCurrentProcess().Id + ".rfa");
                fd = app.OpenDocumentFile(path);
                using (var t = new Transaction(fd, "Empty base"))
                {
                    SelfTest.Quiet(t); t.Start();
                    var fm = fd.FamilyManager;
                    // the solid of the base weld is the one driven by a parameter; the host body of the family stays
                    bool Driven(GenericForm g) => g.Parameters.Cast<Parameter>().Any(q => { try { return fm.GetAssociatedFamilyParameter(q) != null; } catch { return false; } });
                    var forms = new FilteredElementCollector(fd).OfClass(typeof(GenericForm)).Cast<GenericForm>().Where(Driven).Select(g => g.Id).ToList();
                    if (forms.Count != 1) throw new OokException($"Base weld family: {forms.Count} solids instead of 1.");
                    fd.Delete(forms);
                    foreach (var n in new[] { "Length", "Gap", "Thickness", "Weld Material", "Site Weld" })
                        if (fm.get_Parameter(n) is FamilyParameter fp) fm.RemoveParameter(fp);
                    foreach (var ft in fm.Types.Cast<FamilyType>().Where(x => x.Name == "Site").ToList()) { fm.CurrentType = ft; fm.DeleteCurrentType(); }
                    if (t.Commit() != TransactionStatus.Committed) throw new OokException("Base weld family could not be emptied.");
                }
                return fd;
            }
            catch (Exception ex)
            {
                Log.Write("Base weld family, a Revit template is used instead: " + ex);
                try { fd?.Close(false); } catch { }
            }
            var tpl = FindTemplate(app);
            Log.Write("Building a family from template " + tpl);
            return app.NewFamilyDocument(tpl);
        }

        internal static string FindTemplate(Application app)
        {
            var roots = new[] { app.FamilyTemplatePath, Path.GetDirectoryName(app.FamilyTemplatePath ?? "") }
                .Where(r => !string.IsNullOrEmpty(r) && Directory.Exists(r)).Distinct();
            foreach (var root in roots)
            {
                var files = Directory.GetFiles(root, "*.rft", SearchOption.AllDirectories);
                string Pick(Func<string, bool> pr) => files.FirstOrDefault(x => pr(Path.GetFileNameWithoutExtension(x).ToLowerInvariant()));
                var hit = Pick(n => n.Contains("metric") && n.Contains("generic model") && n.Contains("face based"))
                       ?? Pick(n => n.Contains("generic model") && n.Contains("face based"))
                       ?? Pick(n => (n.Contains("типов") || n.Contains("общ")) && n.Contains("грани") && n.Contains("метрич"))
                       ?? Pick(n => (n.Contains("типов") || n.Contains("общ")) && n.Contains("грани"));
                if (hit != null) return hit;
            }
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Select the family template 'Metric Generic Model face based.rft'",
                Filter = "Family template (*.rft)|*.rft",
                InitialDirectory = app.FamilyTemplatePath
            };
            if (dlg.ShowDialog() == true) return dlg.FileName;
            throw new OokException("Face based generic model template not found.");
        }

        public static void Build(Application app, string path)
        {
            Log.Write("Building weld family");
            var fd = NewDoc(app);
            try
            {
                using (var t = new Transaction(fd, "Build weld"))
                {
                    t.Start();
                    try
                    {
                        var cat = fd.Settings.Categories.get_Item(BuiltInCategory.OST_StructConnections);
                        fd.OwnerFamily.FamilyCategory = cat;
                    }
                    catch (Exception ex) { Log.Write("Could not set Structural Connections category: " + ex.Message); }

                    var fm = fd.FamilyManager;
                    if (fm.CurrentType == null) fm.NewType("Shop");
                    var pLen = fm.AddParameter("Length", GroupTypeId.Geometry, SpecTypeId.Length, true);
                    var pLeg = fm.AddParameter("Leg", GroupTypeId.Geometry, SpecTypeId.Int.Integer, true);
                    var pMat = fm.AddParameter("Weld Material", GroupTypeId.Materials, SpecTypeId.Reference.Material, false);
                    var pSite = fm.AddParameter("Site Weld", GroupTypeId.IdentityData, SpecTypeId.Boolean.YesNo, false);

                    var matId = WeldFamily.Metal(fd);

                    var sp = SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisX, XYZ.Zero));
                    for (int k = MinLeg; k <= MaxLeg; k++)
                    {
                        double a = U.Ft(k);
                        var p0 = XYZ.Zero; var p1 = new XYZ(0, a, 0); var p2 = new XYZ(0, 0, a);
                        var loop = new CurveArray();
                        loop.Append(Line.CreateBound(p0, p1)); loop.Append(Line.CreateBound(p1, p2)); loop.Append(Line.CreateBound(p2, p0));
                        var prof = new CurveArrArray(); prof.Append(loop);
                        var ex = fd.FamilyCreate.NewExtrusion(true, prof, sp, U.Ft(100));
                        ex.StartOffset = 0;
                        fm.AssociateElementParameterToFamilyParameter(ex.get_Parameter(BuiltInParameter.EXTRUSION_END_PARAM), pLen);
                        fm.AssociateElementParameterToFamilyParameter(ex.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM), pMat);
                        var pv = fm.AddParameter("Show k" + k, GroupTypeId.Geometry, SpecTypeId.Boolean.YesNo, true);
                        fm.AssociateElementParameterToFamilyParameter(ex.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM), pv);
                        fm.SetFormula(pv, k == MinLeg ? "Leg < " + (k + 1) : k == MaxLeg ? "Leg > " + (k - 1) : "Leg = " + k);
                    }
                    // types
                                        if (fm.CurrentType.Name != "Shop") fm.RenameCurrentType("Shop");
                    fm.Set(pLen, U.Ft(100)); fm.Set(pLeg, 6); fm.Set(pMat, matId); fm.Set(pSite, 0);
                    fm.NewType("Site");
                    fm.Set(pMat, matId); fm.Set(pSite, 1);
                    DetailLevels.Set(fd);
                    t.Commit();
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                var tmp = Path.Combine(Path.GetDirectoryName(path), FamilyService.WeldName + ".rfa");
                fd.SaveAs(tmp, new SaveAsOptions { OverwriteExistingFile = true });
            }
            finally { fd.Close(false); }
            Log.Write("Weld family saved to " + path);
        }
    }
}
