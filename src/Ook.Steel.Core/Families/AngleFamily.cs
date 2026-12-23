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
        public double A, B, T, R, R2;
        /// <summary>EN 10056-1 size (default since Pavel 2026-12-22); false = ДСТУ 2251/2255 size of Pavel's families.</summary>
        public bool En;
        public bool Equal => Math.Abs(A - B) < 0.01;
        public string Name => "L" + (Equal ? U.F(A) : U.F(A) + "x" + U.F(B)) + "x" + U.F(T);
        public override string ToString() => Name;
    }

    /// <summary>Loads the angle families (embedded, loaded when missing) and finds their types. Shared by every connection with angles.</summary>
    public static class AngleFamily
    {
        static readonly (double a, double b, double t, double r)[] EqualData = { (20, 20, 3, 3.5), (20, 20, 4, 3.5), (25, 25, 3, 3.5), (25, 25, 4, 3.5), (28, 28, 3, 4), (30, 30, 3, 4), (30, 30, 4, 4), (32, 32, 3, 4.5), (32, 32, 4, 4.5), (35, 35, 3, 4.5), (35, 35, 4, 4.5), (35, 35, 5, 4.5), (40, 40, 3, 5), (40, 40, 4, 5), (40, 40, 5, 5), (45, 45, 3, 5), (45, 45, 4, 5), (45, 45, 5, 5), (50, 50, 3, 5.5), (50, 50, 4, 5.5), (50, 50, 5, 5.5), (50, 50, 6, 5.5), (56, 56, 4, 6), (56, 56, 5, 6), (63, 63, 4, 7), (63, 63, 5, 7), (63, 63, 6, 7), (70, 70, 4.5, 8), (70, 70, 5, 8), (70, 70, 6, 8), (70, 70, 7, 8), (70, 70, 8, 8), (75, 75, 5, 9), (75, 75, 6, 9), (75, 75, 7, 9), (75, 75, 8, 9), (75, 75, 9, 9), (80, 80, 5.5, 9), (80, 80, 6, 9), (80, 80, 7, 9), (80, 80, 8, 9), (90, 90, 6, 10), (90, 90, 7, 10), (90, 90, 8, 10), (90, 90, 9, 10), (100, 100, 6.5, 12), (100, 100, 7, 12), (100, 100, 8, 12), (100, 100, 10, 12), (100, 100, 12, 12), (100, 100, 14, 12), (100, 100, 16, 12), (110, 110, 7, 12), (110, 110, 8, 12), (125, 125, 8, 14), (125, 125, 9, 14), (125, 125, 10, 14), (125, 125, 12, 14), (125, 125, 14, 14), (125, 125, 16, 14), (140, 140, 9, 14), (140, 140, 10, 14), (140, 140, 12, 14), (160, 160, 10, 16), (160, 160, 11, 16), (160, 160, 12, 16), (160, 160, 14, 16), (160, 160, 16, 16), (160, 160, 18, 16), (160, 160, 20, 16), (180, 180, 11, 16), (180, 180, 12, 16), (200, 200, 12, 18), (200, 200, 13, 18), (200, 200, 14, 18), (200, 200, 16, 18), (200, 200, 20, 18), (200, 200, 25, 18), (200, 200, 30, 18), (220, 220, 14, 21), (220, 220, 16, 21), (250, 250, 16, 24), (250, 250, 18, 24), (250, 250, 20, 24), (250, 250, 22, 24), (250, 250, 25, 24), (250, 250, 28, 24), (250, 250, 30, 24), (250, 250, 35, 24) };
        static readonly (double a, double b, double t, double r)[] UnequalData = { (25, 16, 3, 3.5), (30, 20, 3, 3.5), (30, 20, 4, 3.6), (32, 20, 3, 3.7), (32, 20, 4, 3.8), (40, 25, 3, 3.9), (40, 25, 4, 3.1), (40, 25, 5, 4), (40, 30, 4, 4.1), (40, 30, 5, 4.2), (45, 28, 3, 5), (45, 28, 4, 5.1), (50, 32, 3, 5.5), (50, 32, 4, 5.6), (56, 36, 4, 6), (56, 36, 5, 6.1), (63, 40, 4, 6.2), (63, 40, 5, 7), (63, 40, 6, 7.1), (63, 40, 8, 7.2), (65, 50, 5, 6), (65, 50, 6, 6.1), (65, 50, 7, 6.2), (65, 50, 8, 6.3), (70, 45, 5, 7.5), (75, 60, 5, 8), (75, 60, 6, 8.1), (75, 60, 7, 8.2), (75, 60, 8, 8.3), (80, 50, 5, 8.4), (80, 50, 6, 8.5), (80, 60, 6, 8), (80, 60, 7, 8.1), (80, 60, 8, 8.2), (90, 56, 5.5, 8.3), (90, 56, 6, 9), (90, 56, 8, 9.1), (100, 63, 6, 9.2), (100, 63, 7, 9.3), (100, 63, 8, 9.4), (100, 63, 10, 9.5), (100, 65, 7, 10), (100, 65, 8, 10.1), (100, 65, 10, 10.2), (110, 70, 6.5, 10.3), (110, 70, 8, 10.4), (125, 80, 7, 11), (125, 80, 8, 11.1), (125, 80, 10, 11.2), (125, 80, 12, 11.3), (140, 90, 8, 12), (140, 90, 10, 12.1), (160, 100, 9, 13), (160, 100, 10, 13.1), (160, 100, 12, 13.2), (160, 100, 14, 13.3), (180, 110, 10, 13.4), (180, 110, 12, 13.5), (200, 125, 11, 14), (200, 125, 12, 14.1), (200, 125, 14, 14.2), (200, 125, 16, 14.3) };
        // EN 10056-1 (a, b, t, r1 root, r2 toe), from the EN 10056-1 tables published by stockists (mesteel.com, normtorial.com)
        static readonly (double a, double b, double t, double r1, double r2)[] EqualEnData = { (20, 20, 3, 3.5, 2), (25, 25, 3, 3.5, 2), (25, 25, 4, 3.5, 2), (30, 30, 3, 5, 2.5), (30, 30, 4, 5, 2.5), (30, 30, 5, 5, 2.5), (35, 35, 4, 5, 2.5), (35, 35, 5, 5, 2.5), (40, 40, 4, 6, 3), (40, 40, 5, 6, 3), (40, 40, 6, 6, 3), (45, 45, 4, 7, 3.5), (45, 45, 5, 7, 3.5), (45, 45, 6, 7, 3.5), (50, 50, 4, 7, 3.5), (50, 50, 5, 7, 3.5), (50, 50, 6, 7, 3.5), (50, 50, 7, 7, 3.5), (50, 50, 8, 7, 3.5), (55, 55, 6, 8, 4), (60, 60, 5, 8, 4), (60, 60, 6, 8, 4), (60, 60, 7, 8, 4), (60, 60, 8, 8, 4), (60, 60, 10, 8, 4), (65, 65, 7, 9, 4.5), (65, 65, 9, 9, 4.5), (70, 70, 6, 9, 4.5), (70, 70, 7, 9, 4.5), (70, 70, 9, 9, 4.5), (70, 70, 10, 9, 4.5), (75, 75, 6, 9, 4.5), (75, 75, 7, 9, 4.5), (75, 75, 8, 9, 4.5), (80, 80, 6, 10, 5), (80, 80, 8, 10, 5), (80, 80, 10, 10, 5), (90, 90, 6, 11, 5.5), (90, 90, 7, 11, 5.5), (90, 90, 8, 11, 5.5), (90, 90, 9, 11, 5.5), (90, 90, 10, 11, 5.5), (90, 90, 11, 11, 5.5), (100, 100, 8, 12, 6), (100, 100, 10, 12, 6), (100, 100, 12, 12, 6), (100, 100, 15, 12, 6), (110, 110, 10, 13, 6.5), (110, 110, 12, 13, 6.5), (120, 120, 8, 13, 6.5), (120, 120, 10, 13, 6.5), (120, 120, 11, 13, 6.5), (120, 120, 12, 13, 6.5), (120, 120, 13, 13, 6.5), (120, 120, 15, 13, 6.5), (130, 130, 12, 14, 7), (140, 140, 10, 15, 7.5), (140, 140, 13, 15, 7.5), (150, 150, 10, 16, 8), (150, 150, 12, 16, 8), (150, 150, 14, 16, 8), (150, 150, 15, 16, 8), (150, 150, 18, 16, 8), (160, 160, 14, 17, 8.5), (160, 160, 15, 17, 8.5), (160, 160, 16, 17, 8.5), (160, 160, 17, 17, 8.5), (180, 180, 13, 18, 9), (180, 180, 14, 18, 9), (180, 180, 15, 18, 9), (180, 180, 16, 18, 9), (180, 180, 17, 18, 9), (180, 180, 18, 18, 9), (180, 180, 19, 18, 9), (180, 180, 20, 18, 9), (200, 200, 15, 18, 9), (200, 200, 16, 18, 9), (200, 200, 17, 18, 9), (200, 200, 18, 18, 9), (200, 200, 19, 18, 9), (200, 200, 20, 18, 9), (200, 200, 21, 18, 9), (200, 200, 22, 18, 9), (200, 200, 23, 18, 9), (200, 200, 24, 18, 9), (200, 200, 25, 18, 9), (200, 200, 26, 18, 9) };
        static readonly (double a, double b, double t, double r1, double r2)[] UnequalEnData = { (30, 20, 3, 4, 2), (30, 20, 4, 4, 2), (40, 20, 4, 4, 2), (40, 25, 4, 4, 2), (45, 30, 4, 4.5, 2.25), (50, 30, 5, 5, 2.5), (60, 30, 5, 5, 2.5), (60, 40, 5, 6, 3), (60, 40, 6, 6, 3), (65, 50, 5, 6, 3), (70, 50, 6, 7, 3.5), (75, 50, 6, 7, 3.5), (75, 50, 8, 7, 3.5), (80, 40, 6, 7, 3.5), (80, 40, 8, 7, 3.5), (80, 60, 7, 8, 4), (100, 50, 6, 8, 4), (100, 50, 8, 8, 4), (100, 65, 7, 10, 5), (100, 65, 8, 10, 5), (100, 65, 10, 10, 5), (100, 75, 8, 10, 5), (100, 75, 10, 10, 5), (100, 75, 12, 10, 5), (120, 80, 8, 11, 5.5), (120, 80, 10, 11, 5.5), (120, 80, 12, 11, 5.5), (125, 75, 8, 11, 5.5), (125, 75, 10, 11, 5.5), (125, 75, 12, 11, 5.5), (135, 65, 8, 11, 5.5), (135, 65, 10, 11, 5.5), (150, 75, 9, 12, 6), (150, 75, 10, 12, 6), (150, 75, 12, 12, 6), (150, 75, 15, 12, 6), (150, 90, 10, 12, 6), (150, 90, 11, 12, 6), (150, 90, 12, 12, 6), (150, 90, 15, 12, 6), (150, 100, 10, 12, 6), (150, 100, 12, 12, 6), (150, 100, 14, 12, 6), (200, 100, 10, 15, 7.5), (200, 100, 12, 15, 7.5), (200, 100, 15, 15, 7.5), (200, 150, 12, 15, 7.5), (200, 150, 15, 15, 7.5) };

        /// <summary>Sizes offered by the plugin: EN 10056-1 (Pavel 2026-12-22: European standards by default).</summary>
        public static readonly List<AngleSize> Equal = EqualEnData.Select(x => new AngleSize { A = x.a, B = x.b, T = x.t, R = x.r1, R2 = x.r2, En = true }).ToList();
        public static readonly List<AngleSize> Unequal = UnequalEnData.Select(x => new AngleSize { A = x.a, B = x.b, T = x.t, R = x.r1, R2 = x.r2, En = true }).ToList();
        /// <summary>ДСТУ 2251/2255 sizes (Pavel's families): still read so connections saved with them rebuild.</summary>
        public static readonly List<AngleSize> EqualDstu = EqualData.Select(x => new AngleSize { A = x.a, B = x.b, T = x.t, R = x.r }).ToList();
        public static readonly List<AngleSize> UnequalDstu = UnequalData.Select(x => new AngleSize { A = x.a, B = x.b, T = x.t, R = x.r }).ToList();
        public static IEnumerable<AngleSize> All => Equal.Concat(Unequal);

        /// <summary>Size from a plugin label ("L90x8", "L140x90x10"; Cyrillic х and × accepted); null when unknown.</summary>
        public static AngleSize Parse(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            var p = s.Trim().TrimStart('L', 'l', 'Л').Replace('х', 'x').Replace('×', 'x').Replace('Х', 'x').Split('x');
            var v = new List<double>();
            foreach (var q in p) { if (!double.TryParse(q.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return null; v.Add(d); }
            bool Eq(AngleSize a) => Math.Abs(a.A - v[0]) < 0.01 && Math.Abs(a.T - v[1]) < 0.01;
            bool Un(AngleSize a) => Math.Abs(a.A - v[0]) < 0.01 && Math.Abs(a.B - v[1]) < 0.01 && Math.Abs(a.T - v[2]) < 0.01;
            if (v.Count == 2) return Equal.FirstOrDefault(Eq) ?? EqualDstu.FirstOrDefault(Eq);
            if (v.Count == 3) return Unequal.FirstOrDefault(Un) ?? UnequalDstu.FirstOrDefault(Un);
            return null;
        }

        /// <summary>Bolt gauge from the heel ("риска", single row, ГОСТ 8509 practice; 0.55·b rounded to 5 for wider legs).</summary>
        public static double Gauge(double leg)
        {
            var tab = new (double b, double w)[] { (40, 22), (45, 25), (50, 30), (56, 30), (60, 35), (63, 35), (65, 35), (70, 40), (75, 40), (80, 45), (90, 50), (100, 55), (110, 60), (125, 70) };
            foreach (var x in tab) if (Math.Abs(x.b - leg) < 0.5) return x.w;
            return U.Ceil5(0.55 * leg - 2.5);
        }

        public static readonly string[] EqualNames = { "Уголок равнополочный (ДСТУ 2251-93)", "Уголок равнополочный ДСТУ 2251-93" };
        public static readonly string[] UnequalNames = { "Уголок неравнополочный (ДСТУ 2255-93)", "Уголок неравнополочный ДСТУ 2255-93" };
        public static readonly string[] EqualEnNames = { "Equal Angle (EN 10056-1)" };
        public static readonly string[] UnequalEnNames = { "Unequal Angle (EN 10056-1)" };
        public const string EnStandard = "EN 10056-1";
        /// <summary>Angle of the plugin, EN or ДСТУ.</summary>
        internal static bool Is(string family) => family != null && EqualNames.Concat(UnequalNames).Concat(EqualEnNames).Concat(UnequalEnNames).Contains(family);
        static string[] Names(bool equal, bool en) => en ? (equal ? EqualEnNames : UnequalEnNames) : (equal ? EqualNames : UnequalNames);

        static Family FindFamily(Document doc, bool equal, bool en)
        {
            var f = FamilyService.Find(doc, Names(equal, en));
            if (f != null || en) return f;
            string key = equal ? "2251" : "2255";
            return new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
                .FirstOrDefault(x => x.Name.Contains(key) && x.FamilyCategory != null && Ids.Value(x.FamilyCategory.Id) == (long)BuiltInCategory.OST_StructuralFraming);
        }

        /// <summary>Must be called inside a transaction. EN sizes go to an EN family of their own: the same embedded family
        /// loaded under the EN name, whose types the plugin makes from the EN 10056-1 table.</summary>
        public static Family Ensure(Document doc, bool equal, bool en = true)
        {
            var f = FindFamily(doc, equal, en);
            if (f != null) return f;
            if (!en) throw new OokException("This connection uses DSTU angles and their family is no longer in the project. Choose an EN 10056-1 size.");
            var path = FamilyService.ExtractResource(equal ? "AngleEqual.rfa" : "AngleUnequal.rfa", Names(equal, en)[0] + ".rfa");
            if (!doc.LoadFamily(path, out f)) throw new OokException("Could not load the angle family.");
            Log.Write("Loaded angle family " + f.Name);
            return f;
        }

        static string Text(FamilySymbol s, string name) => ParamNames.Get(s, name)?.AsString() ?? "";
        static bool IsEn(FamilySymbol s) => Text(s, ParamNames.Standard).Contains("10056") || s.Name.EndsWith(" EN", StringComparison.Ordinal) || s.Name.EndsWith(" EN_ook", StringComparison.Ordinal);

        /// <summary>Family type of this size (matched by the type dimensions b/t or bh/bw/t); duplicated from a type of the same
        /// family with the dimensions set when the family has no such type. Inside a transaction.</summary>
        public static FamilySymbol Type(Document doc, AngleSize a)
        {
            var f = Ensure(doc, a.Equal, a.En);
            var syms = FamilyService.Symbols(f).ToList();
            double? L(FamilySymbol s, string n) { var v = FamilyService.TypeLength(s, n); return v.HasValue ? U.Mm(v.Value) : (double?)null; }
            bool Same(double? v, double w) => v.HasValue && Math.Abs(v.Value - w) < 0.05;
            bool Match(FamilySymbol s) => a.Equal ? Same(L(s, "b"), a.A) && Same(L(s, "t"), a.T)
                : (Same(L(s, "bh"), a.A) && Same(L(s, "bw"), a.B) || Same(L(s, "bh"), a.B) && Same(L(s, "bw"), a.A)) && Same(L(s, "t"), a.T);
            var hit = syms.FirstOrDefault(s => Match(s) && IsEn(s) == a.En);
            if (hit != null) { if (!hit.IsActive) hit.Activate(); return hit; }
            if (!a.En) throw new OokException($"Angle family '{f.Name}' has no type {a.Name}.");
            return MakeEnType(doc, f, syms, a);
        }

        /// <summary>"90x9 EN", "150x90x10 EN".</summary>
        internal static string EnTypeName(AngleSize a) => a.Name.Substring(1) + " EN";
        /// <summary>Toe radius for the model: at least 1 mm of the leg thickness stays straight. Revit draws no edge shorter than 0.8 mm, and a
        /// section with one (L90x6: 6 - 5.5) comes out with no solid at all.</summary>
        static double ToeRadius(AngleSize a) => Math.Min(a.R2, a.T - 1);
        /// <summary>Type values of an EN 10056-1 size by parameter name, numbers in Revit units.</summary>
        internal static (Dictionary<string, double> num, Dictionary<string, string> txt) EnValues(AngleSize a)
        {
            var sp = Section(a); string label = a.Name.Substring(1);
            // Pavel's families keep A in cm² values on a mm² parameter and W in cm³ as a number: same convention here
            var num = new Dictionary<string, double> { ["t"] = U.Ft(a.T), ["ra"] = U.Ft(a.R), ["ri"] = U.Ft(ToeRadius(a)), ["xa"] = U.Ft(sp.x0),
                ["A"] = sp.area / 100 / (304.8 * 304.8), ["W"] = sp.w / 1000, [ParamNames.MassPerMetre] = Math.Round(sp.area * 7.85e-3, 2) };
            if (a.Equal) num["b"] = U.Ft(a.A); else { num["bh"] = U.Ft(a.A); num["bw"] = U.Ft(a.B); num["ya"] = U.Ft(sp.y0); }
            return (num, new Dictionary<string, string> { [ParamNames.ProfileName] = "L" + label, [ParamNames.Profile] = "L" + label, [ParamNames.Standard] = EnStandard,
                [ParamNames.Description] = a.Equal ? "Hot-rolled equal leg angle" : "Hot-rolled unequal leg angle" });
        }

        /// <summary>New EN 10056-1 type: duplicated from any type of the family, dimensions and section data set from the table.
        /// The first time, the ДСТУ types that came with the embedded family and are not used are deleted.</summary>
        static FamilySymbol MakeEnType(Document doc, Family f, List<FamilySymbol> syms, AngleSize a)
        {
            string name = EnTypeName(a);
            var ns = (FamilySymbol)syms[0].Duplicate(syms.Any(x => x.Name == name) ? name + "_ook" : name);
            var (num, txt) = EnValues(a);
            foreach (var kv in num) { var p = ParamNames.Get(ns, kv.Key); if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double) p.Set(kv.Value); }
            foreach (var kv in txt) { var p = ParamNames.Get(ns, kv.Key); if (p != null && !p.IsReadOnly && p.StorageType == StorageType.String) p.Set(kv.Value); }
            // a standard and a wording typed by the user go over to the new size: "L 90x9" gives "L 100x10"
            if (syms.FirstOrDefault(IsEn) is FamilySymbol old && Schedules.Split(Text(old, ParamNames.ProfileName)) is (string, string) word && ParamNames.Get(ns, ParamNames.ProfileName) is Parameter pn && !pn.IsReadOnly) pn.Set(word.Item1 + EnTypeName(a).Replace(" EN", ""));
            if (syms.FirstOrDefault(IsEn) is FamilySymbol like && Text(like, ParamNames.Standard) != "" && ParamNames.Get(ns, ParamNames.Standard) is Parameter st && !st.IsReadOnly) st.Set(Text(like, ParamNames.Standard));
            if (syms.FirstOrDefault(IsEn) is FamilySymbol text && Text(text, ParamNames.Description) != "" && ParamNames.Get(ns, ParamNames.Description) is Parameter de && !de.IsReadOnly) de.Set(Text(text, ParamNames.Description));
            if (!ns.IsActive) ns.Activate();
            Log.Write($"Created angle type {ns.Name} ({EnStandard})");
            if (syms.All(x => !IsEn(x)))
            {
                var used = new HashSet<long>(new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                    .Where(i => i.Symbol?.Family?.Id == f.Id).Select(i => Ids.Value(i.Symbol.Id)));
                var drop = syms.Where(x => !used.Contains(Ids.Value(x.Id))).Select(x => x.Id).ToList();
                try { if (drop.Count > 0) doc.Delete(drop); Log.Write($"Removed {drop.Count} ДСТУ types from {f.Name}"); }
                catch (Exception ex) { Log.Write("ДСТУ types not removed: " + ex.Message); }
            }
            return ns;
        }

        /// <summary>Section data of an angle (mm): area with the root/toe fillets (EN 10056-1 formula), centroid from the back of
        /// the long leg (x0) and of the short leg (y0), and the elastic modulus about the axis parallel to the short leg (legs as rectangles).</summary>
        public static (double area, double x0, double y0, double w) Section(AngleSize a)
        {
            double t = a.T, h = a.A, b = a.B;
            double A1 = t * h, A2 = (b - t) * t;
            double y0 = (A1 * h / 2 + A2 * t / 2) / (A1 + A2);
            double x0 = (A1 * t / 2 + A2 * (t + (b - t) / 2)) / (A1 + A2);
            double I = t * h * h * h / 12 + A1 * Math.Pow(h / 2 - y0, 2) + (b - t) * t * t * t / 12 + A2 * Math.Pow(t / 2 - y0, 2);
            double area = t * (h + b - t) + 0.215 * (a.R * a.R - 2 * a.R2 * a.R2);
            return (area, x0, y0, I / (h - y0));
        }
    }
}
