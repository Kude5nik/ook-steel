using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.Core.Families
{
    /// <summary>
    /// Round fillet weld round a tube (Pavel 2026-12-21): "OOK_WeldRing D&lt;d&gt;", face based, category Structural Connections,
    /// triangular section (leg × leg) revolved round the tube axis, one family per tube outer diameter d (a profile radius
    /// cannot be driven by a parameter without sketch constraints, so the radius is built in). Instance parameters: Leg (3..20,
    /// one light revolve per leg size, only the matching one is visible), Angle (arc, up to 360°), Length (arc length at the
    /// root, written by the plugin for schedules). Types Shop / Site, type parameter Radius (root radius = tube radius).
    /// Local axes: origin on the host face at radius R + 2 mm from the tube axis, X = radial at the start of the arc,
    /// Z out of the host face; the arc runs from X toward Y = Z × X. The tube axis is at (−(R + 2), 0, 0).
    /// Built on first use for each tube diameter, cached in %AppData%\Ook\SteelConnections.
    /// </summary>
    public static class WeldRingFamily
    {
        public const string Prefix = "OOK_WeldRing";
        /// <summary>Origin of the family from the weld root, outward (mm): inside the weld footprint, on the plate, clear of a hole.</summary>
        public const double OriginOut = 2;

        static string Key(double dMm) => Math.Round(dMm, 1).ToString("0.#", CultureInfo.InvariantCulture);
        public static string Name(double dMm) => Prefix + " D" + Key(dMm);
        public static bool IsRing(string familyName) => familyName != null && familyName.StartsWith(Prefix, StringComparison.Ordinal);
        static string CachePath(double dMm) => Path.Combine(Path.GetDirectoryName(WeldFamily.CachePath), Name(dMm) + ".rfa");

        public static Family Find(Document doc, double dMm) => FamilyService.Find(doc, new[] { Name(dMm) });

        /// <summary>Type (Shop/Site) of the ring weld family for a tube of outer diameter dMm, or null if it is not loaded.</summary>
        public static FamilySymbol Type(Document doc, double dMm, bool site)
        {
            var f = Find(doc, dMm);
            if (f == null) return null;
            var s = FamilyService.Symbols(f).FirstOrDefault(x => x.Name == (site ? "Site" : "Shop")) ?? FamilyService.Symbols(f).First();
            if (!s.IsActive) s.Activate();
            return s;
        }

        /// <summary>Loads the family for a tube of outer diameter dMm (building it first if needed). OUTSIDE a transaction.
        /// A failure is logged and returns null: the welds then fall back to straight segments.</summary>
        public static Family Ensure(Document doc, double dMm)
        {
            var f = Find(doc, dMm);
            if (f != null) return f;
            try
            {
                var path = CachePath(dMm);
                if (!File.Exists(path)) Build(doc.Application, path, dMm / 2);
                using (var t = new Transaction(doc, "Load ring weld family"))
                {
                    t.Start();
                    if (!doc.LoadFamily(path, out f)) f = Find(doc, dMm);
                    t.Commit();
                }
            }
            catch (Exception ex) { Log.Write("Ring weld family " + Name(dMm) + ": " + ex); }
            if (f == null) Log.Write("Ring weld family " + Name(dMm) + " not available: straight weld segments are used");
            return f;
        }

        /// <summary>Before a build (outside the transaction): a ring weld family for every round tube among the members.</summary>
        public static void PrepareFor(Document doc, IEnumerable<Element> members, bool welds)
        {
            if (!welds) return;
            foreach (var e in members)
            {
                double d = RoundTubeD(e);
                if (d > 0) Ensure(doc, d);
            }
        }

        /// <summary>Outer diameter (mm) of a straight round tube member (largest cylinder along its axis, no flat faces along it), else 0.</summary>
        public static double RoundTubeD(Element e)
        {
            try
            {
                var axis = Section.AxisOf(e, out _, out _);
                var cyl = GeoUtil.Cylinders(e, axis);
                if (cyl.Count == 0 || GeoUtil.PlanarFaces(e).Any(f => Math.Abs(f.Normal.DotProduct(axis)) < 0.01)) return 0;
                return Math.Round(U.Mm(2 * cyl[0].r), 1);
            }
            catch (Exception ex) { Log.Write("RoundTubeD: " + ex.Message); return 0; }
        }

        static void Build(Application app, string path, double rMm)
        {
            var tpl = WeldFamily.FindTemplate(app);
            Log.Write($"Building ring weld family R={U.F(rMm)} from template {tpl}");
            var fd = app.NewFamilyDocument(tpl);
            try
            {
                using (var t = new Transaction(fd, "Build ring weld"))
                {
                    t.Start();
                    try { fd.OwnerFamily.FamilyCategory = fd.Settings.Categories.get_Item(BuiltInCategory.OST_StructConnections); }
                    catch (Exception ex) { Log.Write("Could not set Structural Connections category: " + ex.Message); }

                    var fm = fd.FamilyManager;
                    if (fm.CurrentType == null) fm.NewType("Shop");
                    var pLeg = fm.AddParameter("Leg", GroupTypeId.Geometry, SpecTypeId.Int.Integer, true);
                    var pAng = fm.AddParameter("Angle", GroupTypeId.Geometry, SpecTypeId.Angle, true);
                    var pLen = fm.AddParameter("Length", GroupTypeId.Geometry, SpecTypeId.Length, true);
                    var pRad = fm.AddParameter("Radius", GroupTypeId.Geometry, SpecTypeId.Length, false);
                    var pMat = fm.AddParameter("Weld Material", GroupTypeId.Materials, SpecTypeId.Reference.Material, false);
                    var pSite = fm.AddParameter("Site Weld", GroupTypeId.IdentityData, SpecTypeId.Boolean.YesNo, false);
                    var matId = new FilteredElementCollector(fd).OfClass(typeof(Material)).Cast<Material>().FirstOrDefault(m => m.Name == "Weld")?.Id
                                ?? Material.Create(fd, "Weld");

                    // profile in the local XZ plane, axis vertical through (−(R + 2), 0)
                    var sp = SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisY, XYZ.Zero));
                    double cx = -U.Ft(rMm + OriginOut), x0 = -U.Ft(OriginOut);
                    var axisLine = Line.CreateBound(new XYZ(cx, 0, 0), new XYZ(cx, 0, 1));
                    for (int k = WeldFamily.MinLeg; k <= WeldFamily.MaxLeg; k++)
                    {
                        double a = U.Ft(k);
                        var p0 = new XYZ(x0, 0, 0); var p1 = new XYZ(x0 + a, 0, 0); var p2 = new XYZ(x0, 0, a);
                        var loop = new CurveArray();
                        loop.Append(Line.CreateBound(p0, p1)); loop.Append(Line.CreateBound(p1, p2)); loop.Append(Line.CreateBound(p2, p0));
                        var prof = new CurveArrArray(); prof.Append(loop);
                        var rv = fd.FamilyCreate.NewRevolution(true, prof, sp, axisLine, 0, 2 * Math.PI);
                        fm.AssociateElementParameterToFamilyParameter(rv.get_Parameter(BuiltInParameter.REVOLUTION_END_ANGLE), pAng);
                        fm.AssociateElementParameterToFamilyParameter(rv.get_Parameter(BuiltInParameter.MATERIAL_ID_PARAM), pMat);
                        var pv = fm.AddParameter("Show k" + k, GroupTypeId.Geometry, SpecTypeId.Boolean.YesNo, true);
                        fm.AssociateElementParameterToFamilyParameter(rv.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM), pv);
                        fm.SetFormula(pv, k == WeldFamily.MinLeg ? "Leg < " + (k + 1) : k == WeldFamily.MaxLeg ? "Leg > " + (k - 1) : "Leg = " + k);
                    }
                    if (fm.CurrentType.Name != "Shop") fm.RenameCurrentType("Shop");
                    fm.Set(pLeg, 6); fm.Set(pAng, 2 * Math.PI); fm.Set(pLen, U.Ft(2 * Math.PI * rMm)); fm.Set(pRad, U.Ft(rMm)); fm.Set(pMat, matId); fm.Set(pSite, 0);
                    fm.NewType("Site");
                    fm.Set(pRad, U.Ft(rMm)); fm.Set(pMat, matId); fm.Set(pSite, 1);
                    DetailLevels.Set(fd);
                    t.Commit();
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                fd.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
            }
            finally { fd.Close(false); }
            Log.Write("Ring weld family saved to " + path);
        }
    }
}
