using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>A plate across the space between the column flanges (stiffener, flange plate of R4w), heights in mm along the column.</summary>
    public class ColumnPlate
    {
        public double Z, T, Leg;
        /// <summary>Stiffener opposite a beam flange: 1 top, -1 bottom; 0: another plate.</summary>
        public int Level;
        public ColumnPlate Copy() => (ColumnPlate)MemberwiseClone();
        /// <summary>Tube column: projection of the diaphragm beyond the tube, mm (I column: 0).</summary>
        public double Out;
        /// <summary>Side of the column web along Col.W: +1, -1, 0 = both.</summary>
        public int Side;
        /// <summary>Flange plate of a beam at the column web, not a stiffener.</summary>
        public bool OfBeam;
        public string Code = "D1";
        /// <summary>Cap plate flush with the beam tops.</summary>
        public bool Cap;
        /// <summary>The plate follows the slope of the beams: it rises by M per mm along this direction (Z: on the column axis).</summary>
        public XYZ Along; public double M;
        /// <summary>The same on the other side of the axis, out from it: -M, one plane; another value: two plates that meet on the axis.</summary>
        public double M2 { get => _m2 ?? -M; set => _m2 = value; } double? _m2;
        public bool Leans => Along != null && (Math.Abs(M) > 1e-4 || Math.Abs(M2) > 1e-4);
        public double At(BeamColumnCtx c) { if (Along == null) return Z; double d = U.Mm((c.Pc - c.ColAxisPt).DotProduct(Along)); return Z + (d < 0 ? -d * M2 : d * M); }
        public double Lo => Z - T / 2;
        public double Hi => Z + T / 2;
        /// <summary>How much higher than on the axis an inclined plate reaches within this distance from it, and how much lower.</summary>
        public double Up(double half) => Along == null ? 0 : Math.Max(0, Math.Max(M, M2)) * half;
        public double Down(double half) => Along == null ? 0 : Math.Max(0, Math.Max(-M, -M2)) * half;
    }

    /// <summary>What other connections at the same column have between its flanges.</summary>
    public class Near
    {
        public List<ColumnPlate> Plates = new List<ColumnPlate>();
        /// <summary>Heights taken by beams that run up to the column web.</summary>
        public List<(double lo, double hi, int side, string code)> Beams = new List<(double, double, int, string)>();
        /// <summary>The column stiffeners of this connection would meet them: its defaults leave them out.</summary>
        public bool NoStiff;
        /// <summary>Flange plates of a beam on the other side of the web stand where the stiffeners would.</summary>
        public bool StiffBy;
        /// <summary>Where the column stiffeners stand beside the neighbours (RibPlan); 2: those of the second beam of D1.</summary>
        public string Ribs, Ribs2;
        /// <summary>A cap plate instead of the top stiffener would meet a neighbour.</summary>
        public bool NoCapS;
        /// <summary>Another connection has a cap plate on this column.</summary>
        public bool Capped;
        /// <summary>P1, H1: the beam ends at least this far from the column face, clear of diaphragms and beams beside it; 0: free.</summary>
        public double MinGap;
        /// <summary>P1 at a round tube: the gap that leaves room for a spanner between the flanges of neighbouring beams.</summary>
        public double GoodGap;
        /// <summary>P1 at a round tube with the flange corners cut: the least gap that the other connections still ask for, and the upright planes between this
        /// beam and those beside it (point, direction toward the neighbour).</summary>
        public double MinGapCut; public List<(XYZ p, XYZ n)> Corners = new List<(XYZ, XYZ)>();
        /// <summary>A rigid connection stands beside the beam: its plates rise above the beam top, no cap plate by default. The code of that connection.</summary>
        public string NoCap;

        internal static Near With(Near n, List<ColumnPlate> more) => new Near
        { Plates = (n?.Plates ?? new List<ColumnPlate>()).Concat(more).ToList(), Beams = n?.Beams ?? new List<(double, double, int, string)>(), NoStiff = n?.NoStiff == true, MinGap = n?.MinGap ?? 0, GoodGap = n?.GoodGap ?? 0, MinGapCut = n?.MinGapCut ?? 0, Corners = n?.Corners ?? new List<(XYZ, XYZ)>(), StiffBy = n?.StiffBy == true, Ribs = n?.Ribs, Ribs2 = n?.Ribs2, NoCapS = n?.NoCapS == true, NoCap = n?.NoCap, Capped = n?.Capped == true };
    }

    /// <summary>Connections on the flanges and at the web of one I column share the space between its flanges (Pavel 2026-12-23: the recommended types
    /// of three beams did not fit together). Every type is told what the others have there: it is greyed when it cannot stand beside them, and its
    /// sizes and defaults keep clear of them.</summary>
    static class Between
    {
        /// <summary>Height of a point along the column, mm; the same zero for all beams of a column.</summary>
        internal static double Z(BeamColumnCtx c, XYZ q) => U.Mm((q - c.ColAxisPt).DotProduct(c.Up));
        internal static int Side(BeamColumnCtx c) => c.N.DotProduct(c.Col.W) > 0 ? 1 : -1;

        /// <summary>Registry.Turn: beams at the column flanges before those at the web, whose joints see the stiffeners of the first ones.</summary>
        internal static int Turn(IEnumerable<object> ctxs) => ctxs.OfType<BeamColumnCtx>().Any(c => !c.Over && !c.ToFlange) ? 1 : 0;

        /// <summary>A plate centred on a beam flange (yFace: its outer face, tf: its thickness, n: outward). tf = -t: a plate on the outer face.</summary>
        internal static ColumnPlate Plate(BeamColumnCtx c, double yFace, double tf, XYZ n, double t, double leg, int side = 0, bool ofBeam = false) => new ColumnPlate
        { Z = Z(c, c.Pc) + yFace - Math.Sign(n.DotProduct(c.V)) * tf / 2, T = t, Leg = leg, Side = side, OfBeam = ofBeam, Level = ofBeam ? 0 : Math.Sign(n.DotProduct(c.V)) };

        /// <summary>Plates of the neighbours on this beam's side of the column web.</summary>
        internal static List<ColumnPlate> Plates(BeamColumnCtx c) => c.Near == null ? new List<ColumnPlate>() : c.Box || c.Round ? c.Near.Plates : c.Col == null || c.ToFlange ? new List<ColumnPlate>() : c.Near.Plates.Where(r => r.Side == 0 || r.Side == Side(c)).ToList();

        /// <summary>Bolts through the column flange: heads inside clear the stiffeners of the other beams.</summary>
        internal static void Bolts(List<Check> L, BeamColumnCtx c, IEnumerable<double> rows, double nut)
        {
            var ys = rows.ToList(); if (c.Near == null || c.Near.Plates.Count == 0 || ys.Count == 0) return;
            double z = Z(c, c.Pc);
            var (free, r) = c.Near.Plates.Select(q => (ys.Min(y => Math.Abs(z + y - q.At(c))) - q.T / 2 - nut - q.Leg - (q.Leans ? (c.ColFaceTf + 15) * Math.Max(Math.Abs(q.M), Math.Abs(q.M2)) : 0), q)).OrderBy(x => x.Item1).First();
            L.Add(Check.Rule(free >= 2 - 1e-6, free + r.Leg < 0 ? Severity.Error : Severity.Warning, $"Bolt heads clear the column stiffeners of the other beam and their welds: {U.F(Math.Round(free, 1))} ≥ 2"));
        }

        /// <summary>Bolt rows of a pinned type through the flange of an I column, on the beam axes; other types: none (the rigid ones have their own list).</summary>
        internal static IEnumerable<double> FlangeRows(IConnectionType t, BeamColumnCtx c, ParamSet p)
        {
            if (c.Box || c.Round || !c.ToFlange) yield break;
            switch (t.Kind.Substring(t.Kind.IndexOf('.') + 1))
            {
                case "EndPlate": case "AngleCleats": for (int i = 0; i < p.I("rows"); i++) yield return c.yTop - p.D("top") - p.D("e1") - i * p.D("p1"); break;
                case "EndPlateFull": for (int i = 0; i < p.I("rows"); i++) yield return c.yTop - p.D("e1") - i * p.D("p1"); break;
                case "SeatAngles": yield return c.yBot - p.D("wsv"); if (p.B("top")) yield return c.yTop + p.D("wtv"); break;
            }
        }

        /// <summary>Column stiffeners of this connection against the beams that run up to the column web.</summary>
        internal static void Stiffeners(List<Check> L, BeamColumnCtx c, List<ColumnPlate> own)
        {
            if (Meets(c.Near, own) is string code) L.Add(new Check(Severity.Error, code == "P1w" ? "The column stiffeners meet the plate of P1w at the column web: switch them off here, or move that plate" : $"The column stiffeners meet {code} at the column web: switch them off here, or take P1w for that beam"));
        }

        static string Meets(Near near, List<ColumnPlate> own) => near == null ? null :
            near.Beams.Where(b => own.Any(r => (r.Side == 0 || b.side == r.Side) && r.Hi + r.Up(100) > b.lo + 0.5 && r.Lo - r.Down(100) < b.hi - 0.5)).Select(b => b.code).FirstOrDefault();

        static List<ColumnPlate> PlatesOf(IConnectionType t, object ctx, ParamSet p)
        {
            var l = new List<ColumnPlate>(); var c = ctx as BeamColumnCtx;
            if (t is TwoSided two && ctx is TwoSidedCtx tc) { var (one, other) = two.Plates(tc, p); l.AddRange(one); l.AddRange(other); }
            else if (t is TubeMulti many && ctx is TubeMultiCtx mc) l = many.ColumnPlates(mc, p);
            else if (c != null && (c.Box || c.Round))
            {
                double leg = p.B("welds") ? p.D(t is FlangePlates ? "kfp" : "kfd") : 0;
                if (t is FlangePlates) l = Pair(c, -p.D("ft"), -p.D("ft"), p.D("ft"), leg, p.D("hr"));
                else if (t is WeldedBeam || t is StubSpliceTube) l = Pair(c, c.tfTop, c.tfBot, p.D("td"), leg, p.D("pr"));
            }
            else if (c?.Col != null) l = t is ExtendedEndPlate e ? e.ColumnPlates(c, p) : t is FlangePlates f ? f.ColumnPlates(c, p) : t is WeldedBeam w ? w.ColumnPlates(c, p) : l;
            if (t is Capped && c?.Col != null && !c.Box && !c.Round && p.B("cap") && p.B("capF")) l.Add(FlushCap.Plate(c, p, p.D("capT"), p.B("welds") ? p.D("capK") : 0));
            if (t is CapBolted && ctx is CapCtx on && !on.Tube && !on.Cross) l.Add(CapBolted.PlateOf(on, p));
            foreach (var r in l) r.Code = Registry.Code(t.Kind);
            return l;
        }
        static List<ColumnPlate> Pair(BeamColumnCtx c, double tfTop, double tfBot, double t, double leg, double beyond)
        {
            var l = new List<ColumnPlate> { Plate(c, c.yTop, tfTop, c.V, t, leg), Plate(c, c.yBot, tfBot, -c.V, t, leg) };
            foreach (var r in l) r.Out = beyond;
            return l;
        }

        /// <summary>The beams of a connection, each as its own geometry.</summary>
        static IEnumerable<BeamColumnCtx> Each(object ctx) => ctx is TwoSidedCtx tc ? new[] { tc.C1, tc.C2 } : ctx is TubeMultiCtx mc ? mc.C.ToArray() : ctx is BeamColumnCtx c ? new[] { c } : new BeamColumnCtx[0];
        static bool IsFin(string kind) => kind.StartsWith("BeamColumn.FinPlate", StringComparison.Ordinal);

        /// <summary>Plan view, mm: a rectangle from u0 to u1 along the beam from the column face, v0 to v1 across it.</summary>
        static (double x, double y)[] Quad(BeamColumnCtx c, double u0, double u1, double v0, double v1)
        {
            var o = c.Pc - c.ColAxisPt; var x = XYZ.BasisX; if (Math.Abs(c.Up.X) > 0.9) x = XYZ.BasisY;
            x = (x - c.Up * x.DotProduct(c.Up)).Normalize(); var y = c.Up.CrossProduct(x);
            (double, double) P(double u, double v) { var q = o - c.Oh * U.Ft(u) + c.Right * U.Ft(v); return (U.Mm(q.DotProduct(x)), U.Mm(q.DotProduct(y))); }
            return new[] { P(u0, v0), P(u1, v0), P(u1, v1), P(u0, v1) };
        }

        /// <summary>P1, H1: the shortest distance of the beam end from the column at which it meets neither the diaphragms nor the beams of the others.</summary>
        static double GapFor(BeamColumnCtx c, IList<(IConnectionType type, object ctx, ParamSet p)> others, bool cut = false)
        {
            double z = Z(c, c.Pc), k = Math.Max(0.1, Math.Cos(c.SlopeDeg * Math.PI / 180)), rise = c.O.DotProduct(c.Up) / k;
            // heights of this beam over the first 300 mm from the column
            double lo = z + c.yBot / k + Math.Min(0, -rise * 300), hi = z + c.yTop / k + Math.Max(0, -rise * 300);
            var zones = new List<(double x, double y)[]>(); double least = 10;
            foreach (var (t, cx, p) in others)
            {
                foreach (var o in Each(cx).Where(o => !o.Over))
                {
                    double ko = Math.Max(0.1, Math.Cos(o.SlopeDeg * Math.PI / 180)), zo = Z(o, o.Pc);
                    if (zo + o.yBot / ko > hi || zo + o.yTop / ko < lo) continue;
                    double half = Math.Max(U.Mm(o.Bm.B), IsFin(t.Kind) ? 0 : p.D("B")) / 2 + 5, mid = BeamColumnAnalysis.WebCenterRight(o);
                    // a fin plate that is only set makes room too: both beams end where their flanges part
                    double from = !IsFin(t.Kind) ? 0 : p.B(Flow.InModel) && !p.B("fc") ? p.D("gap") : Math.Max(p.D("gap"), Parted(o, c));
                    if (cut && Shares(t, p, o, c)) continue;   // each beam stays on its side of the plane between them
                    if (IsFin(t.Kind) && !p.B(Flow.InModel)) least = Math.Max(least, U.Ceil5(Parted(c, o)));
                    zones.Add(Quad(o, from, 2000, mid - half, mid + half));
                }
                if (!(c.Box || c.Round)) continue;
                var first = Each(cx).FirstOrDefault(); if (first == null) continue;
                foreach (var r in PlatesOf(t, cx, p).Where(r => r.Lo < hi && r.Hi > lo))
                {
                    var (a, b) = TubeDiaphragm.Across(first);
                    zones.Add(Quad(first, -first.ColDepthN - r.Out - 10, r.Out + 10, a - r.Out - 10, b + r.Out + 10));
                }
            }
            double w = U.Mm(c.Bm.B) / 2, m = BeamColumnAnalysis.WebCenterRight(c);
            for (double g = least; g <= 400; g += 5)
                if (!zones.Any(q => TubeMulti.Overlap(q, Quad(c, g, 2000, m - w, m + w)))) return g > 10 ? g : 0;
            return 0;   // no gap helps: the message after the build tells
        }

        /// <summary>Two beams at a sharp angle in plan: how far from the column face the first one has to end so that both can end alike, clear of each other.</summary>
        static double Parted(BeamColumnCtx a, BeamColumnCtx b)
        {
            double cos = a.Oh.DotProduct(b.Oh), sin = Math.Sqrt(Math.Max(0, 1 - cos * cos)); if (cos < 0.05 || sin < 0.17) return 0;
            double ha = U.Mm(a.Bm.B) / 2 + 5, hb = U.Mm(b.Bm.B) / 2 + 5;
            return Math.Max(0, (hb + ha * cos) / sin - U.Mm((a.Pc - a.ColAxisPt).DotProduct(-a.Oh)));
        }

        /// <summary>The fin plate beam o keeps to its side of the plane between it and beam c: it ends where the flanges part, or its corners are cut too.</summary>
        static bool Shares(IConnectionType t, ParamSet p, BeamColumnCtx o, BeamColumnCtx c) => IsFin(t.Kind) && o.Round && Math.Abs(o.Oh.DotProduct(c.Oh)) < 0.985 && (!p.B(Flow.InModel) || p.B("fc") || p.D("gap") >= Parted(o, c) - 1);
        /// <summary>Half of the clear distance between two beams whose flange corners are cut, mm.</summary>
        internal const double CutAir = 10;
        /// <summary>The upright planes along which the flange corners of beam c are cut: halfway to each fin plate beam beside it at a sharp angle, less CutAir.</summary>
        static List<(XYZ p, XYZ n)> Corners(BeamColumnCtx c, IList<(IConnectionType type, object ctx, ParamSet p)> others)
        {
            var res = new List<(XYZ, XYZ)>(); double z = Z(c, c.Pc);
            foreach (var (t, cx, p) in others.Where(o => IsFin(o.type.Kind)))
                foreach (var o in Each(cx).Where(o => !o.Over))
                {
                    double zo = Z(o, o.Pc); if (zo + o.yBot > z + c.yTop || zo + o.yTop < z + c.yBot) continue;
                    if (Shares(t, p, o, c) && Middle(c, o) is ValueTuple<XYZ, XYZ> q) res.Add(q);
                }
            return res;
        }
        /// <summary>The upright plane halfway between two beams at a sharp angle in plan, on the side of beam c; null: they do not stand so.</summary>
        static (XYZ p, XYZ n)? Middle(BeamColumnCtx c, BeamColumnCtx o)
        {
            XYZ a = -c.Oh, b = -o.Oh; double cos = a.DotProduct(b), sin = Math.Sqrt(Math.Max(0, 1 - cos * cos)); if (cos < -0.5 || sin < 0.17) return null;
            // where the axes of the two beams cross in plan
            var d = o.Pc - c.Pc; d -= c.Up * d.DotProduct(c.Up); var side = (b - a * cos).Normalize();
            double s = d.DotProduct(a) - d.DotProduct(side) / sin * cos;
            var n = (b - a).Normalize(); return (c.Pc + a * s - n * U.Ft(CutAir), n);
        }
        /// <summary>The same planes from the beams that stand at the column, connected or not: the first beam of a node is built while the others have no
        /// connection yet, and its corners are cut for them already.</summary>
        internal static List<(XYZ p, XYZ n)> CornersInModel(Document doc, BeamColumnCtx c)
        {
            var res = new List<(XYZ, XYZ)>(); double z = Z(c, c.Pc);
            foreach (var b in Around(doc, c.Column, c.Beam.Id))
                try
                {
                    if (!((b.Location as LocationCurve)?.Curve is Curve l) || !l.IsBound) continue;
                    double Off(XYZ q) { var d = q - c.ColAxisPt; return U.Mm((d - c.Up * d.DotProduct(c.Up)).GetLength()); }
                    if (Math.Min(Off(l.GetEndPoint(0)), Off(l.GetEndPoint(1))) > 1000) continue;   // passes by
                    var o = BeamColumnAnalysis.Analyze(doc, new List<Element> { c.Column, b }, true); double zo = Z(o, o.Pc);
                    if (zo + o.yBot > z + c.yTop || zo + o.yTop < z + c.yBot) continue;
                    if (Middle(c, o) is ValueTuple<XYZ, XYZ> q) res.Add(q);
                }
                catch (Exception) { }
            return res;
        }

        /// <summary>P1 round a tube: clear distance between the flanges of neighbouring beams, mm (Pavel 2026-12-24; practice, not a norm).</summary>
        const double FinRoom = 50;

        /// <summary>P1 at a round tube: the gap at which the flanges stand FinRoom apart when both beams end alike. A beam already built closer to the
        /// column does not count: this one cannot make the room alone.</summary>
        static double GoodGap(BeamColumnCtx c, IList<(IConnectionType type, object ctx, ParamSet p)> others)
        {
            double z = Z(c, c.Pc), res = 0;
            foreach (var (t, cx, p) in others.Where(o => IsFin(o.type.Kind)))
                foreach (var o in Each(cx).Where(o => !o.Over))
                {
                    double zo = Z(o, o.Pc); if (zo + o.yBot > z + c.yTop || zo + o.yTop < z + c.yBot) continue;
                    double cos = c.Oh.DotProduct(o.Oh), sin = Math.Sqrt(Math.Max(0, 1 - cos * cos)); if (cos < -0.5 || sin < 0.17) continue;
                    double air = FinRoom / 2 / Math.Sqrt((1 + cos) / 2), hc = U.Mm(c.Bm.B) / 2 + air, ho = U.Mm(o.Bm.B) / 2 + air;
                    double Need(BeamColumnCtx a, double ha, double hb) => U.Ceil5(Math.Max(0, (hb + ha * cos) / sin - U.Mm((a.Pc - a.ColAxisPt).DotProduct(-a.Oh))));
                    if (p.B(Flow.InModel) && p.D("gap") < Need(o, ho, hc) - 1e-6) continue;
                    res = Math.Max(res, Need(c, hc, ho));
                }
            return res > 10 ? res : 0;
        }

        /// <summary>Heights that beams running up to the column web take, with a seat below them.</summary>
        static IEnumerable<(double lo, double hi, int side, string code)> BeamsOf(IConnectionType t, object ctx, ParamSet p)
        {
            if (!Beside.AtWeb(t.Kind)) yield break;
            foreach (var c0 in ctx is TwoSidedCtx tc ? new[] { tc.C1, tc.C2 } : new[] { ctx as BeamColumnCtx })
            {
                if (c0 == null) continue;
                var (lo, hi) = Takes(t, c0, p);
                yield return (lo, hi, Side(c0), Registry.Code(t.Kind));
            }
        }

        /// <summary>Heights that a beam takes at the column with what stands above and below it: a seat, seat angles, an end plate deeper than the beam.</summary>
        static (double lo, double hi) Takes(IConnectionType t, BeamColumnCtx c0, ParamSet p)
        {
            var c = c0.Plumb(0); double z = Z(c, c.Pc), lo = z + c.yBot, hi = z + c.yTop; if (p == null) return (lo, hi);
            if (Beside.AtWeb(t.Kind) && c0.SlopeDeg > 0.5)
            {
                // a sloped beam between the column flanges is lower or higher at their edges than at the web
                double rise = -c0.O.DotProduct(c0.Up) / Math.Max(0.1, Math.Cos(c0.SlopeDeg * Math.PI / 180)) * U.Mm(c0.Col.WMax - c0.Col.WMin) / 2;
                lo += Math.Min(0, rise); hi += Math.Max(0, rise);
            }
            double A(string key) => AngleRules.Size(p, key)?.A ?? 0;
            switch (t.Kind.Substring(t.Kind.IndexOf('.') + 1))
            {
                case "Seat": case "SeatTube": case "SeatWeb": return (lo - p.D("ts") - p.D("hs"), hi + (p.B("top") ? p.D("tt") : 0));
                case "SeatAngles": case "SeatAnglesTube": case "SeatAnglesWeb": return (lo - A("seat"), hi + (p.B("top") ? A("topAngle") : 0));
                case "EndPlateFull": case "EndPlateFullWeb": return (lo - p.D("ov"), hi + p.D("ov"));
                default: return (lo, hi);
            }
        }

        /// <summary>Heights of the plates and angles bolted through the column web; empty: the joint has no bolts there.</summary>
        static IEnumerable<(double lo, double hi, int side)> BoltedToWeb(IConnectionType t, object ctx, ParamSet p)
        {
            foreach (var c0 in Each(ctx))
            {
                var c = c0.Plumb(0); double z = Z(c, c.Pc), top = z + c.yTop, bot = z + c.yBot; int side = 0;
                switch (t.Kind.Substring(t.Kind.IndexOf('.') + 1))
                {
                    case "EndPlateWeb": case "AngleCleatsWeb": side = Side(c0); yield return (top - p.D("top") - p.D("H"), top - p.D("top"), side); break;
                    case "EndPlateFullWeb": case "TwoSidedWebEndPlates": side = Side(c0); yield return (bot - p.D("ov"), top + p.D("ov"), side); break;
                    case "SeatAnglesWeb":
                        side = Side(c0); var (lo, hi) = Takes(t, c0, p); yield return (lo, bot, side); if (p.B("top")) yield return (top, hi, side); break;
                }
            }
        }

        /// <summary>Registry.Beside: hands the neighbours to the geometry of a type and says whether it can stand beside them.</summary>
        public static (string hard, string soft) Tell(Document doc, IConnectionType type, object ctx, IList<(IConnectionType type, object ctx, ParamSet p)> others)
        {
            var near = new Near { Capped = others.Any(o => o.p.B("cap") || o.p.B("capS") || o.p.B(TubeTop.Key) || Registry.OnTop.Contains(o.type.Kind) || o.type is CapEaves) };
            if (near.Capped && Registry.OnTop.Contains(type.Kind)) return ("Another connection already has a cap plate on this column.", null);
            if (ctx is CapCtx cap && AtSide(doc, cap) is string side) return (side, null);
            if (ctx is CapCtx lies)
                foreach (var o in others) foreach (var b in Each(o.ctx).Where(b => !b.Over))
                    if (AboveEnd(lies, b)) return ($"The beam of {Registry.Code(o.type.Kind)} ends at the side of the column at the height of this beam: the column cannot be cut down under this beam", null);
            if (type is CapEaves && ctx is BeamColumnCtx knee && AtKnee(doc, knee) is string other) return (other, null);
            var one = Each(ctx).FirstOrDefault();
            if (one == null || one.Over) return (null, null);
            foreach (var o in others) if (o.ctx is CapCtx on && MeetsMain(on, one, Registry.Code(o.type.Kind)) is string main) return (main, null);
            others = others.Where(o => Each(o.ctx).All(c => !c.Over)).ToList();
            foreach (var (t, cx, p) in others)
            {
                var plates = PlatesOf(t, cx, p); near.Plates.AddRange(plates);
                if (one.Box || one.Round) continue;
                near.Beams.AddRange(BeamsOf(t, cx, p));
                foreach (var b0 in Each(cx))
                {
                    var b = b0.Plumb(0); int d = BeamColumnAnalysis.BoltD(p); double zb = Z(b, b.Pc);
                    foreach (var y in FlangeRows(t, b, p)) { double half = BeamColumnAnalysis.Dims(b, d).e / 2 + 2; foreach (int s in new[] { 1, -1 }) near.Beams.Add((zb + y - half, zb + y + half, s, Registry.Code(t.Kind))); }
                }
                // a fin plate that is only set moves clear of the stiffeners, one in the model stays where it is
                if (p.B(Flow.InModel) && t.Kind == "BeamColumn.FinPlateWeb" && cx is BeamColumnCtx fc) { var (lo, hi) = FinPlate.TakesAtWeb(t, fc, p); if (p.B("ribs")) { double at = (lo + hi) / 2; lo = at - 40; hi = at + 40; } near.Beams.Add((lo, hi, Side(fc), Registry.Code(t.Kind))); }   // with "ribs" its plate follows the stiffeners
                near.Beams.AddRange(plates.Where(r => r.OfBeam).Select(r => (r.Lo, r.Hi, r.Side, r.Code)));
            }
            // a plate of P1w that runs from stiffener to stiffener takes the whole height between them
            if (!one.Box && !one.Round)
                foreach (var (t, cx, p) in others.Where(o => o.type.Kind == "BeamColumn.FinPlateWeb" && o.p.B("ribs")))
                    if (cx is BeamColumnCtx fw && FinPlate.RibsAtWeb(t, fw, p, near.Plates.Where(r => !r.OfBeam && (r.Side == 0 || r.Side == Side(fw)))) is ValueTuple<double, double> rw) near.Beams.Add((rw.Item1, rw.Item2, Side(fw), Registry.Code(t.Kind)));
            if (IsFin(type.Kind)) { near.MinGap = GapFor(one, others); near.GoodGap = one.Round ? GoodGap(one, others) : 0; if (one.Round && (Math.Max(near.GoodGap, near.MinGap) > 10 || others.Any(o => IsFin(o.type.Kind) && o.p.B("fc")))) { near.Corners = Corners(one, others); near.MinGapCut = GapFor(one, others, true); } }
            double top = Z(one, one.Pc) + one.yTop;
            bool Over(double hi, double level) => hi > level && hi < level + 600;
            // P1w: its beam ends outside the column flanges, only its plate stands under the cap plate of the main beam (Pavel 2026-12-25)
            bool flush = type is Capped && !one.Box && !one.Round && one.ToFlange; double under = flush ? FlushCap.Plate(one, new ParamSet { ["capI"] = "1" }, 12, 0).Lo + 0.5 : top + 10.5;
            bool Above(IConnectionType t, object cx, ParamSet p) => t.Kind == "BeamColumn.FinPlateWeb" && cx is BeamColumnCtx fw ? Over(FinPlate.TakesAtWeb(t, fw, p).hi, under) : High(t, cx, p, top + 10.5);
            bool High(IConnectionType t, object cx, ParamSet p, double level) => Each(cx).Any(c => { double hi = Takes(t, c, p).hi; return hi > level && hi < level + 600; });
            near.NoCap = others.Where(o => Registry.IsRigid(o.type) && Each(o.ctx).Any(c => Math.Abs(Z(c, c.Pc) + c.yTop - top) < 600) || Above(o.type, o.ctx, o.p)).Select(o => Registry.Code(o.type.Kind)).FirstOrDefault();
            if (Registry.IsRigid(type) && others.FirstOrDefault(o => o.p.B(Flow.InModel) && o.p.B("cap") && Each(o.ctx).Any(c => Math.Abs(Z(c, c.Pc) + c.yTop - top) < 600)) is var capped && capped.type != null)
                return ($"Its plates rise above the beam, into the cap plate of {Registry.Code(capped.type.Kind)}. Switch the cap plate off there first (Edit Node)", null);
            void Set(Near n) { if (ctx is TwoSidedCtx tc) tc.Near = tc.C1.Near = tc.C2.Near = n; else foreach (var c in Each(ctx)) c.Near = n; }
            Set(near);
            if ((one.Box || one.Round) && !IsFin(type.Kind))
            {
                var me = new List<(IConnectionType, object, ParamSet)> { (type, ctx, type.Defaults(doc, ctx)) };
                foreach (var (t, cx, p) in others.Where(o => o.p.B(Flow.InModel) && IsFin(o.type.Kind)))
                    if (Each(cx).FirstOrDefault() is BeamColumnCtx fc && GapFor(fc, me) > p.D("gap") + 1)
                        return ($"Its plates would meet the beam of {Registry.Code(t.Kind)}, which ends too close to the column. Give that beam a gap of {U.F(GapFor(fc, me))} mm first (Edit Node)", null);
            }
            if (others.Where(o => o.p.B(Flow.InModel) && o.p.B("cap")).ToList() is var caps && caps.Count > 0)
            {
                var sizes = type.Defaults(doc, ctx);
                foreach (var o in caps)
                    // P1w: the beam ends outside the column, only its plate stands under the cap plate
                    if (type.Kind == "BeamColumn.FinPlateWeb" && ctx is BeamColumnCtx fin ? Each(o.ctx).Any(c => { double hi = FinPlate.TakesAtWeb(type, fin, sizes).hi, level = o.p.B("capF") && c.ToFlange ? FlushCap.Plate(c, o.p, o.p.D("capT"), 0).Lo : Z(c, c.Pc) + c.Plumb(0).yTop - (o.p.B("capF") ? o.p.D("capT") : -o.p.D("capZ")); return Over(hi, level); })
                        : Each(o.ctx).Any(c => High(type, ctx, sizes, Z(c, c.Pc) + c.Plumb(0).yTop + (o.p.B("capF") ? 0.5 : o.p.D("capZ")))))
                        return ($"Its parts rise above the beam, into the cap plate of {Registry.Code(o.type.Kind)}. Switch the cap plate off there first (Edit Node)", null);
            }
            if (one.Box || one.Round) return (IsFin(type.Kind) ? null : OnTube(type, ctx, type.Defaults(doc, ctx), near, others), null);
            var def = type.Defaults(doc, ctx); var mineAtWeb = BoltedToWeb(type, ctx, def).ToList();
            if (mineAtWeb.Count > 0)
                foreach (var (t, cx, p) in others)
                    if (BoltedToWeb(t, cx, p).Any(o => mineAtWeb.Any(m => m.side != o.side && m.lo < o.hi - 0.5 && m.hi > o.lo + 0.5)))
                        return ($"Its bolts through the column web would meet those of {Registry.Code(t.Kind)} on the other side. Take one connection for both beams (D2), or P1w for this beam", null);
            if (near.Plates.Count == 0 && near.Beams.Count == 0) return (null, null);
            if (near.Plates.Count > 0 && ctx is BeamColumnCtx fl && FlangeRows(type, fl, def).Any())
            {
                bool Hits(ParamSet p) { var b = fl.Plumb(0); var l = new List<Check>(); Bolts(l, b, FlangeRows(type, b, p), BeamColumnAnalysis.Dims(b, BeamColumnAnalysis.BoltD(p)).e / 2); return l.Any(k => k.Level == Severity.Error); }
                if (Hits(def) && Hits(AutoSize.Defaults(type, doc, ctx)))
                    return ($"Its bolts through the column flange would meet the column stiffeners of {near.Plates[0].Code}. Take P1 for this beam", null);
            }
            if (Beside.AtWeb(type.Kind))
            {
                double wide = U.Mm(one.Bm.B) / 2;
                foreach (var b in BeamsOf(type, ctx, def))
                    if (near.Plates.FirstOrDefault(r => (r.Side == 0 || r.Side == b.side) && r.Hi + r.Up(wide) > b.lo + 0.5 && r.Lo - r.Down(wide) < b.hi - 0.5) is ColumnPlate r1)
                        return (r1.Cap ? $"The beam would run between the column flanges into the cap plate of {r1.Code}. Take P1w, or a beam that lies lower" : $"The beam would run between the column flanges into the plates of {r1.Code}. Take P1w, or switch off the column stiffeners there", null);
                return (null, null);
            }
            var own = PlatesOf(type, ctx, def);
            if (own.FirstOrDefault(r => r.OfBeam) is ColumnPlate mine)
            {
                double wide = (one.ColFlangeInHi - one.ColFlangeInLo) / 2;
                foreach (var a in own.Where(r => r.OfBeam))
                    if (near.Plates.FirstOrDefault(r => (r.Side == 0 || r.Side == a.Side) && r.Hi + r.Up(wide) > a.Lo + 0.5 && r.Lo - r.Down(wide) < a.Hi - 0.5) is ColumnPlate r1)
                        return (r1.Leans ? $"Its level flange plates would meet the inclined column stiffeners of {r1.Code}. Take P1w for this beam" : $"Its flange plates would meet the column stiffeners of {r1.Code}. Switch the stiffeners off there to use this type", null);
                own = own.Where(r => !r.OfBeam).ToList();   // its stiffeners on the other side of the web
            }
            if (!(Meets(near, own) is string code)) return (null, null);
            if (own.Any(r => r.Cap) && Meets(near, own.Where(r => r.Cap).ToList()) != null)
            {
                // the cap plate cannot stand there: a stiffener under it instead
                near.NoCapS = true; Set(near); def = type.Defaults(doc, ctx); own = PlatesOf(type, ctx, def).Where(r => !r.OfBeam).ToList();
                if (Meets(near, own) == null) return (null, null);
            }
            var cc = Each(ctx).First(); double z0 = Z(cc, cc.ColAxisPt), end = z0 + ColumnTop.Height(cc, cc.Up, cc.ColAxisPt), low = z0 - ColumnTop.Height(cc, -cc.Up, cc.ColAxisPt); string plan, plan2 = null;
            if (type is TwoSided pair && ctx is TwoSidedCtx both)
            {
                var (one1, two2) = pair.Plates(both, def);
                plan = RibPlan.Make(one1, near, low, end); plan2 = RibPlan.Make(two2, near, low, end);
                var (n1, r1) = RibPlan.None(one1, plan); var (n2, r2) = RibPlan.None(two2, plan2); bool none2 = n2 || two2.All(r => r.Level == 0);
                if (n1 && none2) { near.NoStiff = true; near.StiffBy = r1 && (r2 || plan2 == null); }
            }
            else { plan = RibPlan.Make(own, near, low, end); var (none, replaced) = RibPlan.None(own, plan); if (none) { near.NoStiff = true; near.StiffBy = replaced; } }
            if (!near.NoStiff) { near.Ribs = plan; near.Ribs2 = plan2; }
            Set(near);
            if (near.NoStiff) return (null, near.StiffBy ? null : $"Built without column stiffeners, they would meet {code}: check the column web and flange by calculation");
            return (null, RibPlan.Lost(plan) || RibPlan.Lost(plan2) ? $"Some column stiffeners are left out, they would meet {code}: check the column web and flange by calculation" : null);
        }

        /// <summary>Every plate of a has one of b at its height.</summary>
        internal static bool InPlace(List<ColumnPlate> a, List<ColumnPlate> b) => a.Count > 0 && a.All(x => b.Any(y => Math.Abs((x.Lo + x.Hi) - (y.Lo + y.Hi)) / 2 <= 10));

        /// <summary>A beam can lie on the column only when no other beam runs into the side of the column up there: the column is cut down to the
        /// underside of the beam. Null: free.</summary>
        static string AtSide(Document doc, CapCtx t) => t.S.Count > 0 && SideBeam(doc, t.C, new[] { t.C.Beam.Id, t.Beam2?.Id }, t.Cx, t.S.Min(s => s.Z0) - 40, true)
            ? "Another beam ends at the side of this column at the same height: the column cannot be cut down under this beam" : null;

        /// <summary>The beam at the side of the column reaches above the column end under the beam that lies on it.</summary>
        static bool AboveEnd(CapCtx on, BeamColumnCtx side) => on.S.Count > 0 && U.Mm((side.Pc - on.Cx).DotProduct(side.Up)) + side.yTop > on.S.Min(s => s.Z0) - 40;

        /// <summary>Why a beam cannot stand at the side of a column on which another beam lies: the column ends under that beam, so this one meets the
        /// main beam (Pavel 2026-12-24, column drawn as a beam). Null: it ends at the column below.</summary>
        internal static string MeetsMain(CapCtx on, BeamColumnCtx side, string code)
        {
            if (!AboveEnd(on, side)) return null;
            return U.Mm((side.Pc - on.Cx).DotProduct(side.Up)) + side.yBot >= on.S.Min(s => s.Z0) - 40
                ? $"The column ends under the main beam ({code}): this beam meets the web of the main beam, not the column. That is a beam-to-beam joint, a category that is not made yet"
                : $"The column ends under the main beam ({code}), and this beam reaches above that end. It fits when its top is at least 40 mm below the underside of the main beam";
        }

        /// <summary>T6 takes the whole column top at the height of its beam: no room for a second beam there.</summary>
        static string AtKnee(Document doc, BeamColumnCtx c) => SideBeam(doc, c, new[] { c.Beam.Id }, c.Pc, c.Plumb(0).yBot)
            ? "Another beam ends at the side of this column at the same height: the eaves knee T6 is for one beam. Take R5 for this beam" : null;

        /// <summary>Another beam ends at the side of the column with its top above 'under' (mm from the point 'zero'). steel: a column drawn as a beam
        /// counts as Revit shows it, cut back under the main beam: a secondary beam above that end meets the main beam, not the column (Pavel 2026-12-24).</summary>
        static bool SideBeam(Document doc, BeamColumnCtx me, ElementId[] mine, XYZ zero, double under, bool steel = false)
        {
            foreach (var b in Around(doc, me.Column, mine))
            {
                BeamColumnCtx c;
                try { c = BeamColumnAnalysis.Analyze(doc, new List<Element> { me.Column, b }, true); }
                catch (Exception) { continue; }   // does not end at the side of this column
                if (steel && ColumnTop.EndsUnder(c)) continue;
                if (U.Mm((c.Pc - zero).DotProduct(me.Up)) + c.yTop > under) return true;
            }
            return false;
        }

        /// <summary>A beam at the other side of the column web at the same height: end plates on both sides would share their bolts.</summary>
        internal static bool Opposite(Document doc, BeamColumnCtx me)
        {
            double zero = Z(me, me.Pc);
            foreach (var b in Around(doc, me.Column, me.Beam.Id))
            {
                BeamColumnCtx c;
                try { c = BeamColumnAnalysis.Analyze(doc, new List<Element> { me.Column, b }, true); }
                catch (Exception) { continue; }
                double d = Z(me, c.Pc) - zero;
                if (c.N.DotProduct(me.N) < -0.5 && d + c.yTop > me.yBot && d + c.yBot < me.yTop) return true;
            }
            return false;
        }
        /// <summary>Beams at the opposite flange of the column at about the same height.</summary>
        internal static List<BeamColumnCtx> AcrossFlange(Document doc, BeamColumnCtx me)
        {
            var l = new List<BeamColumnCtx>(); double zero = Z(me, me.Pc);
            foreach (var b in Around(doc, me.Column, me.Beam.Id))
                try
                {
                    var c = BeamColumnAnalysis.Analyze(doc, new List<Element> { me.Column, b }, true);
                    if (c.N.DotProduct(me.N) < -0.9 && Math.Abs(Z(me, c.Pc) + c.yTop - zero - me.yTop) < 300) l.Add(c);
                }
                catch (Exception) { }
            return l;
        }
        /// <summary>Framing members near a column, without the given ones.</summary>
        static IEnumerable<Element> Around(Document doc, Element column, params ElementId[] mine)
        {
            var bb = column.get_BoundingBox(null); if (bb == null) return Enumerable.Empty<Element>();
            double pad = U.Ft(Pairs.ReachMm + 50), top = bb.Max.Z + U.Ft(1000);
            var box = new Outline(new XYZ(bb.Min.X - pad, bb.Min.Y - pad, bb.Min.Z), new XYZ(bb.Max.X + pad, bb.Max.Y + pad, top));
            return new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().WherePasses(new BoundingBoxIntersectsFilter(box)).Where(e => !mine.Contains(e.Id) && e.Id != column.Id);
        }

        /// <summary>Tube columns: diaphragms project all round, so nothing else can end at the tube at their level.</summary>
        static string OnTube(IConnectionType type, object ctx, ParamSet p, Near near, IList<(IConnectionType type, object ctx, ParamSet p)> others)
        {
            var own = PlatesOf(type, ctx, p); string fin = Each(ctx).First().Round ? "P1" : "H1";
            double lo, hi;
            if (own.Count > 0) { lo = own.Min(r => r.Lo); hi = own.Max(r => r.Hi); }
            else (lo, hi) = Takes(type, Each(ctx).First(), p);
            if (own.Count > 0)
                foreach (var o in others.Where(o => !IsFin(o.type.Kind) && PlatesOf(o.type, o.ctx, o.p).Count == 0 && Each(o.ctx).Any()))
                {
                    var (l, h) = Takes(o.type, Each(o.ctx).First(), o.p);
                    if (own.Any(r => r.Lo < h && r.Hi > l)) return $"Its plates would meet the beam of {Registry.Code(o.type.Kind)}. Take one connection for all beams, or {fin} for this beam";
                }
            else
            {
                // two beams at a sharp angle: only a fin plate can hold its beam far enough from the tube
                (double x, double y)[] Plan(BeamColumnCtx c, ParamSet q) { double w = Math.Max(U.Mm(c.Bm.B), Math.Max(q.D("B"), q.D("bs"))) / 2, m = BeamColumnAnalysis.WebCenterRight(c); return Quad(c, q.D("gap"), 2000, m - w, m + w); }
                var mine = Plan(Each(ctx).First(), p);
                foreach (var o in others.Where(o => !IsFin(o.type.Kind)))
                    foreach (var c in Each(o.ctx))
                    {
                        var (l, h) = Takes(o.type, c, o.p);
                        if (l < hi && h > lo && TubeMulti.Overlap(mine, Plan(c, o.p))) return $"The beam would meet the beam of {Registry.Code(o.type.Kind)}. Take {fin} for this beam";
                    }
            }
            foreach (var g in near.Plates.GroupBy(r => r.Code))
                if (own.Count > 0 ? g.Min(r => r.Lo) < hi && g.Max(r => r.Hi) > lo : g.Any(r => r.Lo < hi && r.Hi > lo))
                    return own.Count > 0 ? $"Its diaphragms would meet those of {g.Key}. Take one connection for all beams, or {fin} for this beam" : $"The beam would run into the diaphragms of {g.Key}. Take {fin} for this beam";
            return null;
        }
    }
}
