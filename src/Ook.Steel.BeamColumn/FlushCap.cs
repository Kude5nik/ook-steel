using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Cap plate of an I column with its top flush with the beam tops (Pavel 2026-12-24: purlins and deck pass over it), within the column section.
    /// Pinned joints: the tick "cap" with "capF" (Capped.cs). Rigid ones: "capS", the plate takes the place of the top column stiffener.
    /// It is level, or follows one slope that runs through ("capI").</summary>
    static class FlushCap
    {
        /// <summary>Plane of the plate top.</summary>
        public static CapSide Plane(CapCtx t, bool inclined)
        {
            var c = t.C; double k = Math.Max(0.1, c.O.DotProduct(c.Oh)), m = -c.O.DotProduct(c.Up) / k;
            if (inclined && c.ToFlange && Math.Abs(m) > 1e-4) return t.Plane(c, c.yTop);
            return t.Level(U.Mm((c.Pc - t.Cx).DotProduct(t.Up)) + c.yTop / k + (c.ToFlange ? 0 : m * (t.CW - t.Tw) / 2));
        }

        /// <summary>Height of the inclined plate top on the column axis; the same zero for all beams of a column.</summary>
        public static double Height(BeamColumnCtx c) { var t = CapCtx.Of(c); return Plane(t, true).Z0 + Between.Z(c, t.Cx); }

        /// <summary>The choice between the two tops of the column (Pavel 2026-12-24), offered where the plate can follow the slope.</summary>
        public const string InclinedName = "Column top inclined with the beam (not ticked: level)";

        /// <summary>The slope runs through the column: the plate follows it. At a ridge or in a valley it is level.</summary>
        public static bool Inclined(Document doc, BeamColumnCtx c)
        {
            if (!c.ToFlange || c.SlopeDeg < 0.5) return false;
            double Rise(BeamColumnCtx b) => -b.O.DotProduct(b.Up);
            return !Between.AcrossFlange(doc, c).Any(b => b.SlopeDeg >= 0.5 && Rise(b) * Rise(c) > 0);
        }

        /// <summary>The plate as the connections beside it see it, at the column axis.</summary>
        public static ColumnPlate Plate(BeamColumnCtx c, ParamSet p, double tc, double leg)
        {
            var t = CapCtx.Of(c); var s = Plane(t, p.B("capI"));
            return new ColumnPlate { Z = s.Z0 - tc / s.K / 2, T = tc / s.K, Leg = leg, Cap = true, Along = s.Ah, M = s.M };
        }

        /// <summary>Change of the column length and the weld.</summary>
        public static void Evaluate(List<Check> L, BeamColumnCtx c, ParamSet p, double tc, double kf)
        {
            var t = CapCtx.Of(c); var (_, hi) = CapParts.Undersides(t, new[] { Plane(t, p.B("capI")) }, tc);
            if (ColumnTop.Fixed(c.Column) is string why) L.Add(new Check(Severity.Error, why));
            CapParts.ColumnLength(L, c, hi - t.Top);
            if (p.B("welds")) CapParts.ColumnWeld(L, t, kf, tc);
        }

        /// <summary>Cuts the column to the underside of the plate. The parts of the joint are built after it.</summary>
        public static void FitColumn(Document doc, BeamColumnCtx c, ParamSet p, double tc, ConnectionRecord rec)
        {
            var t = CapCtx.Of(c); CapParts.FitColumn(doc, t, new[] { Plane(t, p.B("capI")) }, tc, rec);
        }

        public static FamilyInstance Build(Document doc, BeamColumnCtx c, ParamSet p, double tc, int kf, ConnectionRecord rec, List<string> notes)
        {
            var t = CapCtx.Of(c); var s = Plane(t, p.B("capI")); double h = t.CD / 2 / s.K;
            var cap = CapParts.Cap(doc, s, -h + Math.Max(0, -tc * s.M), h - Math.Max(0, tc * s.M), -t.CW / 2, t.CW / 2, tc, rec);
            if (p.B("welds")) CapParts.ColumnWelds(doc, t, s, tc, cap, -1e6, 1e6, kf, p.S("weldType") == "Site", rec, notes, inside: true);
            return cap;
        }
    }
}
