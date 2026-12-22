using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Families
{
    /// <summary>"OOK_Cutter": a face based family that holds only a box void (cut with voids when loaded). It cuts a member by a plane:
    /// a column top or a beam end to a slope, where coping and solid cuts do not work. Nothing of it is visible in the model.
    /// Local axes: the void starts at the origin along X, is centred on Y and goes up from the host plane along Z.
    /// Built on first use, cached in %AppData%\Ook\SteelConnections.</summary>
    public static class CutterFamily
    {
        public const string Name = "OOK_Cutter";
        /// <summary>Size of the void along X and Z, and along Y (mm).</summary>
        public const double Length = 3000, Width = 2000;

        static string CachePath => Path.Combine(Path.GetDirectoryName(WeldFamily.CachePath), Name + ".rfa");
        public static bool Is(Element e) => (e as FamilyInstance)?.Symbol?.FamilyName == Name;

        /// <summary>Loads the family (building it first if needed). OUTSIDE a transaction. A failure is only logged: the cut then falls
        /// back to a square one with a note.</summary>
        public static void Ensure(Document doc)
        {
            if (FamilyService.Find(doc, new[] { Name }) != null) return;
            try
            {
                if (!File.Exists(CachePath)) Build(doc.Application, CachePath);
                using (var t = new Transaction(doc, "Load cutter family")) { t.Start(); doc.LoadFamily(CachePath, out _); t.Commit(); }
            }
            catch (Exception ex) { Log.Write("Cutter family: " + ex); }
        }

        public static FamilySymbol Type(Document doc)
        {
            var f = FamilyService.Find(doc, new[] { Name }) ?? throw new OokException("Cutter family is not loaded.");
            var s = FamilyService.Symbols(f).First();
            if (!s.IsActive) s.Activate();
            return s;
        }

        static void Build(Application app, string path)
        {
            var tpl = WeldFamily.FindTemplate(app);
            Log.Write("Building cutter family from template " + tpl);
            var fd = app.NewFamilyDocument(tpl);
            try
            {
                using (var t = new Transaction(fd, "Build cutter"))
                {
                    t.Start();
                    var cut = fd.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_ALLOW_CUT_WITH_VOIDS);
                    if (cut == null || cut.IsReadOnly) throw new OokException("'Cut with Voids When Loaded' is not available in the template.");
                    cut.Set(1);
                    double l = U.Ft(Length), w = U.Ft(Width / 2);
                    var pts = new[] { new XYZ(0, -w, 0), new XYZ(l, -w, 0), new XYZ(l, w, 0), new XYZ(0, w, 0) };
                    var loop = new CurveArray();
                    for (int i = 0; i < 4; i++) loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % 4]));
                    var prof = new CurveArrArray(); prof.Append(loop);
                    fd.FamilyCreate.NewExtrusion(false, prof, SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero)), l);
                    if (fd.FamilyManager.CurrentType == null) fd.FamilyManager.NewType(Name);
                    t.Commit();
                }
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                fd.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
            }
            finally { fd.Close(false); }
            Log.Write("Cutter family saved to " + path);
        }
    }
}
