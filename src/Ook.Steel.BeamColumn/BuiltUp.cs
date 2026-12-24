using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Columns of two channels in one family (Pavel 2026-12-23: existing subtypes, a warning, no new ones): which subtypes suit
    /// them, and the notes. Sections with parallel flanges whose channels are joined into one solid read as an ordinary I-section.</summary>
    static class BuiltUp
    {
        /// <summary>Back to back. Bolted to the flanges, or standing on one web: any gap between the webs, also tapered flanges.</summary>
        static readonly HashSet<string> Any = new HashSet<string> { "EndPlate", "EndPlateFull", "FinPlateWeb", "SeatWeb", "CapThrough", "CapEnd", "CapTwoEnds", "CapRidge", "CapBearing", "CapRigid" };
        /// <summary>Bolts outside the root radii, or column stiffeners between the flanges: any gap between the webs. Tapered flanges suit every
        /// subtype since v126: grips are read at the bolt, stiffeners are fitted to the slope.</summary>
        static readonly HashSet<string> AnyGap = new HashSet<string> { "AngleCleats", "SeatAngles", "ExtendedEndPlate", "FlushEndPlate", "HaunchedEndPlate" };
        /// <summary>A gap this small is a drawing tolerance (mm).</summary>
        const double Contact = 1;

        static PairSection Pair(BeamColumnCtx c) => c.Round ? null : c.Col?.Pair;

        /// <summary>Refuses a subtype that does not suit the column; the message is shown on the greyed card.</summary>
        public static void Gate(string kind, BeamColumnCtx c)
        {
            var s = Pair(c); if (s == null) return;
            string k = kind.Substring(kind.IndexOf('.') + 1);
            if (s.Box)
            {
                if (k == "FinPlateThrough" && c.OnSeam) throw new OokException("Column of two channels: a slot on this side would cut the seam between them. Turn the column, or use H1.");
                if (k == "EndPlateTube" && c.OnSeam && s.Taper > 0.005) throw new OokException("Column of two channels: the inner side of this wall is tapered, blind bolts do not sit on it. Turn the column, or use H1.");
                return;
            }
            if (Any.Contains(k)) return;
            if (AnyGap.Contains(k)) return;
            if (s.Gap > Contact) throw new OokException($"Column of two channels with a gap of {U.F(s.Gap)} mm between the webs: this connection needs webs in contact (or packing plates).");
        }

        /// <summary>Notes for the checks of every subtype. onTop: cap plates.</summary>
        public static void Note(List<Check> L, BeamColumnCtx c, bool onTop = false)
        {
            if (c.Round || c.Col == null) return;
            var s = c.Col.Pair;
            if (c.Col.Built) L.Add(new Check(Severity.Warning, "Built-up column (two channels or plates): check the seams between the parts by calculation"));
            if (onTop) return; // a cap plate touches neither the seam side nor the inner flange faces
            if (s != null && s.Box && c.OnSeam) L.Add(new Check(Severity.Warning, "The beam meets the side with the seam: weld the seam through and grind it flush where the connection stands"));
            if (s != null && !s.Box && s.Taper > 0.005 && c.ToFlange) L.Add(new Check(Severity.Warning, $"Tapered column flanges ({U.F(100 * s.Taper)} %): put taper washers under the bolt heads inside the column; they are not modelled"));
        }

        /// <summary>Thickness of the column flange at the bolts, at the edge of the washer next to the web (a: distance from the bolt to the
        /// column web centre, mm). Ordinary columns: the flange thickness.</summary>
        public static double FlangeT(BeamColumnCtx c, double a, double washer)
        {
            var s = Pair(c);
            return s == null || s.Box || !c.ToFlange ? c.ColFaceTf : PairSection.At(c.ColFaceTf, s.Taper, s.Mid, false, Math.Max(U.Mm(c.Col.Tw) / 2, Math.Abs(a) - washer / 2));
        }

        // ---- tapered flanges (IPN, GOST 8239, ДСТУ 8768), column and beam (Pavel 2026-12-24: they must work in all connections) ----
        /// <summary>Bolt length for a square taper washer (mm), which is not modelled.</summary>
        public const double Wash = 7;
        /// <summary>Slope of the inner faces of the column flanges, 0: parallel.</summary>
        public static double ColTaper(BeamColumnCtx c) => Pair(c) is PairSection s && !s.Box && s.Taper > 0.005 ? s.Taper : 0;
        public static double ColWash(BeamColumnCtx c) => c.ToFlange && ColTaper(c) > 0 ? Wash : 0;
        public static double BeamWash(BeamColumnCtx c) => c.FlTaper > 0 ? Wash : 0;
        /// <summary>The column flange is thinner at its tips than its nominal thickness by this much (mm).</summary>
        public static double ColTipLess(BeamColumnCtx c) => ColTaper(c) * Math.Max(0, U.Mm(c.Col?.B ?? 0) / 2 - (Pair(c)?.Mid ?? 0));
        /// <summary>The column flange is thicker beside the web than its nominal thickness by this much (mm).</summary>
        public static double ColRootMore(BeamColumnCtx c) => ColTaper(c) * Math.Max(0, (Pair(c)?.Mid ?? 0) - U.Mm(c.Col?.Tw ?? 0) / 2);
        /// <summary>Column flange under two bolts, half from the middle of the beam web, where the flange is thicker.</summary>
        public static double ColFlangeAt(BeamColumnCtx c, double half, int d)
        {
            if (!c.ToFlange || ColTaper(c) == 0) return c.ColFaceTf;
            double pc = c.BeamLineOnColA + c.Right.DotProduct(c.ColA) * BeamColumnAnalysis.WebCenterRight(c);
            return FlangeT(c, Math.Max(0, half - Math.Abs(pc - U.Mm(c.Col.WebCenter))), BeamColumnAnalysis.Dims(c, d).e + 2);
        }
        /// <summary>Beam flange thickness a mm from the middle of its web; washer: at the edge of a washer next to the web.</summary>
        public static double BeamT(BeamColumnCtx c, bool top, double a, double washer = 0) => c.FlTaper == 0 ? top ? c.tfTop : c.tfBot
            : c.TfAt(top, BeamColumnAnalysis.WebCenterRight(c) + Math.Max(c.tw / 2, Math.Abs(a) - washer / 2));
        /// <summary>Two bolts, a from the web, beside a beam flange: the flange is thicker there than its nominal thickness by this much (mm).</summary>
        public static double BeamMore(BeamColumnCtx c, double a, double nut) => c.FlTaper == 0 ? 0 : Math.Max(0, Math.Max(BeamT(c, true, a, 2 * nut) - c.tfTop, BeamT(c, false, a, 2 * nut) - c.tfBot));
        /// <summary>Bolts through the beam flanges.</summary>
        public static void BeamNote(List<Check> L, BeamColumnCtx c)
        {
            if (c.FlTaper > 0) L.Add(new Check(Severity.Warning, $"Tapered beam flanges ({U.F(100 * c.FlTaper)} %): put square taper washers (DIN 435) under the bolt heads inside the beam; they are not modelled"));
        }
        /// <summary>A weld from a to b along a sloped flange: its direction, the direction of its leg nearest to side, its length (mm).</summary>
        public static (XYZ dir, XYZ side, double len) Along(XYZ a, XYZ b, XYZ side)
        {
            var v = b - a; if (v.GetLength() < U.Ft(0.5)) return (side, side, 0);
            var dir = v.Normalize(); return (dir, (side - dir * side.DotProduct(dir)).Normalize(), U.Mm(v.GetLength()));
        }
    }
}
