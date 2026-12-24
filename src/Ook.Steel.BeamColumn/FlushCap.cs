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
    /// It is level, or follows the beams ("capI"): one slope that runs through, or two plates that meet on the column axis (ridge, valley; Pavel 2026-12-25).</summary>
    static class FlushCap
    {
        /// <summary>Slopes that differ by less than this (rise per mm, about 1°) are one plane.</summary>
        const double SameSlope = 0.0175;
        /// <summary>The planes follow from the members alone; they are kept, because the checks run many times and the joint is cut while it is built.</summary>
        static readonly System.Runtime.CompilerServices.ConditionalWeakTable<BeamColumnCtx, List<CapSide>> Known = new System.Runtime.CompilerServices.ConditionalWeakTable<BeamColumnCtx, List<CapSide>>();

        static double Slope(BeamColumnCtx c) => -c.O.DotProduct(c.Up) / Math.Max(0.1, c.O.DotProduct(c.Oh));

        /// <summary>Planes of the plate tops: one across the whole column, or one per side of the column axis.</summary>
        public static List<CapSide> Planes(CapCtx t, bool inclined)
        {
            var c = t.C;
            if (inclined && Known.GetValue(c, _ => Sides(t)) is List<CapSide> l && l.Count > 0) return l;
            double k = Math.Max(0.1, c.O.DotProduct(c.Oh));
            return new List<CapSide> { t.Level(U.Mm((c.Pc - t.Cx).DotProduct(t.Up)) + c.yTop / k + (c.ToFlange ? 0 : Slope(c) * (t.CW - t.Tw) / 2)) };
        }

        /// <summary>The planes along the beams at both flanges; empty: the plate can only be level.</summary>
        static List<CapSide> Sides(CapCtx t)
        {
            var c = t.C; var none = new List<CapSide>(); if (!c.ToFlange || c.Col == null) return none;
            var own = t.Plane(c, c.yTop); double flat = Math.Tan(0.5 * Math.PI / 180); bool sloped = Math.Abs(own.M) >= flat;
            var other = Between.AcrossFlange(c.Beam.Document, c).Select(b => t.Plane(b, b.yTop)).OrderBy(s => Math.Abs(s.Z0 - own.Z0)).FirstOrDefault();
            if (other == null || !sloped && Math.Abs(other.M) < flat) return sloped ? new List<CapSide> { own } : none;
            if (Math.Abs(own.M + other.M) < SameSlope) return sloped ? new List<CapSide> { own } : none;   // one slope runs through
            if (Math.Abs(own.Z0 - other.Z0) <= 5)
            {
                double z = Math.Max(own.Z0, other.Z0);
                foreach (var s in new[] { own, other }) { s.Z0 = z; s.B0 = t.Cx + t.Up * U.Ft(z); }
                return new List<CapSide> { own, other };
            }
            // the tops do not meet on the axis: along this beam only when the other one, with its stiffeners across the column, lies below the whole plate
            double half = t.CD / 2; return sloped && other.Z0 + other.M * half < own.Z0 - Math.Abs(own.M) * half - 30 ? new List<CapSide> { own } : none;
        }

        /// <summary>Height of the inclined plate top on the column axis; the same zero for all beams of a column.</summary>
        public static double Height(BeamColumnCtx c) { var t = CapCtx.Of(c); return (c.ToFlange ? t.Plane(c, c.yTop) : Planes(t, false)[0]).Z0 + Between.Z(c, t.Cx); }

        /// <summary>The choice between the two tops of the column (Pavel 2026-12-24), offered where the plate can follow the beams.</summary>
        public const string InclinedName = "Column top inclined with the beam (not ticked: level)";

        /// <summary>The plate can follow the beams, in one plane or in two.</summary>
        public static bool Inclined(Document doc, BeamColumnCtx c) => c.ToFlange && Planes(CapCtx.Of(c), true).Any(s => !s.Flat);

        /// <summary>Two plates that meet on the axis: rise of the one on the other side, out from the column (sign: up, level, down); null: one plane.</summary>
        public static int? Far(BeamColumnCtx c) { var l = Planes(CapCtx.Of(c), true); return l.Count < 2 ? (int?)null : Math.Abs(l[1].M) < 0.0087 ? 0 : Math.Sign(l[1].M); }

        /// <summary>The plate as the connections beside it see it, at the column axis.</summary>
        public static ColumnPlate Plate(BeamColumnCtx c, ParamSet p, double tc, double leg)
        {
            var t = CapCtx.Of(c); var l = Planes(t, p.B("capI")); var s = l[0]; double k = l.Min(x => x.K);
            return new ColumnPlate { Z = s.Z0 + Between.Z(c, t.Cx) - tc / k / 2, T = tc / k, Leg = leg, Cap = true, Along = s.Ah, M = s.M, M2 = l.Count > 1 ? l[1].M : -s.M };
        }

        /// <summary>Change of the column length and the weld.</summary>
        public static void Evaluate(List<Check> L, BeamColumnCtx c, ParamSet p, double tc, double kf)
        {
            var t = CapCtx.Of(c); var l = Planes(t, p.B("capI")); var (_, hi) = CapParts.Undersides(t, l, tc);
            if (ColumnTop.Fixed(c.Column) is string why) L.Add(new Check(Severity.Error, why));
            CapParts.ColumnLength(L, c, hi - t.Top);
            if (p.B("welds")) CapParts.ColumnWeld(L, t, kf, tc);
            if (l.Count > 1) L.Add(new Check(Severity.Info, "Two cap plates meet on the column axis: join them with a butt weld (not modelled)"));
        }

        /// <summary>Cuts the column to the underside of the plate. The parts of the joint are built after it.</summary>
        public static void FitColumn(Document doc, BeamColumnCtx c, ParamSet p, double tc, ConnectionRecord rec)
        {
            var t = CapCtx.Of(c); CapParts.FitColumn(doc, t, Planes(t, p.B("capI")), tc, rec);
        }

        public static FamilyInstance Build(Document doc, BeamColumnCtx c, ParamSet p, double tc, int kf, ConnectionRecord rec, List<string> notes)
        {
            var t = CapCtx.Of(c); var l = Planes(t, p.B("capI")); bool two = l.Count > 1; FamilyInstance first = null;
            foreach (var s in l)
            {
                double h = t.CD / 2 / s.K, from = Math.Max(0, -tc * s.M);
                var cap = CapParts.Cap(doc, s, two ? from : -h + from, h - Math.Max(0, tc * s.M), -t.CW / 2, t.CW / 2, tc, rec); first = first ?? cap;
                // two plates: at a ridge the welds beside the axis lean toward each other
                if (p.B("welds")) CapParts.ColumnWelds(doc, t, s, tc, cap, !two ? -1e6 : s.M < 0 ? (kf + 1) * -s.M : 0, 1e6, kf, p.S("weldType") == "Site", rec, notes, inside: true);
            }
            return first;
        }
    }
}
