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
        public static readonly string[] PlateNames = { "Лист прокатный (ДСТУ 8540-2015)", "Plate" };
        public static readonly string[] BoltNames = { "Стальные болты", "Bolts" };
        public const string WeldName = "OOK_Weld";
        public static readonly Guid ThicknessGuid = new Guid("293f055d-6939-4611-87b7-9a50d0c1f50e"); // Рзм.Толщина
        public static readonly Guid NameGuid = new Guid("ea936fdb-ad81-48e5-97d9-d5d4a2ece334");      // Мрк.Наименование
        public static readonly Guid ProfileGuid = new Guid("2c8d3e89-0389-4e13-ac2c-7f2c742ff546");   // КМ._Профиль

        public static Family Find(Document doc, IEnumerable<string> names)
        {
            var fams = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().ToList();
            foreach (var n in names) { var f = fams.FirstOrDefault(x => x.Name == n); if (f != null) return f; }
            return null;
        }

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
            var f = Find(doc, PlateNames);
            if (f != null) return f;
            var p = ExtractResource("Plate.rfa", PlateNames[0] + ".rfa");
            if (!doc.LoadFamily(p, out f)) throw new OokException("Could not load the plate family.");
            Log.Write("Loaded plate family " + f.Name);
            return f;
        }

        public static Family EnsureBolts(Document doc)
        {
            var f = Find(doc, BoltNames);
            if (f != null) return f;
            var p = ExtractResource("Bolts.rfa", "Bolts.rfa");
            if (!doc.LoadFamily(p, out f)) throw new OokException("Could not load the bolt family.");
            Log.Write("Loaded bolt family " + f.Name);
            return f;
        }

        public static IEnumerable<FamilySymbol> Symbols(Family f) =>
            f.GetFamilySymbolIds().Select(id => f.Document.GetElement(id)).OfType<FamilySymbol>();

        public static double? TypeLength(FamilySymbol s, string name)
        {
            var p = s.LookupParameter(name);
            if (p == null || p.StorageType != StorageType.Double) return null;
            return p.AsDouble();
        }

        /// <summary>Bolt diameters (mm) available in the bolt family, read from type parameter "d".</summary>
        public static List<int> BoltSizes(Document doc)
        {
            var f = Find(doc, BoltNames);
            if (f == null) return new List<int> { 10, 12, 16, 20, 24 }; // embedded family
            return Symbols(f).Select(s => TypeLength(s, "d")).Where(d => d.HasValue)
                .Select(d => (int)Math.Round(U.Mm(d.Value))).Distinct().OrderBy(x => x).ToList();
        }

        public static FamilySymbol BoltType(Document doc, int dMm)
        {
            var f = EnsureBolts(doc);
            var s = Symbols(f).FirstOrDefault(x => { var d = TypeLength(x, "d"); return d.HasValue && Math.Abs(U.Mm(d.Value) - dMm) < 0.1; })
                    ?? Symbols(f).FirstOrDefault(x => x.Name.Replace("М", "M").Trim() == "M" + dMm);
            if (s == null) throw new OokException($"Bolt family has no type for M{dMm}.");
            if (!s.IsActive) s.Activate();
            return s;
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
                      ?? throw new OokException("Plate family has no thickness parameter (Рзм.Толщина).");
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
