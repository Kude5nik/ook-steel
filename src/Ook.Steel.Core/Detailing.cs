using System;
using System.Collections.Generic;
using Ook.Steel.Core.Families;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Detailing rules shared by every connection type (EN 1993-1-8 Table 3.3, 4.5; DBN V.2.6-198), so a change here
    /// applies to all connections at once. Each method appends checks to the list.
    /// </summary>
    public static class Detailing
    {
        public static int HoleClearance(int d) => d <= 14 ? 1 : d <= 24 ? 2 : 3; // EN 1090-2 normal holes
        public static double D0(int d) => d + HoleClearance(d);

        // Bolt placement by two norms: EN 1993-1-8 Table 3.3 and DBN V.2.6-198 Table 16.3 (steel with yield strength up to
        // 390 MPa; d0 = hole diameter, t = thinnest outer part). Defaults follow the stricter of the two. Breaking EN's
        // minimum is an error; breaking only DBN is a warning that names DBN. DBN's minimum pitch 2·d0 is below EN's.
        const string Dbn = " (DBN V.2.6-198)";

        /// <summary>Minimum distance to a rolled edge across the force: DBN asks no more than EN (1.2·d0).</summary>
        public const double Rolled = 1.2;
        /// <summary>Minimum distance along the force, or across it to a cut edge (DBN).</summary>
        public const double Cut = 1.5;

        /// <summary>Largest distance to an edge by the stricter norm: min(4t + 40; 4·d0; 8t).</summary>
        public static double MaxEdge(int d, double t) => Math.Min(4 * t + 40, MaxEdgeDbn(d, t));
        static double MaxEdgeDbn(int d, double t, double hole = 0) => Math.Min(4 * (hole > 0 ? hole : D0(d)), 8 * t);

        /// <summary>Largest pitch by the stricter norm: min(14t; 200; 8·d0; 12t).</summary>
        public static double MaxPitch(int d, double t) => Math.Min(Math.Min(14 * t, 200), MaxPitchDbn(d, t));
        static double MaxPitchDbn(int d, double t, double hole = 0) => Math.Min(8 * (hole > 0 ? hole : D0(d)), 12 * t);

        /// <summary>Default edge distance and pitch, reduced on a thin part (thickness t) to the upper limits,
        /// never below 1.5·d0 / 2.4·d0.</summary>
        public static double DefaultEdge(int d, double t) =>
            Math.Min(DefaultEdge(d), Math.Max(U.Ceil5(Cut * D0(d)), Math.Floor(MaxEdge(d, t) / 5) * 5));
        public static double DefaultPitch(int d, double t) =>
            Math.Min(DefaultPitch(d), Math.Max(U.Ceil5(2.4 * D0(d)), Math.Floor(MaxPitch(d, t) / 5) * 5));

        /// <summary>End or edge distance in a plate/flange: error below 1.2·d0 (EN), warning below dbn·d0 (Cut or Rolled).</summary>
        public static void EdgeMin(List<Check> L, string what, double e, int d, double dbn = Cut, double hole = 0)
        {
            double d0 = hole > 0 ? hole : D0(d);   // hole: other than the normal one (blind bolts)
            bool en = e >= 1.2 * d0 - 1e-6;
            if (!en || dbn <= 1.2) L.Add(Check.Rule(en, Severity.Error, $"{what} = {U.F(e)} ≥ 1.2·d0 = {U.F(1.2 * d0)} (EN 1993-1-8 Tab. 3.3)").NormIf(e >= d0 / 2 + 2));
            else L.Add(Check.Rule(e >= dbn * d0 - 1e-6, Severity.Warning, $"{what} = {U.F(e)} ≥ {U.F(dbn)}·d0 = {U.F(dbn * d0)}" + Dbn));
        }

        /// <summary>Edge distance upper limit (warning): 4t + 40 (EN), min(4·d0; 8t) (DBN).</summary>
        public static void EdgeMax(List<Check> L, string what, double e, int d, double t, double hole = 0)
        {
            double en = 4 * t + 40, dbn = MaxEdgeDbn(d, t, hole);
            if (e > en + 1e-6 || en <= dbn) L.Add(Check.Rule(e <= en + 1e-6, Severity.Warning, $"{what} = {U.F(e)} ≤ 4t + 40 = {U.F(en)} (EN 1993-1-8 Tab. 3.3)"));
            else L.Add(Check.Rule(e <= dbn + 1e-6, Severity.Warning, $"{what} = {U.F(e)} ≤ min(4·d0; 8t) = {U.F(dbn)}" + Dbn));
        }

        /// <summary>Pitch in the force direction (p1, factor 2.2) or across it (p2, factor 2.4), plus the upper limit
        /// min(14t; 200) (EN), min(8·d0; 12t) (DBN; dbnMax: false where the bolts are in two separate parts).</summary>
        public static void Pitch(List<Check> L, string what, double p, int d, bool across, double tmin, bool dbnMax = true, double hole = 0)
        {
            double f = across ? 2.4 : 2.2, d0 = hole > 0 ? hole : D0(d);
            L.Add(Check.Rule(p >= f * d0 - 1e-6, Severity.Error, $"{what} = {U.F(p)} ≥ {U.F(f)}·d0 = {U.F(f * d0)} (EN 1993-1-8 Tab. 3.3)").NormIf(p >= Math.Max(2 * d, hole > 0 ? hole + 5 : 0)));   // closer: the nuts touch
            double en = Math.Min(14 * tmin, 200), dbn = MaxPitchDbn(d, tmin, hole);
            if (!dbnMax || p > en + 1e-6 || en <= dbn) L.Add(Check.Rule(p <= en + 1e-6, Severity.Warning, $"{what} = {U.F(p)} ≤ min(14t; 200) = {U.F(en)} (EN 1993-1-8 Tab. 3.3)"));
            else L.Add(Check.Rule(p <= dbn + 1e-6, Severity.Warning, $"{what} = {U.F(p)} ≤ min(8·d0; 12t) = {U.F(dbn)}" + Dbn));
        }

        /// <summary>Thin plate for rotation capacity of a pinned joint (SCI P358: t ≤ d/2).</summary>
        public static void PinnedPlate(List<Check> L, double tp, int d) =>
            L.Add(Check.Rule(tp <= 0.5 * d + 1e-9, Severity.Warning, $"Plate t = {U.F(tp)} ≤ 0.5d = {U.F(0.5 * d)} (rotation capacity of a pinned joint)"));

        /// <summary>Hole and bolt head clear of a root radius: free distance from the hole centre to the start of the radius.</summary>
        public static void ClearOfRoot(List<Check> L, string what, double free, int d, double nutHalf)
        {
            L.Add(Check.Rule(free >= D0(d) / 2 - 1e-6, Severity.Error, $"{what}: hole clear of the root radius {U.F(free)} ≥ d0/2 = {U.F(D0(d) / 2)}"));
            L.Add(Check.Rule(free >= nutHalf - 1e-6, Severity.Warning, $"{what}: bolt head/nut clear of the root radius {U.F(free)} ≥ {U.F(nutHalf)}"));
        }

        /// <summary>Fillet weld rules. tThin/tThick: thinner/thicker joined part; length: shortest weld run.</summary>
        /// <summary>Fillet weld checks for a weld joining parts t1 and t2 (any order).</summary>
        public static void FilletWeld(List<Check> L, string what, double kf, double t1, double t2, double length)
        {
            FilletWeld(L, what, kf, Math.Min(t1, t2), length);
            double tk = Math.Max(t1, t2), kmin = MinLegDbn(tk);
            double most = Math.Floor(1.2 * Math.Min(t1, t2) + 1e-9);   // a thin part allows no more: nothing to choose here
            if (kf < kmin && most < kmin && kf >= most - 1e-9)
                L.Add(new Check(Severity.Info, $"{what}: kf = {U.F(kf)} is the largest for the thin part t = {U.F(Math.Min(t1, t2))}; the thicker part t = {U.F(tk)} would need {U.F(kmin)}: preheat it or confirm the weld by calculation (DBN V.2.6-198)"));
            else L.Add(Check.Rule(kf >= kmin - 1e-9, Severity.Warning, $"{what}: kf = {U.F(kf)} ≥ {U.F(kmin)}, minimum for the thicker part t = {U.F(tk)} (DBN V.2.6-198)"));
        }

        /// <summary>Minimum fillet leg by the thicker part (DBN V.2.6-198, manual welding, steel up to C390 / S355).</summary>
        public static double MinLegDbn(double tThick) =>
            tThick <= 5 ? 4 : tThick <= 10 ? 5 : tThick <= 16 ? 6 : tThick <= 22 ? 7 : tThick <= 32 ? 8 : tThick <= 40 ? 9 : 10;

        public static void FilletWeld(List<Check> L, string what, double kf, double tThin, double length)
        {
            double a = 0.7 * kf;
            L.Add(Check.Rule(kf >= WeldFamily.MinLeg && kf <= WeldFamily.MaxLeg && Math.Abs(kf - Math.Round(kf)) < 1e-9, Severity.Error,
                $"{what}: leg is a whole number {WeldFamily.MinLeg}…{WeldFamily.MaxLeg} mm"));
            L.Add(Check.Rule(a >= 3 - 1e-9, Severity.Error, $"{what}: throat a = 0.7·kf = {U.F(a)} ≥ 3 mm (EN 1993-1-8 4.5.2)").NormIf(true));
            // DBN only, so a warning. Below about t = 4.2 the two norms leave no leg at all (IPE 80, IPE 100 webs): the smallest one of EN is taken
            if (1.2 * tThin < 5 && Math.Abs(kf - 5) < 1e-9) L.Add(new Check(Severity.Info, $"{what}: kf = 5 is the smallest allowed (EN 1993-1-8 4.5.2); thin part t = {U.F(tThin)}: weld with care, it burns through easily"));
            else L.Add(Check.Rule(kf <= 1.2 * tThin + 1e-9, Severity.Warning, $"{what}: kf = {U.F(kf)} ≤ 1.2·t min = {U.F(1.2 * tThin)} (DBN V.2.6-198)"));
            // EN 1993-1-8 4.5.1(2): a shorter weld is not forbidden, it must not be counted on to carry load
            double least = Math.Max(30, 6 * a);
            if (length < kf) L.Add(new Check(Severity.Error, $"{what}: no room for the weld, length {U.F(length)}"));
            else L.Add(Check.Rule(length >= least - 1e-6, Severity.Warning, $"{what}: length {U.F(length)} ≥ max(30; 6a) = {U.F(least)} (a shorter weld carries no load, EN 1993-1-8 4.5.1)"));
        }

        /// <summary>Nominal bolt length (EN ISO 4014 series) for a grip: grip + washers under the head and the nut + nut + 2 thread pitches.</summary>
        public static double BoltLength(double grip, double washer, double nut, int d) =>
            NominalBoltLength(grip + 2 * washer + nut + 2 * ThreadPitch(d));

        public static double ThreadPitch(int d) => d <= 10 ? 1.5 : d <= 12 ? 1.75 : d <= 16 ? 2 : d <= 22 ? 2.5 : d <= 27 ? 3 : 3.5;

        public static double NominalBoltLength(double req)
        {
            double[] series = { 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80, 90, 100, 110, 120, 130, 140, 150, 160, 180, 200, 220, 240, 260, 280, 300 };
            foreach (var x in series) if (x >= req - 1e-6) return x;
            return Math.Ceiling(req / 20) * 20;
        }

        /// <summary>Default fillet leg ≈ 0.8·t of the thinner part, at least 5 (rounded up to a whole mm).</summary>
        /// <summary>Default leg for a weld joining parts t1 and t2: 0.8·t of the thinner, raised to the DBN minimum for the thicker,
        /// but not above 1.2·t of the thinner part.</summary>
        public static double DefaultLeg(double t1, double t2)
        {
            double thin = Math.Min(t1, t2), k = Math.Max(DefaultLeg(thin), MinLegDbn(Math.Max(t1, t2)));
            return Math.Max(5, Math.Min(Math.Min(k, WeldFamily.MaxLeg), Math.Floor(1.2 * thin + 1e-9)));
        }

        public static double DefaultLeg(double tThin) => Math.Max(5, Math.Min(WeldFamily.MaxLeg, Math.Ceiling(0.8 * tThin - 1e-9)));   // not above the largest leg: flanges of 26 mm and more got 21 to 24 (R7 with a beam 600, v129)

        /// <summary>Default edge distance ≈ 2·d0 and pitch ≈ 3·d0, rounded up to 5 mm.</summary>
        public static double DefaultEdge(int d) => U.Ceil5(2 * D0(d));
        public static double DefaultPitch(int d) => U.Ceil5(3 * D0(d));
    }
}

namespace Ook.Steel.Core
{
    /// <summary>Steel strength of a member from its structural material (asset values, else an EN grade "S355" in the
    /// material name). Unknown: (0, 0) and the checks that need it are skipped.</summary>
    public static class SteelGrade
    {
        static readonly System.Collections.Generic.Dictionary<int, double> FuEn = new System.Collections.Generic.Dictionary<int, double>
        { [235] = 360, [275] = 430, [355] = 490, [420] = 520, [460] = 540 }; // EN 1993-1-1 Table 3.1, t ≤ 40 mm

        public static (double fy, double fu, string name) Of(Autodesk.Revit.DB.Element e)
        {
            try
            {
                var doc = e.Document;
                var id = (e as Autodesk.Revit.DB.FamilyInstance)?.StructuralMaterialId;
                if (id == null || id == Autodesk.Revit.DB.ElementId.InvalidElementId)
                    id = e.get_Parameter(Autodesk.Revit.DB.BuiltInParameter.STRUCTURAL_MATERIAL_PARAM)?.AsElementId();
                if (!(id != null && doc.GetElement(id) is Autodesk.Revit.DB.Material m)) return (0, 0, null);
                if (doc.GetElement(m.StructuralAssetId) is Autodesk.Revit.DB.PropertySetElement ps)
                {
                    var a = ps.GetStructuralAsset();
                    if (a != null && a.StructuralAssetClass == Autodesk.Revit.DB.StructuralAssetClass.Metal)
                    {
                        double fy = Autodesk.Revit.DB.UnitUtils.ConvertFromInternalUnits(a.MinimumYieldStress, Autodesk.Revit.DB.UnitTypeId.Megapascals);
                        double fu = Autodesk.Revit.DB.UnitUtils.ConvertFromInternalUnits(a.MinimumTensileStrength, Autodesk.Revit.DB.UnitTypeId.Megapascals);
                        if (fy >= 150 && fy <= 1000 && fu >= fy && fu <= 1200) return (fy, fu, m.Name);
                    }
                }
                var g = System.Text.RegularExpressions.Regex.Match(m.Name ?? "", @"\bS\s?(235|275|355|420|460)");
                if (g.Success) { int fy = int.Parse(g.Groups[1].Value); return (fy, FuEn[fy], m.Name); }
                return (0, 0, m.Name);
            }
            catch (System.Exception ex) { Log.Write("Steel grade: " + ex.Message); return (0, 0, null); }
        }
    }
}
