using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Families
{
    /// <summary>Rolled angle sizes (Pavel's families: equal ДСТУ 2251-93, unequal ДСТУ 2255-93). Legs and thickness in mm,
    /// A = first (long) leg, B = second leg, R = root radius. Names are plugin labels ("L90x8", "L140x90x10");
    /// family types are found by their dimensions, not by name.</summary>
    public class AngleSize
    {
        public double A, B, T, R;
        public bool Equal => Math.Abs(A - B) < 0.01;
        public string Name => "L" + (Equal ? U.F(A) : U.F(A) + "x" + U.F(B)) + "x" + U.F(T);
        public override string ToString() => Name;
    }

    /// <summary>Loads the angle families (embedded, loaded when missing) and finds their types. Shared by every connection with angles.</summary>
    public static class AngleFamily
    {
        static readonly (double a, double b, double t, double r)[] EqualData = { (20, 20, 3, 3.5), (20, 20, 4, 3.5), (25, 25, 3, 3.5), (25, 25, 4, 3.5), (28, 28, 3, 4), (30, 30, 3, 4), (30, 30, 4, 4), (32, 32, 3, 4.5), (32, 32, 4, 4.5), (35, 35, 3, 4.5), (35, 35, 4, 4.5), (35, 35, 5, 4.5), (40, 40, 3, 5), (40, 40, 4, 5), (40, 40, 5, 5), (45, 45, 3, 5), (45, 45, 4, 5), (45, 45, 5, 5), (50, 50, 3, 5.5), (50, 50, 4, 5.5), (50, 50, 5, 5.5), (50, 50, 6, 5.5), (56, 56, 4, 6), (56, 56, 5, 6), (63, 63, 4, 7), (63, 63, 5, 7), (63, 63, 6, 7), (70, 70, 4.5, 8), (70, 70, 5, 8), (70, 70, 6, 8), (70, 70, 7, 8), (70, 70, 8, 8), (75, 75, 5, 9), (75, 75, 6, 9), (75, 75, 7, 9), (75, 75, 8, 9), (75, 75, 9, 9), (80, 80, 5.5, 9), (80, 80, 6, 9), (80, 80, 7, 9), (80, 80, 8, 9), (90, 90, 6, 10), (90, 90, 7, 10), (90, 90, 8, 10), (90, 90, 9, 10), (100, 100, 6.5, 12), (100, 100, 7, 12), (100, 100, 8, 12), (100, 100, 10, 12), (100, 100, 12, 12), (100, 100, 14, 12), (100, 100, 16, 12), (110, 110, 7, 12), (110, 110, 8, 12), (125, 125, 8, 14), (125, 125, 9, 14), (125, 125, 10, 14), (125, 125, 12, 14), (125, 125, 14, 14), (125, 125, 16, 14), (140, 140, 9, 14), (140, 140, 10, 14), (140, 140, 12, 14), (160, 160, 10, 16), (160, 160, 11, 16), (160, 160, 12, 16), (160, 160, 14, 16), (160, 160, 16, 16), (160, 160, 18, 16), (160, 160, 20, 16), (180, 180, 11, 16), (180, 180, 12, 16), (200, 200, 12, 18), (200, 200, 13, 18), (200, 200, 14, 18), (200, 200, 16, 18), (200, 200, 20, 18), (200, 200, 25, 18), (200, 200, 30, 18), (220, 220, 14, 21), (220, 220, 16, 21), (250, 250, 16, 24), (250, 250, 18, 24), (250, 250, 20, 24), (250, 250, 22, 24), (250, 250, 25, 24), (250, 250, 28, 24), (250, 250, 30, 24), (250, 250, 35, 24) };
        static readonly (double a, double b, double t, double r)[] UnequalData = { (25, 16, 3, 3.5), (30, 20, 3, 3.5), (30, 20, 4, 3.6), (32, 20, 3, 3.7), (32, 20, 4, 3.8), (40, 25, 3, 3.9), (40, 25, 4, 3.1), (40, 25, 5, 4), (40, 30, 4, 4.1), (40, 30, 5, 4.2), (45, 28, 3, 5), (45, 28, 4, 5.1), (50, 32, 3, 5.5), (50, 32, 4, 5.6), (56, 36, 4, 6), (56, 36, 5, 6.1), (63, 40, 4, 6.2), (63, 40, 5, 7), (63, 40, 6, 7.1), (63, 40, 8, 7.2), (65, 50, 5, 6), (65, 50, 6, 6.1), (65, 50, 7, 6.2), (65, 50, 8, 6.3), (70, 45, 5, 7.5), (75, 60, 5, 8), (75, 60, 6, 8.1), (75, 60, 7, 8.2), (75, 60, 8, 8.3), (80, 50, 5, 8.4), (80, 50, 6, 8.5), (80, 60, 6, 8), (80, 60, 7, 8.1), (80, 60, 8, 8.2), (90, 56, 5.5, 8.3), (90, 56, 6, 9), (90, 56, 8, 9.1), (100, 63, 6, 9.2), (100, 63, 7, 9.3), (100, 63, 8, 9.4), (100, 63, 10, 9.5), (100, 65, 7, 10), (100, 65, 8, 10.1), (100, 65, 10, 10.2), (110, 70, 6.5, 10.3), (110, 70, 8, 10.4), (125, 80, 7, 11), (125, 80, 8, 11.1), (125, 80, 10, 11.2), (125, 80, 12, 11.3), (140, 90, 8, 12), (140, 90, 10, 12.1), (160, 100, 9, 13), (160, 100, 10, 13.1), (160, 100, 12, 13.2), (160, 100, 14, 13.3), (180, 110, 10, 13.4), (180, 110, 12, 13.5), (200, 125, 11, 14), (200, 125, 12, 14.1), (200, 125, 14, 14.2), (200, 125, 16, 14.3) };
        public static readonly List<AngleSize> Equal = EqualData.Select(x => new AngleSize { A = x.a, B = x.b, T = x.t, R = x.r }).ToList();
        public static readonly List<AngleSize> Unequal = UnequalData.Select(x => new AngleSize { A = x.a, B = x.b, T = x.t, R = x.r }).ToList();
        public static IEnumerable<AngleSize> All => Equal.Concat(Unequal);

        /// <summary>Size from a plugin label ("L90x8", "L140x90x10"; Cyrillic х and × accepted); null when unknown.</summary>
        public static AngleSize Parse(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            var p = s.Trim().TrimStart('L', 'l', 'Л').Replace('х', 'x').Replace('×', 'x').Replace('Х', 'x').Split('x');
            var v = new List<double>();
            foreach (var q in p) { if (!double.TryParse(q.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return null; v.Add(d); }
            if (v.Count == 2) return Equal.FirstOrDefault(a => Math.Abs(a.A - v[0]) < 0.01 && Math.Abs(a.T - v[1]) < 0.01);
            if (v.Count == 3) return Unequal.FirstOrDefault(a => Math.Abs(a.A - v[0]) < 0.01 && Math.Abs(a.B - v[1]) < 0.01 && Math.Abs(a.T - v[2]) < 0.01);
            return null;
        }

        /// <summary>Bolt gauge from the heel ("риска", single row, ГОСТ 8509 practice; 0.55·b rounded to 5 for wider legs).</summary>
        public static double Gauge(double leg)
        {
            var tab = new (double b, double w)[] { (40, 22), (45, 25), (50, 30), (56, 30), (63, 35), (70, 40), (75, 40), (80, 45), (90, 50), (100, 55), (110, 60), (125, 70) };
            foreach (var x in tab) if (Math.Abs(x.b - leg) < 0.5) return x.w;
            return U.Ceil5(0.55 * leg - 2.5);
        }

        public static readonly string[] EqualNames = { "Уголок равнополочный (ДСТУ 2251-93)", "Уголок равнополочный ДСТУ 2251-93" };
        public static readonly string[] UnequalNames = { "Уголок неравнополочный (ДСТУ 2255-93)", "Уголок неравнополочный ДСТУ 2255-93" };

        static Family FindFamily(Document doc, bool equal)
        {
            var f = FamilyService.Find(doc, equal ? EqualNames : UnequalNames);
            if (f != null) return f;
            string key = equal ? "2251" : "2255";
            return new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
                .FirstOrDefault(x => x.Name.Contains(key) && x.FamilyCategory != null && Ids.Value(x.FamilyCategory.Id) == (long)BuiltInCategory.OST_StructuralFraming);
        }

        /// <summary>Must be called inside a transaction.</summary>
        public static Family Ensure(Document doc, bool equal)
        {
            var f = FindFamily(doc, equal);
            if (f != null) return f;
            var path = FamilyService.ExtractResource(equal ? "AngleEqual.rfa" : "AngleUnequal.rfa", EqualOrUnequal(equal)[0] + ".rfa");
            if (!doc.LoadFamily(path, out f)) throw new OokException("Could not load the angle family.");
            Log.Write("Loaded angle family " + f.Name);
            return f;
        }
        static string[] EqualOrUnequal(bool equal) => equal ? EqualNames : UnequalNames;

        /// <summary>Family type of this size (matched by the type dimensions b/t or bh/bw/t); duplicated from a type of the same
        /// family with the dimensions set when the family has no such type. Inside a transaction.</summary>
        public static FamilySymbol Type(Document doc, AngleSize a)
        {
            var f = Ensure(doc, a.Equal);
            var syms = FamilyService.Symbols(f).ToList();
            double? L(FamilySymbol s, string n) { var v = FamilyService.TypeLength(s, n); return v.HasValue ? U.Mm(v.Value) : (double?)null; }
            bool Same(double? v, double w) => v.HasValue && Math.Abs(v.Value - w) < 0.05;
            bool Match(FamilySymbol s) => a.Equal ? Same(L(s, "b"), a.A) && Same(L(s, "t"), a.T)
                : (Same(L(s, "bh"), a.A) && Same(L(s, "bw"), a.B) || Same(L(s, "bh"), a.B) && Same(L(s, "bw"), a.A)) && Same(L(s, "t"), a.T);
            var hit = syms.FirstOrDefault(Match);
            if (hit != null) { if (!hit.IsActive) hit.Activate(); return hit; }
            throw new OokException($"Angle family '{f.Name}' has no type {a.Name}.");
        }
    }
}
