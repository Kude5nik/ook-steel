using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Families
{
    /// <summary>Blind bolts for closed sections (Pavel 2026-12-23: no bolt family of their own): types of the ordinary bolt family without the nut,
    /// named as special bolts for schedules. The nut is switched off by the type parameter "Show Nut", added to the family of a project the
    /// first time a blind bolt is needed. Sizes: Lindapter Hollo-Bolt, hexagonal head (type HB), product data sheet.</summary>
    public static class BlindBolt
    {
        const string Prefix = "Blind bolt M";
        public static bool Is(FamilySymbol s) => s != null && s.Name.StartsWith(Prefix, StringComparison.Ordinal);
        public static string TypeName(int d) => $"{Prefix}{d} (Hollo-Bolt or similar)";

        public class Size
        {
            /// <summary>Hole, collar diameter and height, least distance from the hole centre to the inner side of the tube wall beside it,
            /// least thickness of the outer plate (mm).</summary>
            public double Hole, Collar, CollarH, Side, Outer;
            /// <summary>Least clamped thickness, then for each length the largest one.</summary>
            public double GripMin; public (double L, double GripMax)[] Lengths;
        }

        public static readonly Dictionary<int, Size> Sizes = new Dictionary<int, Size>
        {
            [10] = new Size { Hole = 18, Collar = 29, CollarH = 6, Side = 22.5, GripMin = 3, Lengths = new[] { (55.0, 22.0), (70, 41), (90, 60) } },
            [12] = new Size { Hole = 20, Collar = 32, CollarH = 7, Side = 25, GripMin = 3, Lengths = new[] { (60.0, 25.0), (80, 47), (100, 69) } },
            [16] = new Size { Hole = 26, Collar = 38, CollarH = 8, Side = 32.5, Outer = 8, GripMin = 12, Lengths = new[] { (75.0, 29.0), (100, 50), (120, 71) } },
            [20] = new Size { Hole = 33, Collar = 51, CollarH = 10, Side = 33, Outer = 8, GripMin = 12, Lengths = new[] { (90.0, 34.0), (120, 60), (150, 86) } },
        };

        /// <summary>Bolt length for a clamped thickness; the longest one when the package is too thick.</summary>
        public static double Length(int d, double grip)
        {
            var l = Sizes[d].Lengths;
            foreach (var (len, max) in l) if (grip <= max + 1e-6) return len;
            return l.Last().L;
        }

        static void Line(string s) => Log.Write("BLIND BOLT " + s);
        static bool HasSwitch(Family f) => FamilyService.Symbols(f).FirstOrDefault()?.LookupParameter(ParamNames.ShowNut) != null;

        class KeepValues : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool inUse, out bool overwrite) { overwrite = false; return true; }
            public bool OnSharedFamilyFound(Family f, bool inUse, out FamilySource source, out bool overwrite) { source = FamilySource.Family; overwrite = false; return true; }
        }

        static void Do(Document d, string what, Action a)
        {
            using (var t = new Transaction(d, what))
            {
                SelfTest.Quiet(t); t.Start(); a(); d.Regenerate();
                if (t.Commit() != TransactionStatus.Committed) throw new OokException(what + ": rolled back");
            }
        }

        /// <summary>Call outside a transaction, after the bolt family is loaded. When the family cannot be changed the bolts are built with the
        /// nut shown and Type notes it.</summary>
        public static void Prepare(Document doc)
        {
            try
            {
                Family f = null; Do(doc, "Load Ook families", () => f = FamilyService.EnsureBolts(doc));
                if (HasSwitch(f)) return;
                var fd = doc.EditFamily(f);
                try { AddSwitch(fd); fd.LoadFamily(doc, new KeepValues()); }
                finally { fd.Close(false); }
                // ordinary types keep their nut whatever value the new parameter got
                Do(doc, "Ook bolt types", () =>
                {
                    foreach (var s in FamilyService.Symbols(FamilyService.EnsureBolts(doc)).Where(s => !Is(s)))
                    { var p = s.LookupParameter(ParamNames.ShowNut); if (p != null && !p.IsReadOnly && p.AsInteger() != 1) p.Set(1); }
                });
                Line("the family has the nut switch");
            }
            catch (Exception ex) { Line("nut switch: " + ex); }
        }

        /// <summary>Adds the type parameter "Show Nut" (on) to an open bolt family and links the main nut to it; the lock nut has its own switch.</summary>
        public static void AddSwitch(Document fd)
        {
            var fm = fd.FamilyManager; string current = fm.CurrentType?.Name;
            var nuts = new FilteredElementCollector(fd).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
                .Where(i => (i.Symbol.FamilyName.IndexOf("Nut", StringComparison.OrdinalIgnoreCase) >= 0 || i.Symbol.FamilyName.IndexOf("гайк", StringComparison.OrdinalIgnoreCase) >= 0)
                    && i.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM) is Parameter v && fm.GetAssociatedFamilyParameter(v) == null).ToList();
            if (nuts.Count == 0) throw new OokException("no nut without a visibility switch in the bolt family");
            Do(fd, "nut switch", () => fm.AddParameter(ParamNames.ShowNut, GroupTypeId.Graphics, SpecTypeId.Boolean.YesNo, false));
            FamilyParameter P() => fm.get_Parameter(ParamNames.ShowNut);
            // one transaction per type: changes to several types in one ran into each other (BoltFamilyMake)
            foreach (var n in fm.Types.Cast<FamilyType>().Select(t => t.Name).Where(n => !string.IsNullOrWhiteSpace(n)).ToList())
            {
                Do(fd, "type", () => fm.CurrentType = fm.Types.Cast<FamilyType>().First(t => t.Name == n));
                Do(fd, "nut on", () => fm.Set(P(), 1));
            }
            Do(fd, "link the nut", () => { foreach (var i in nuts) fm.AssociateElementParameterToFamilyParameter(i.get_Parameter(BuiltInParameter.IS_VISIBLE_PARAM), P()); });
            // "Bolt Standard" is a formula for all types: a blind bolt is not an ISO 4014 bolt
            foreach (var (name, blind) in new[] { ("Bolt Standard", "Blind bolt, Hollo-Bolt or similar"), ("Nut Standard", "-") })
                try
                {
                    var p = ParamNames.Get(fm, name); if (p == null || !p.IsDeterminedByFormula || !p.Formula.StartsWith("\"", StringComparison.Ordinal)) continue;
                    var was = p.Formula; Do(fd, "standard", () => fm.SetFormula(p, $"if({ParamNames.ShowNut}, {was}, \"{blind}\")"));
                }
                catch (Exception ex) { Line(name + ": " + ex.Message); }
            if (current != null) Do(fd, "current type", () => fm.CurrentType = fm.Types.Cast<FamilyType>().First(t => t.Name == current));
            Line($"{fd.Title}: switch linked to {nuts.Count} nut(s)");
        }

        /// <summary>Type of a blind bolt, made from the ordinary one of the same size. Inside a transaction.</summary>
        public static FamilySymbol Type(Document doc, int d)
        {
            if (!Sizes.TryGetValue(d, out var z)) throw new OokException($"There is no blind bolt M{d}: use M10, M12, M16 or M20.");
            var s = FamilyService.Symbols(FamilyService.EnsureBolts(doc)).FirstOrDefault(x => x.Name == TypeName(d));
            if (s == null)
            {
                s = (FamilySymbol)FamilyService.BoltType(doc, d).Duplicate(TypeName(d));
                Line("created type " + s.Name);
                foreach (var (g, v) in new[] { (FamilyService.StandardGuid, "Hollo-Bolt"), (FamilyService.NameGuid, Lang.T("Blind bolt") + " M" + d) })
                    if (s.get_Parameter(g) is Parameter q && !q.IsReadOnly) q.Set(v);
            }
            void Num(string n, double v) { var p = ParamNames.Get(s, n); if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double && Math.Abs(p.AsDouble() - v) > 1e-9) p.Set(v); }
            void Off(string n) { var p = ParamNames.Get(s, n); if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Integer && p.AsInteger() != 0) p.Set(0); }
            void Text(Parameter p, string v) { if (p != null && !p.IsReadOnly && p.StorageType == StorageType.String && p.AsString() != v) p.Set(v); }
            Num(ParamNames.HoleDiameter, U.Ft(z.Hole)); Num("d2", U.Ft(z.Collar)); Num("h", U.Ft(z.CollarH)); // the washer under the head is the collar
            Num(ParamNames.NutMass, 0); Num(ParamNames.WasherMass, 0);
            Off(ParamNames.ShowNut); Off(ParamNames.LockNut); Off(ParamNames.WasherNut);
            Text(ParamNames.Get(s, "Bolt Designation"), $"Blind bolt M{d}, Hollo-Bolt or similar"); Text(ParamNames.Get(s, "Nut Designation"), "-"); Text(ParamNames.Get(s, "Washer Designation"), "-");
            Text(ParamNames.Get(s, ParamNames.StrengthClass), "8.8"); Text(s.LookupParameter(ParamNames.BoltGrade), "8.8");
            Text(s.get_Parameter(BuiltInParameter.ALL_MODEL_DESCRIPTION), $"Special blind bolt M{d} for closed sections (Hollo-Bolt type)");
            Text(s.get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_COMMENTS), $"Special bolt, tightened from one side. Hole {U.F(z.Hole)} mm. Do not replace with an ordinary bolt: its nut cannot be fitted inside the tube.");
            var nut = s.LookupParameter(ParamNames.ShowNut);
            if (nut == null || nut.AsInteger() != 0)
            {
                const string note = "The nut of the blind bolts could not be hidden in this project: switch it off in the bolt family";
                if (!Flow.Warnings.Contains(note)) Flow.Warnings.Add(note);
            }
            if (!s.IsActive) s.Activate();
            return s;
        }
    }
}
