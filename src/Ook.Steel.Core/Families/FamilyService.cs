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
        public static readonly string[] PlateNames = { "Лист прокатный (EN 10029)", "Лист прокатный (ДСТУ 8540-2015)", "Plate" };
        /// <summary>Standard written to Мрк.Обозначение of the plate types when the plugin loads its own plate family
        /// (Pavel 2026-12-22: European standards by default). A plate family already in the project is left as it is.</summary>
        public const string PlateStandard = "EN 10029";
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
            foreach (var s in Symbols(f)) SetText(s, "Мрк.Обозначение", PlateStandard);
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

        /// <summary>Loads everything a connection needs, each in its own transaction (call outside a transaction).
        /// Shared by every connection type.</summary>
        public static void PrepareStandard(Document doc, bool welds)
        {
            if (welds) WeldFamily.Ensure(doc);
            using (var t = new Transaction(doc, "Load Ook families"))
            {
                t.Start(); EnsurePlate(doc); EnsureBolts(doc); t.Commit();
            }
            FreeBoltLengthParam(doc);
        }

        public const string BoltNominalParam = "Рзм.Длина";
        static readonly HashSet<string> _lengthChecked = new HashSet<string>();
        class KeepValues : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues) { overwriteParameterValues = false; return true; }
            public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
            { source = FamilySource.Family; overwriteParameterValues = false; return true; }
        }

        /// <summary>The bolt family reports "Рзм.Длина" by the formula = Длина (the clamped thickness). Pavel agreed (2026-12-20) to make it a
        /// plain parameter so the plugin can write the nominal bolt length for schedules: remove the formula once and reload the family.</summary>
        public static void FreeBoltLengthParam(Document doc)
        {
            var f = Find(doc, BoltNames);
            if (f == null || !f.IsEditable) return;
            string key = doc.GetHashCode() + "/" + f.Id;
            var inst = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().FirstOrDefault(x => x.Symbol.Family.Id == f.Id);
            if (inst != null) { var ip = inst.LookupParameter(BoltNominalParam); if (ip == null || !ip.IsReadOnly) return; }
            else if (_lengthChecked.Contains(key)) return;
            _lengthChecked.Add(key);
            Document fd = null;
            try
            {
                fd = doc.EditFamily(f);
                var fp = fd.FamilyManager.get_Parameter(BoltNominalParam);
                if (fp == null || string.IsNullOrEmpty(fp.Formula)) return;
                using (var t = new Transaction(fd, "Ook: bolt length without formula")) { t.Start(); fd.FamilyManager.SetFormula(fp, null); t.Commit(); }
                fd.LoadFamily(doc, new KeepValues());
                Log.Write($"Bolt family: formula removed from '{BoltNominalParam}', nominal bolt length is written by the plugin");
            }
            catch (Exception ex) { Log.Write($"Bolt family '{BoltNominalParam}': " + ex.Message); }
            finally { try { fd?.Close(false); } catch { } }
        }

        public static IEnumerable<FamilySymbol> Symbols(Family f) =>
            f.GetFamilySymbolIds().Select(id => f.Document.GetElement(id)).OfType<FamilySymbol>();

        public static double? TypeLength(FamilySymbol s, string name)
        {
            var p = s.LookupParameter(name);
            if (p == null || p.StorageType != StorageType.Double) return null;
            return p.AsDouble();
        }

        /// <summary>Bolt set dimensions (mm), same conventions as the Bolts family: s across flats, e = s·2/√3 across corners,
        /// k head, m nut (0.8d, GOST 5915), h washer, d1/d2 washer inner/outer (GOST 11371).</summary>
        public static readonly Dictionary<int, (double s, double e, double k, double m, double h, double d1, double d2)> Iso =
            new Dictionary<int, (double, double, double, double, double, double, double)>
        {
            [10] = Set(17, 7.2, 9, 2.2, 11, 20), [12] = Set(19, 8, 10, 2.5, 13, 24), [16] = Set(24, 10, 13, 3, 17, 30),
            [20] = Set(30, 13, 16, 3, 21, 37), [24] = Set(36, 15, 19, 4, 25, 44), [27] = Set(41, 17, 22, 4, 28, 50), [30] = Set(46, 19, 24, 4, 31, 56),
        };
        static (double, double, double, double, double, double, double) Set(double s, double k, double m, double h, double d1, double d2) =>
            (s, s * 2 / Math.Sqrt(3), k, m, h, d1, d2);
        /// <summary>Sizes the plugin can add to the bolt family by duplicating the largest existing type.</summary>
        public static readonly int[] Creatable = { 27, 30 };

        static int? SymD(FamilySymbol s) { var d = TypeLength(s, "d"); return d.HasValue ? (int?)(int)Math.Round(U.Mm(d.Value)) : null; }

        /// <summary>Bolt diameters (mm) available in the bolt family (type parameter "d"), plus sizes the plugin can create.</summary>
        public static List<int> BoltSizes(Document doc)
        {
            var f = Find(doc, BoltNames);
            var list = f == null ? new List<int> { 10, 12, 16, 20, 24 } // embedded family
                : Symbols(f).Select(SymD).Where(d => d.HasValue).Select(d => d.Value).ToList();
            if (list.Count > 0) list.AddRange(Creatable);
            return list.Distinct().OrderBy(x => x).ToList();
        }

        public static FamilySymbol BoltType(Document doc, int dMm)
        {
            var f = EnsureBolts(doc);
            var syms = Symbols(f).ToList();
            var s = syms.FirstOrDefault(x => SymD(x) == dMm)
                    ?? syms.FirstOrDefault(x => x.Name.Replace("М", "M").Trim() == "M" + dMm);
            if (s == null && Creatable.Contains(dMm)) s = CreateBoltType(syms, dMm);
            if (s == null) throw new OokException($"Bolt family has no type for M{dMm}.");
            if (!s.IsActive) s.Activate();
            return s;
        }

        /// <summary>Adds M27/M30 to the bolt family: duplicates the largest type, scales its length parameters by d,
        /// then sets the ISO head, nut and washer sizes. Must be called inside a transaction.</summary>
        static FamilySymbol CreateBoltType(List<FamilySymbol> syms, int dMm)
        {
            var src = syms.Where(x => SymD(x).HasValue).OrderByDescending(x => SymD(x).Value).FirstOrDefault();
            if (src == null) return null;
            int d0 = SymD(src).Value;
            string name = "M" + dMm;
            if (syms.Any(x => x.Name == name)) name += "_ook";
            var ns = (FamilySymbol)src.Duplicate(name);
            double k = (double)dMm / d0;
            var iso = Iso[dMm];
            foreach (Parameter p in ns.Parameters)
            {
                if (p.IsReadOnly || p.Definition == null) continue;
                try
                {
                    if (p.StorageType == StorageType.Double && p.Definition.GetDataType() == SpecTypeId.Length)
                    {
                        string n = p.Definition.Name;
                        double v = U.Mm(p.AsDouble());
                        double nv = n == "d" ? dMm : n == "s" ? iso.s : n == "e" ? iso.e : n == "a" ? iso.e / 2 : n == "k" ? iso.k : n == "m" ? iso.m
                                  : n == "h" ? iso.h : n == "d1" ? iso.d1 : n == "d2" ? iso.d2 : n == "d1/2" ? iso.d1 / 2 : n == "d2/2" ? iso.d2 / 2 : n == "r" ? dMm / 2.0
                                  : Math.Round(v * k, 1);
                        if (Math.Abs(nv - v) > 1e-6) p.Set(U.Ft(nv));
                    }
                    else if (p.StorageType == StorageType.String)
                    {
                        var v = p.AsString();
                        if (string.IsNullOrEmpty(v)) continue;
                        var nv = v.Replace("M" + d0, "M" + dMm).Replace("М" + d0, "М" + dMm);
                        if (nv != v) p.Set(nv);
                    }
                }
                catch (Exception ex) { Log.Write($"Bolt type {name}: parameter {p.Definition.Name} not set ({ex.Message})"); }
            }
            Log.Write($"Created bolt type {name} from M{d0}");
            return ns;
        }

        static void SetText(Element e, string name, string value)
        {
            var p = e.LookupParameter(name);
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
