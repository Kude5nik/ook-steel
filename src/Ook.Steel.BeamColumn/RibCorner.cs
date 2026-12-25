using System;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Corners of the plates that stand between the flanges of an I-section or channel and reach its web (Pavel 2026-12-25): cut straight at
    /// 45°, as in the shop, not rounded after the root radius. One rule for column stiffeners, beam stiffeners and flange plates at a column web.</summary>
    static class RibCorner
    {
        /// <summary>Leg of the cut, mm: 5 mm past the root radius r in steps of 5, at least 20; a narrow plate (w) keeps two thirds of its width for the weld,
        /// but the cut always clears the radius.</summary>
        public static double Leg(double r, double w) => Math.Max(Math.Ceiling(r + 3), Math.Min(Math.Max(20, U.Ceil5(r + 5)), Math.Floor(w / 3)));

        /// <summary>Cuts the two corners at the web. a, b: these corners of the plate; ab: direction from a to b; leg: the leg along each edge.</summary>
        public static void Cut(Document doc, FamilyInstance plate, XYZ a, XYZ b, XYZ ab, double leg)
        {
            Place.Chamfer(doc, plate, a, ab, leg, leg);
            Place.Chamfer(doc, plate, b, -ab, leg, leg);
        }

        /// <summary>What stays of a free edge beside the cut of an outer corner that carries nothing (seat stiffener, rib under a cap plate): a third of the
        /// edge in steps of 5, at least 20 mm (Pavel 2026-12-25).</summary>
        public static double Land(double edge) => Math.Min(edge, Math.Max(20, U.Ceil5(edge / 3)));

        /// <summary>Cuts the free outer corner of a rib w long and h deep. corner: that corner; back: from it along the edge w.</summary>
        public static void Free(Document doc, FamilyInstance rib, XYZ corner, XYZ back, double w, double h) => Place.Chamfer(doc, rib, corner, back, w - Land(w), h - Land(h));

        /// <summary>Tapered flanges: the plate is made for the flange tips, Revit coping cuts its edges to the slope (the corners are cut before).</summary>
        public static void ToSlope(Document doc, FamilyInstance plate, FamilyInstance member, double taper)
        {
            if (taper <= 1e-4) return;
            try { plate.get_Parameter(BuiltInParameter.STRUCTURAL_COPING_DISTANCE)?.Set(0.0); plate.AddCoping(member); doc.Regenerate(); }
            catch (Exception ex)
            {
                Log.Write("Plate coping to tapered flanges: " + ex.Message);
                const string note = "Stiffeners between tapered flanges: cut their edges to the slope of the flanges by hand";
                if (!Flow.Warnings.Contains(note)) Flow.Warnings.Add(note);
            }
        }
    }
}
