using System;
using System.Collections.Generic;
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
        /// <summary>Bolts through both webs, or a weld on the middle of the flange, where the two channels meet: webs in contact only.</summary>
        static readonly HashSet<string> Touching = new HashSet<string> { "FinPlate", "Seat", "EndPlateWeb", "EndPlateFullWeb", "AngleCleatsWeb", "SeatAnglesWeb" };
        /// <summary>Bolt nuts on the inner flange faces, or column stiffeners between the flanges: parallel flanges only.</summary>
        static readonly HashSet<string> Parallel = new HashSet<string> { "AngleCleats", "SeatAngles", "ExtendedEndPlate", "FlushEndPlate", "HaunchedEndPlate" };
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
            bool tapered = s.Taper > 0.005, gap = s.Gap > Contact;
            if (Parallel.Contains(k)) { if (tapered) throw new OokException("Column with tapered flanges: nuts and stiffeners do not fit inside the flanges."); return; }
            if (gap) throw new OokException($"Column of two channels with a gap of {U.F(s.Gap)} mm between the webs: this connection needs webs in contact (or packing plates).");
            if (!Touching.Contains(k) && tapered) throw new OokException("Column with tapered flanges: nuts and stiffeners do not fit inside the flanges.");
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
    }
}
