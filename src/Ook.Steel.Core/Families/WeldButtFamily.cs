using System;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core.Families
{
    /// <summary>
    /// Full penetration butt weld (Pavel 2026-12-22: a flat seam instead of a fillet): "OOK_WeldButt &lt;g&gt;x&lt;t&gt;", face based, category
    /// Structural Connections, a box that fills the root gap g between two plate edges over the plate thickness t. One family per
    /// g × t (a profile cannot be driven by parameters without sketch constraints), instance parameter Length, types Shop / Site,
    /// type parameters Gap and Thickness. Local axes: X along the weld, Y across the plate thickness (0..t), Z out of the host edge (0..g).
    /// Built on first use for each size, cached in %AppData%\Ook\SteelConnections (WeldFamily.CachePath).
    /// </summary>
    public static class WeldButtFamily
    {
        public const string Prefix = "OOK_WeldButt";
        /// <summary>Parameter of a connection with the sizes it needs ("6x10.7;6x16"), written by its Evaluate.</summary>
        public const string SizesKey = "butt";

        static string Num(double mm) => Math.Round(mm, 1).ToString("0.#", CultureInfo.InvariantCulture);
        /// <summary>wedge: a triangle, the gap opens from 0 at the start to g at t (a square plate end that leans on the other part).</summary>
        public static string Size(double g, double t, bool wedge = false) => Num(g) + "x" + Num(t) + (wedge ? "w" : "");
        public static string Name(string size) => Prefix + " " + size;
        public static bool IsButt(string familyName) => familyName != null && familyName.StartsWith(Prefix, StringComparison.Ordinal);
        static string CachePath(string size) => Path.Combine(Path.GetDirectoryName(WeldFamily.CachePath), Name(size) + ".rfa");

        /// <summary>Type (Shop/Site) for a gap and thickness, or null if the family is not loaded.</summary>
        public static FamilySymbol Type(Document doc, double g, double t, bool site, bool wedge = false)
        {
            var f = FamilyService.Find(doc, new[] { Name(Size(g, t, wedge)) });
            if (f == null) return null;
            var s = FamilyService.Symbols(f).FirstOrDefault(x => x.Name == (site ? "Site" : "Shop")) ?? FamilyService.Symbols(f).First();
            if (!s.IsActive) s.Activate();
            return s;
        }

        /// <summary>Before a build (outside the transaction): the families for the sizes listed in the connection parameters.</summary>
        public static void PrepareFor(Document doc, ParamSet p)
        {
            if (!p.B("welds")) return;
            foreach (var size in p.S(SizesKey).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Distinct()) Ensure(doc, size);
        }

        static void Ensure(Document doc, string size)
        {
            if (FamilyService.Find(doc, new[] { Name(size) }) != null) return;
            bool wedge = size.EndsWith("w", StringComparison.Ordinal); var gt = size.TrimEnd('w').Split('x');
            if (gt.Length != 2 || !double.TryParse(gt[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var g)
                || !double.TryParse(gt[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var t) || g < 1 || t < 1) return;
            try
            {
                var path = CachePath(size);
                FamilyService.LoadBuilt(doc, path, "Load butt weld family", () => FamilyService.Find(doc, new[] { Name(size) }), () => Build(doc.Application, path, g, t, wedge));
            }
            catch (Exception ex) { Log.Write("Butt weld family " + Name(size) + ": " + ex); }
        }

        static void Build(Application app, string path, double g, double th, bool wedge)
        {
            Log.Write($"Building butt weld family {U.F(g)} x {U.F(th)}{(wedge ? ", wedge" : "")}");
            var fd = WeldFamily.NewDoc(app);
            try
            {
                using (var t = new Transaction(fd, "Build butt weld"))
                {
                    t.Start();
                    try { fd.OwnerFamily.FamilyCategory = fd.Settings.Categories.get_Item(BuiltInCategory.OST_StructConnections); }
                    catch (Exception ex) { Log.Write("Could not set Structural Connections category: " + ex.Message); }
                    var fm = fd.FamilyManager;
                    if (fm.CurrentType == null) fm.NewType("Shop");
                    var pLen = fm.AddParameter("Length", GroupTypeId.Geometry, SpecTypeId.Length, true);
                    var pGap = fm.AddParameter("Gap", GroupTypeId.Geometry, SpecTypeId.Length, false);
                    var pThk = fm.AddParameter("Thickness", GroupTypeId.Geometry, SpecTypeId.Length, false);
                    var pMat = fm.AddParameter("Weld Material", GroupTypeId.Materials, SpecTypeId.Reference.Material, false);
                    var pSite = fm.AddParameter("Site Weld", GroupTypeId.IdentityData, SpecTypeId.Boolean.YesNo, false);
                    var matId = WeldFamily.Metal(fd);
                    var sp = SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisX, XYZ.Zero));
                    double y = U.Ft(th), z = U.Ft(g);
                    var q = wedge ? new[] { XYZ.Zero, new XYZ(0, y, 0), new XYZ(0, y, z) } : new[] { XYZ.Zero, new XYZ(0, y, 0), new XYZ(0, y, z), new XYZ(0, 0, z) };
                    var loop = new CurveArray();
                    for (int i = 0; i < q.Length; i++) loop.Append(Line.CreateBound(q[i], q[(i + 1) % q.Length]));
                    var prof = new CurveArrArray(); prof.Append(loop);
                    var ex1 = fd.FamilyCreate.NewExtrusion(true, prof, sp, U.Ft(100));
                    ex1.StartOffset = 0;
                    fm.AssociateElementParameterToFamilyParameter(ex1.get_Parameter(BuiltInParameter.EXTRUSION_END_PARAM), pLen);
                    fm.AssociateElementParameterToFamilyParameter(ex1.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM), pMat);
                    if (fm.CurrentType.Name != "Shop") fm.RenameCurrentType("Shop");
                    fm.Set(pLen, U.Ft(100)); fm.Set(pGap, z); fm.Set(pThk, y); fm.Set(pMat, matId); fm.Set(pSite, 0);
                    fm.NewType("Site");
                    fm.Set(pGap, z); fm.Set(pThk, y); fm.Set(pMat, matId); fm.Set(pSite, 1);
                    DetailLevels.Set(fd);
                    if (t.Commit() != TransactionStatus.Committed) throw new OokException("Revit did not accept the family.");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                fd.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
            }
            finally { fd.Close(false); }
            Log.Write("Butt weld family saved to " + path);
        }
    }
}
