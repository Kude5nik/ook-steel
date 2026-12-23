using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Families
{
    /// <summary>Finds or loads the plate, bolt and weld families and their types.</summary>
    public static class FamilyService
    {
        public const string PlateFamily = "Plate (EN 10029)";
        /// <summary>All plate families the plugin knows: its own, the one of builds before v105 (Russian parameter names, nodes already built keep it),
        /// Pavel's own family.</summary>
        public static readonly string[] PlateNames = { PlateFamily, "Лист прокатный (EN 10029)", "Лист прокатный (ДСТУ 8540-2015)", "Plate" };
        /// <summary>Standard written to the plate types when the plugin loads its own plate family
        /// (Pavel 2026-12-22: European standards by default). A plate family already in the project is left as it is.</summary>
        public const string PlateStandard = "EN 10029";
        /// <summary>The bolt family placed by the plugin: Pavel's "398" (2026-12-22) with sizes and names by EN ISO, see docs/DECISIONS.md.</summary>
        public const string BoltFamily = "Bolt (EN ISO 4014)";
        /// <summary>The same family with Russian parameter names, in nodes of v96–v104.</summary>
        public const string BoltFamilyOld = "Bolts (EN ISO 4014)";
        /// <summary>Bolt families with a void for the hole.</summary>
        public static readonly string[] HoleBolts = { BoltFamily, BoltFamilyOld };
        /// <summary>All bolt families the plugin knows; the last two are in nodes built before v96.</summary>
        public static readonly string[] BoltNames = { BoltFamily, BoltFamilyOld, "Стальные болты", "Bolts" };
        public const string WeldName = "OOK_Weld";
        public static readonly Guid ThicknessGuid = new Guid("293f055d-6939-4611-87b7-9a50d0c1f50e"); // Plate Thickness
        public static readonly Guid NameGuid = new Guid("ea936fdb-ad81-48e5-97d9-d5d4a2ece334");      // Profile Name
        public static readonly Guid ProfileGuid = new Guid("2c8d3e89-0389-4e13-ac2c-7f2c742ff546");   // Profile

        public static Family Find(Document doc, IEnumerable<string> names)
        {
            var fams = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().ToList();
            foreach (var n in names) { var f = fams.FirstOrDefault(x => x.Name == n); if (f != null) return f; }
            return null;
        }

        public static bool HasResource(string res) => typeof(FamilyService).Assembly.GetManifestResourceInfo("Ook.Steel.Core." + res) != null;

        public static string ExtractResource(string res, string fileName)
        {
            var dir = Path.Combine(Path.GetTempPath(), "OokSteel");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, fileName);
            using (var s = typeof(FamilyService).Assembly.GetManifestResourceStream("Ook.Steel.Core." + res))
            {
                if (s == null) throw new OokException("Embedded family not found: " + res);
                using (var f = File.Create(path)) s.CopyTo(f);
            }
            return path;
        }

        /// <summary>Must be called inside a transaction.</summary>
        public static Family EnsurePlate(Document doc)
        {
            var f = Find(doc, PlateNames.Where(x => x != PlateNames[1]));
            if (f != null) return f;
            var p = ExtractResource("Plate.rfa", PlateFamily + ".rfa");
            if (!doc.LoadFamily(p, out f)) throw new OokException("Could not load the plate family.");
            foreach (var s in Symbols(f)) { SetText(s, ParamNames.Standard, PlateStandard); SetText(s, ParamNames.Description, "Hot-rolled steel plate"); }
            Log.Write("Loaded plate family " + f.Name);
            return f;
        }

        public static Family EnsureBolts(Document doc)
        {
            var f = Find(doc, new[] { BoltFamily });
            if (f != null) return f;
            var p = ExtractResource("Bolts.rfa", BoltFamily + ".rfa");
            if (!doc.LoadFamily(p, out f)) throw new OokException("Could not load the bolt family.");
            Log.Write("Loaded bolt family " + f.Name);
            return f;
        }

        /// <summary>Loads everything a connection needs, each in its own transaction (call outside a transaction).
        /// Shared by every connection type.</summary>
        public static void PrepareStandard(Document doc, bool welds)
        {
            if (welds) WeldFamily.Ensure(doc);
            using (var t = new Transaction(doc, "Load Ook families"))
            {
                t.Start(); EnsurePlate(doc); EnsureBolts(doc); t.Commit();
            }
        }

        public static IEnumerable<FamilySymbol> Symbols(Family f) =>
            f.GetFamilySymbolIds().Select(id => f.Document.GetElement(id)).OfType<FamilySymbol>();

        public static double? TypeLength(FamilySymbol s, string name)
        {
            var p = s.LookupParameter(name);
            if (p == null || p.StorageType != StorageType.Double) return null;
            return p.AsDouble();
        }

        /// <summary>Bolt set dimensions (mm) as in the bolt family: s across flats, e = s·2/√3 across corners, k head (EN ISO 4014),
        /// m nut height (EN ISO 4032), h washer thickness, d1/d2 washer inner/outer (EN ISO 7089). The sizes offered by the plugin.</summary>
        public static readonly Dictionary<int, (double s, double e, double k, double m, double h, double d1, double d2)> Iso =
            new Dictionary<int, (double, double, double, double, double, double, double)>
        {
            [10] = Set(16, 6.4, 8.4, 2, 10.5, 20), [12] = Set(18, 7.5, 10.8, 2.5, 13, 24), [16] = Set(24, 10, 14.8, 3, 17, 30),
            [20] = Set(30, 12.5, 18, 3, 21, 37), [24] = Set(36, 15, 21.5, 4, 25, 44), [27] = Set(41, 17, 23.8, 4, 28, 50), [30] = Set(46, 18.7, 25.6, 4, 31, 56),
        };
        static (double, double, double, double, double, double, double) Set(double s, double k, double m, double h, double d1, double d2) =>
            (s, s * 2 / Math.Sqrt(3), k, m, h, d1, d2);

        static int? SymD(FamilySymbol s) { var d = TypeLength(s, "d"); return d.HasValue ? (int?)(int)Math.Round(U.Mm(d.Value)) : null; }

        /// <summary>Bolt diameters (mm) offered by the plugin.</summary>
        public static List<int> BoltSizes(Document doc) => Iso.Keys.OrderBy(x => x).ToList();

        public static FamilySymbol BoltType(Document doc, int dMm)
        {
            var s = Symbols(EnsureBolts(doc)).FirstOrDefault(x => SymD(x) == dMm && !BlindBolt.Is(x)) ?? throw new OokException($"Bolt family has no type for M{dMm}.");
            if (!s.IsActive) s.Activate();
            return s;
        }

        static void SetText(Element e, string name, string value)
        {
            var p = ParamNames.Get(e, name);
            if (p != null && !p.IsReadOnly && p.StorageType == StorageType.String) p.Set(value);
        }

        /// <summary>Plate type with the given thickness (mm); duplicates an existing type when missing.</summary>
        public static FamilySymbol PlateType(Document doc, double tMm)
        {
            var f = EnsurePlate(doc);
            var syms = Symbols(f).ToList();
            foreach (var s in syms)
            {
                var p = s.get_Parameter(ThicknessGuid);
                if (p != null && Math.Abs(U.Mm(p.AsDouble()) - tMm) < 0.01) { if (!s.IsActive) s.Activate(); return s; }
            }
            var src = syms.FirstOrDefault(s => s.get_Parameter(ThicknessGuid) != null)
                      ?? throw new OokException("Plate family has no thickness parameter.");
            var name = "t" + (tMm < 10 ? "0" : "") + U.F(tMm);
            var exist = syms.FirstOrDefault(s => s.Name == name);
            if (exist != null) name += "_ook";
            var ns = (FamilySymbol)src.Duplicate(name);
            ns.get_Parameter(ThicknessGuid).Set(U.Ft(tMm));
            var txt = "—" + U.F(tMm);
            var pn = ns.get_Parameter(NameGuid); if (pn != null && !pn.IsReadOnly) pn.Set(txt);
            var pp = ns.get_Parameter(ProfileGuid); if (pp != null && !pp.IsReadOnly) pp.Set(txt);
            if (!ns.IsActive) ns.Activate();
            Log.Write("Created plate type " + name);
            return ns;
        }
    }
}
