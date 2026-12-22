using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Joints of a sloped beam to the side of a column (Pavel 2026-12-22), shared by all subtypes. Positions in the beam web
    /// plane: u along the beam away from the column, v square to it (c.V), both from c.Pc. The column face is the line u = v·tan;
    /// a point x mm (horizontally) off the face at level v is at u = x / cos + v·tan. tan > 0: the beam rises away from the column.</summary>
    internal static class Sloped
    {
        /// <summary>Limit of the side subtypes with plates or welds on a plumb-cut beam end: fillet welds need 60…120° between the
        /// faces (EN 1993-1-8 4.3.2.1). Above 15° a warning.</summary>
        public const double Max = 30, Usual = 15;

        /// <summary>Extra length (mm) of a plate that is cut along the face: a cut that only grazes the end corner is refused by Revit.</summary>
        public const double Spare = 3;

        public static bool Is(BeamColumnCtx c) => c.SlopeDeg >= 0.5;
        public static double Sin(BeamColumnCtx c) => Is(c) ? -c.O.DotProduct(c.Up) : 0;
        public static double Cos(BeamColumnCtx c) => Is(c) ? Math.Sqrt(1 - Sin(c) * Sin(c)) : 1;
        public static double Tan(BeamColumnCtx c) => Sin(c) / Cos(c);

        public static void Note(List<Check> L, BeamColumnCtx c)
        {
            if (c.SlopeDeg > Usual + 0.01) L.Add(new Check(Severity.Warning, $"Beam slope {U.F(c.SlopeDeg)}° > 15°: the axial part of the beam load grows, check the bolts and welds by calculation"));
        }

        /// <summary>Before a build: the standard families, for a sloped beam also the cutter.</summary>
        public static void Prepare(Document doc, ParamSet p)
        {
            FamilyService.PrepareStandard(doc, p.B("welds"));
            if (p.B("sloped")) CutterFamily.Ensure(doc);
        }

        /// <summary>The corner cut stops this much (mm) short of the full depth; the plate starts Sliver·|tan| farther out to make up for it.</summary>
        public const double Sliver = 0.3;

        /// <summary>A plate in the beam web plane, drawn as a rectangle along the beam: its edge at the column is cut parallel to the column
        /// (corner cut of the plate family over the full depth H). corner: the rectangle corner that lies inside the column.</summary>
        public static void PlumbEdge(Document doc, FamilyInstance plate, XYZ corner, XYZ along, double H, double tan)
        {
            if (Math.Abs(tan) < 1e-6) return;
            Place.Chamfer(doc, plate, corner, along, (H - Sliver) * Math.Abs(tan), H - Sliver);
        }

        /// <summary>Cuts the end of a plate (or beam) parallel to the column face, x mm off it; everything nearer to the column goes.</summary>
        public static bool CutAtFace(Document doc, BeamColumnCtx c, Element e, double x, string what)
        {
            if (!Is(c)) return true;
            // the cutter stands at the level of the part: two parts cut in one plane must not get identical cutters (Revit warns of duplicates)
            var bb = e.get_BoundingBox(null); double lev = bb == null ? 0 : ((bb.Min + bb.Max) / 2 - c.Pc).DotProduct(c.Up);
            if (Place.CutByPlane(doc, e, c.Pc + c.N * U.Ft(x) + c.Up * lev, -c.N, c.Up, false)) return true;
            Flow.Warnings.Add($"{what}: Revit did not cut the end parallel to the column face, cut it by hand.");
            return false;
        }
    }
}
