using System;
using System.Collections.Generic;
using System.Linq;
using Ook.Steel.Core.UI;

namespace Ook.Steel.BeamColumn
{
    /// <summary>What a card shows: the picked members in a simplified form (no Revit types: tools/SketchSvg draws the same cards).</summary>
    public class IsoView
    {
        public MemberKind Col = MemberKind.ColumnI;
        public bool Channel;
        /// <summary>Slope of the beams, degrees, + = rises from the column (one value per beam of a cap node). The picture uses ±12°.</summary>
        public double[] Slopes = { 0 };
        /// <summary>Plan directions of the beams of a node for several beams, degrees.</summary>
        public double[] Yaws;
        /// <summary>P1, P1w, H1: turn of the beam in plan from square to the column face, degrees, + anticlockwise from above. The picture uses ±30°.</summary>
        public double Yaw;
        /// <summary>Cap nodes with one beam: it ends on the column.</summary>
        public bool End;
        /// <summary>K1–K5: the selected beams.</summary>
        public CommonView Common;
        /// <summary>T1–T3: the beam lies across the web of an I column.</summary>
        public bool Cross;
        /// <summary>A joint at the side of a column that ends at the beam top (Pavel 2026-12-24); Level: its flush cap plate is level although the beam slopes.</summary>
        public bool Top, Level;
        /// <summary>The cap plate is in two halves that meet on the column axis (ridge, valley): slope of the other one out from the column, + up. Null: one plane.</summary>
        public int? Far;
        public override string ToString() => $"{Col}|{Channel}|{End}|{Cross}|{Top}{Level}{Far}|{string.Join(",", Slopes.Select(Sign))}|{(Yaws == null ? "" : string.Join(",", Yaws.Select(y => Math.Round(y))))}|{Sign(Yaw)}|{Common}";
        public static int Sign(double s) => Math.Abs(s) < 0.5 ? 0 : s > 0 ? 1 : -1;
    }

    /// <summary>What the card of a common node (K1–K5) shows of the selected beams.</summary>
    public sealed class CommonView
    {
        public int Mains = 2, Seconds = 1;
        /// <summary>The column ends at the beam tops.</summary>
        public bool Top;
        public bool Channel;
        /// <summary>The secondary beam lies lower than the main beams.</summary>
        public bool Lower;
        /// <summary>0 level, 1 both main beams fall from the column (ridge), 2 one slope through.</summary>
        public int Roof;
        /// <summary>K5 at a ridge: the main beams are bolted together with end plates.</summary>
        public bool Joined;
        /// <summary>K5: two beams end on the column (else one beam runs over it).</summary>
        public bool Ends;
        /// <summary>Secondary beams: 1 they fall away from the column, -1 they rise.</summary>
        public int Falls;
        /// <summary>K6: a round or square tube with beams in these plan directions, degrees.</summary>
        public bool Tube, Round; public double[] Yaws, Slopes;
        public CommonView On(bool joined) { var v = (CommonView)MemberwiseClone(); v.Ends = true; v.Joined = joined; return v; }
        public override string ToString() => $"{Mains}{Seconds}{Top}{Channel}{Lower}{Roof}{Joined}{Ends}{Falls}" + (Tube ? $"{Round}{string.Join(",", (Yaws ?? new double[0]).Select(y => Math.Round(y)))}{string.Join(",", (Slopes ?? new double[0]).Select(IsoView.Sign))}" : "");
    }

    /// <summary>Isometric cards of all beam-column subtypes (style and colours approved by Pavel 2026-12-23): one viewpoint, colours by part role.
    /// The picture follows the picked members: slope up or down, number and directions of the beams, channel, column section.
    /// Sizes are those of a typical node: column 300, beam 400 × 180.</summary>
    public static class IsoCards
    {
        const double B = 180, Tf = 14, Tw = 9, H = 400, Top = 200;      // beam, axis at z = 0
        const double Hc = 300, Tfc = 19, Twc = 11, R = 162.5, Show = 12; // column, slope shown
        static readonly Dictionary<string, Sketch> Cache = new Dictionary<string, Sketch>();

        /// <summary>Card of a subtype (kind without the category prefix), or null when there is none.</summary>
        public static Sketch Card(string kind, IsoView v = null)
        {
            v = v ?? new IsoView();
            string key = kind + "|" + v;
            lock (Cache)
            {
                if (Cache.TryGetValue(key, out var s)) return s;
                return Cache[key] = Draw(kind, v);
            }
        }

        // ---- one beam at the side of a column ----
        class Side
        {
            public Iso S; public MemberKind Col; public bool Web, Channel, Cut; public double Slope, X, Yaw;
            /// <summary>Near and far face of the beam web, middle of the beam width.</summary>
            /// <summary>Top of the column; CapZ: underside of a cap plate that lies above the beam, or a bare top at another height than usual.</summary>
            public ColumnEnd End; public double CapZ; public bool Level; public int? Far;
            public double Yn => Channel ? -40 : -Tw / 2; public double Yf => Channel ? -40 + Tw : Tw / 2; public double Mid => 0;
            public Side Column(double z0 = -390, double z1 = 390, double openLo = -290, double openHi = 290)
            {
                S.At(); double m = End == ColumnEnd.Flush && !Level ? Math.Tan(Slope * Math.PI / 180) : 0;
                if (End != ColumnEnd.Runs) { z1 = End == ColumnEnd.Flush ? Top - Cap : End == ColumnEnd.Above ? CapZ : Math.Min(z1, CapZ > 0 ? CapZ : Top + 25); openHi = Math.Min(openHi, z1 - 25); }
                if (End == ColumnEnd.Flush && Far != null && !Level) { TwoTops(S, z0, Math.Sign(Slope), Far.Value); return Joint(); }
                if (End == ColumnEnd.Flush)
                {
                    S.ColumnI(Hc, Hc, Tfc, Twc, z0, z1, false, m == 0 ? null : (Func<double, double>)(x => (x - X) * m));
                    S.At(X, 0, 0, 0, m == 0 ? 0 : Slope, true).Plate(-Hc, 0, -158, 158, Top - Cap, Top, Iso.End);
                    return Joint();
                }
                if (Col == MemberKind.ColumnRoundTube) S.ColumnRound(2 * R, 9, z0, z1);
                else if (Col == MemberKind.ColumnSquareTube) S.ColumnTube(Hc, 12, z0, z1, null, Cut ? new[] { -175.0, 175 } : null);
                else S.ColumnI(Hc, Hc, Tfc, Twc, z0, z1, Web, null, Web ? new[] { openLo, openHi } : null);
                if (End == ColumnEnd.Above) Lid(S, Col, z1);
                return Joint();
            }
            /// <summary>Frame of the joint: x = 0 on the column face, along the beam.</summary>
            public Side Joint() { S.At(X, 0, 0, Yaw, Slope, true); return this; }
            /// <summary>Distance along a beam turned in plan at which its near corner is as far from the column as that of a square beam at x.</summary>
            public double Out(double x) { double a = Math.Abs(Yaw) * Math.PI / 180; return Yaw == 0 ? x : (x + B / 2 * Math.Sin(a)) / Math.Cos(a); }
            /// <summary>Column stiffeners in line with the given heights (on the face).</summary>
            public Side Stiff(params double[] zs)
            {
                if (Col != MemberKind.ColumnI || Web) return this;
                S.At();
                foreach (var z in zs) S.Plate(-131, 131, -150, -5.5, z - 8, z + 8, Iso.Rib).Plate(-131, 131, 5.5, 150, z - 8, z + 8, Iso.Rib);
                return Joint();
            }
            public Side Beam(double x0, double x1 = 0)
            {
                if (x1 == 0) x1 = x0 + 480;
                if (Channel) { double a = Yaw * Math.PI / 180; S.At(X + 40 * Math.Sin(a), -40 * Math.Cos(a), 0, Yaw, Slope, true).BeamU(x0, x1, Top, H, 100, Tf, Tw); return Joint(); }
                S.BeamI(x0, x1, Top, H, B, Tf, Tw); return this;
            }
            /// <summary>Fin plate beside the web, bolts at xb.</summary>
            public Side Fin(double x1, double xb, double hz, double t = 10, double x0 = 0, params double[] zs)
            {
                S.Plate(x0, x1, Yn - t, Yn, -hz, hz, Iso.Cover); S.WeldZ(0, Yn - t, 9, -9, -hz, hz);
                foreach (var z in zs) S.Bolt('y', xb, 0, z, Yf, Yn - t, 22);
                return this;
            }
            /// <summary>Bolts of an end plate of thickness t into the column (its flange or web).</summary>
            public Side ColBolts(double t, double y, params double[] zs)
            {
                double b = Web ? -Twc : Col == MemberKind.ColumnI ? -Tfc : -12;
                foreach (var z in zs) foreach (var q in new[] { -y, y }) S.Bolt('x', 0, q, z, t, b, 22);
                return this;
            }
            public Side WebWeld(double x, double lo, double hi) { S.WeldZ(x, Yn, 9, -9, lo, hi); return this; }
            public Side TopWeld(double x, double z = Top, double b = B) { S.WeldY(x, z, 12, 12, -b / 2, b / 2); return this; }
        }
        static readonly double[] Three = { 70, 0, -70 };

        /// <summary>How the column ends: it runs on; a cap plate flush with the beam top; a level one above the beam and the parts of the joint; without a plate.</summary>
        enum ColumnEnd { Runs, Flush, Above, Bare }
        const double Cap = 16;
        /// <summary>An I column cut in two slopes under two cap plates that meet on its axis; the plate on the +x side ends at the beam top. s0, s1: + the
        /// half on this side rises away from the axis. Returns the height of the other plate at its column face, from the beam top.</summary>
        internal static double TwoTops(Iso s, double z0, int s0, int s1, double cap = Cap)
        {
            double m = Math.Tan(Show * Math.PI / 180), half = Hc / 2, z = -half * s0 * m;   // z: the axis above the beam top
            s.At().ColumnI(Hc, Hc, Tfc, Twc, z0, Top - cap, false, x => z + Math.Abs(x) * m * (x >= 0 ? s0 : s1));
            s.At(0, 0, z, 180, s1 * Show, true).Plate(0, half, -158, 158, Top - cap, Top, Iso.End);
            s.At(0, 0, z, 0, s0 * Show, true).Plate(0, half, -158, 158, Top - cap, Top, Iso.End);
            return z + half * s1 * m;
        }
        /// <summary>The top of a column that ends at the beam, as the defaults of the subtype make it, and the height of a plate above the beam.</summary>
        static (ColumnEnd end, double z) EndOf(string kind, bool web, MemberKind col)
        {
            bool Is(string k) => kind.StartsWith(k, StringComparison.Ordinal);
            if (kind == "ExtendedEndPlate" || kind == "TwoSidedExtended") return (ColumnEnd.Flush, 0);
            if (Is("SeatAngles")) return (ColumnEnd.Above, Top + 110);
            if (Is("Seat")) return (ColumnEnd.Above, Top + 60);
            if (Is("EndPlateFull")) return (ColumnEnd.Above, Top + 45);
            if (!Is("FinPlate") && !Is("EndPlate") && !Is("AngleCleats") && !Is("BearingSeat") && kind != "K6") return (ColumnEnd.Bare, 0);
            return web || col != MemberKind.ColumnI ? (ColumnEnd.Above, Top + 40) : (ColumnEnd.Flush, 0);
        }
        /// <summary>The subtype can close the column with a cap plate.</summary>
        internal static bool HasCap(string kind) => EndOf(kind, false, MemberKind.ColumnI).end != ColumnEnd.Bare || Diaphragms(kind);
        static void Lid(Iso s, MemberKind col, double z)
        {
            bool round = col == MemberKind.ColumnRoundTube; double o = (round ? R : Hc / 2) + 20, w = o * Math.Tan(Math.PI / 8);
            if (round) s.At().PlateXY(z, z + Cap, Iso.End, new[] { o, -w, o, w, w, o, -w, o, -o, w, -o, -w, -w, -o, w, -o });   // an octagon, as it is built
            else s.At().Plate(-o, o, -o, o, z, z + Cap, Iso.End);
        }
        /// <summary>S and C types: at the column top the upper diaphragm is a full plate on the end of the tube (Pavel 2026-12-24).</summary>
        static bool Diaphragms(string kind) => kind.StartsWith("Tube", StringComparison.Ordinal) || kind.StartsWith("Round", StringComparison.Ordinal);

        static Side New(IsoView v, bool web = false, MemberKind? col = null, string kind = null)
        {
            var c = Frame(v, web, col, kind);
            if (v.Top) (c.End, c.CapZ) = EndOf(kind, web, c.Col);
            // the beam rises over the edge of the plate
            if (c.End == ColumnEnd.Above && c.Slope > 0) c.CapZ += (web ? Hc / 2 + 20 : 20) * Math.Tan(c.Slope * Math.PI / 180);
            c.Level = v.Level; c.Far = v.Far; return c;
        }
        static Side Frame(IsoView v, bool web, MemberKind? col, string kind)
        {
            var k = col ?? v.Col; int sg = IsoView.Sign(v.Slopes.FirstOrDefault());
            return new Side { S = new Iso(), Col = k, Web = web, Channel = v.Channel, Slope = sg * Show, Yaw = kind == "FinPlate" && k != MemberKind.ColumnRoundTube || kind == "FinPlateWeb" || kind == "FinPlateTube" ? IsoView.Sign(v.Yaw) * 30 : 0, X = web ? Twc / 2 : k == MemberKind.ColumnRoundTube ? R : Hc / 2 };
        }

        static Sketch Draw(string kind, IsoView v)
        {
            const MemberKind sq = MemberKind.ColumnSquareTube, rd = MemberKind.ColumnRoundTube, ic = MemberKind.ColumnI;
            Side New(IsoView w, bool web = false, MemberKind? col = null) => IsoCards.New(w, web, col, kind);
            switch (kind)
            {
                case "K1": case "K2": case "K3": case "K4": case "K5": case "K5s": return IsoCommon.Card(kind, v.Common);
                case "K6": return Fins(v.Common?.Round != false, Turned(v.Common?.Yaws, new[] { 0.0, -72, -144, 144, 72 }), v.Common?.Top == true, v.Common?.Slopes);
                case "FinPlate": return Fin(New(v).Column(), 10);
                case "FinPlateWeb": return Fin(New(v, true, ic).Column(), 160);
                case "FinPlateTube": return Fin(New(v, false, sq).Column(), 10);
                case "FinPlateThrough": { var c = New(v, false, sq); c.Cut = true; return c.Column().Beam(10).Fin(115, 60, 115, 10, -Hc - 35, Three).S.WeldZ(-12, c.Yn - 10, -9, -9, -115, 115).ToSketch(); }
                case "EndPlate": return EndPlate(New(v, false, ic).Column(), false);
                case "EndPlateWeb": return EndPlate(New(v, true, ic).Column(), false);
                case "EndPlateFull": return EndPlate(New(v, false, ic).Column(), true);
                case "EndPlateFullWeb": return EndPlate(New(v, true, ic).Column(), true);
                case "EndPlateTube": return EndPlate(New(v, false, sq).Column(), false);   // blind bolts
                case "Seat": return Seat(New(v).Column(-460, 330));
                case "SeatTube": return Seat(New(v, false, sq).Column(-460, 330));
                case "SeatWeb": return Seat(New(v, true, ic).Column(-480, 390, -410, 300));
                case "AngleCleats": return Cleats(New(v, false, ic).Column());
                case "AngleCleatsWeb": return Cleats(New(v, true, ic).Column());
                case "AngleCleatsTube": return Cleats(New(v, false, sq).Column());
                case "SeatAngles": return SeatAngles(New(v, false, ic).Column(-440, 380));
                case "SeatAnglesWeb": return SeatAngles(New(v, true, ic).Column(-470, 440, -380, 360));
                case "SeatAnglesTube": return SeatAngles(New(v, false, sq).Column(-440, 380));
                case "BearingSeat": return Bearing(New(v, false, ic).Column(-500, 330));
                case "ExtendedEndPlate": return Rigid(New(v, false, ic), 290, 290, new[] { 245.0, 125, -125, -245 });
                case "FlushEndPlate": return Rigid(New(v, false, ic), 215, 215, new[] { 125.0, 0, -125 });
                case "HaunchedEndPlate": return Haunched(New(v, false, ic), false);
                case "Welded": return Welded(New(v, false, ic));
                case "StubSplice": return Stub(New(v, false, ic));
                case "FlangePlates": return FlangePlates(New(v, false, ic), false);
                case "FlangePlatesWeb": return FlangePlates(New(v, true, ic), false);
                case "FlangePlatesWelded": return FlangePlates(New(v, false, ic), true);
                case "TwoSidedExtended": return TwoRigid(v);
                case "TwoSidedWebEndPlates": return TwoWeb(v);
                case "TubeExternalDiaphragms": case "TubeExternalDiaphragmsMulti": return External(false, Yaws(v, kind), v.Top);
                case "RoundExternalRing": case "RoundExternalRingMulti": return External(true, Yaws(v, kind), v.Top);
                case "TubeThroughDiaphragms": case "TubeThroughDiaphragmsMulti": return Through(false, false, Yaws(v, kind), 0, v.Top);
                case "RoundThroughDiaphragms": case "RoundThroughDiaphragmsMulti": return Through(true, false, Yaws(v, kind), 0, v.Top);
                case "TubeStubSplice": case "TubeStubSpliceMulti": return Through(false, true, Yaws(v, kind), IsoView.Sign(v.Slopes[0]) * Show, v.Top);
                case "RoundStubSplice": case "RoundStubSpliceMulti": return Through(true, true, Yaws(v, kind), IsoView.Sign(v.Slopes[0]) * Show, v.Top);
                case "CapThrough": return CapBolted(v.Col, false, false, v.Slopes, v.Channel, v.Cross);
                case "CapEnd": return CapBolted(v.Col, false, true, v.Slopes, v.Channel, v.Cross);
                case "CapRigid": return CapBolted(v.Col, true, v.End, v.Slopes);
                case "CapTwoEnds": return CapTwo(v.Col, v.Slopes, false, v.Channel, v.Cross);
                case "CapRidge": return CapTwo(v.Col, v.Slopes, true, false, v.Cross);
                case "CapBearing": return CapBearing();
                case "CapEaves": return v.Col == ic ? Haunched(New(v), true) : Through(v.Col == rd, false, new[] { 0.0 }, IsoView.Sign(v.Slopes[0]) * Show, true);
                default: return null;
            }
        }

        // ---------------- pinned ----------------
        static Sketch Fin(Side c, double x) { x = c.Out(x); double e = c.Web ? 52 : 50; return c.Beam(x).Fin(x + (c.Web ? 108 : 105), x + e, 115, 10, 0, Three).S.ToSketch(); }
        static Sketch EndPlate(Side c, bool full)
        {
            double h = full ? 215 : 115; const double t = 10;
            c.S.Plate(0, t, -85, 85, -h, h, Iso.End); c.Beam(t);
            c.ColBolts(t, 50, full ? new[] { 105.0, 35, -35, -105 } : Three).WebWeld(t, full ? -Top + Tf : -h, full ? Top - Tf : h);
            if (full) c.TopWeld(t);
            return c.S.ToSketch();
        }

        static Sketch Seat(Side c)
        {
            bool web = c.Web; double w = web ? 125 : 110;
            c.Beam(15);
            c.S.Plate(0, 170, -w, w, -Top - 18, -Top, Iso.Cover).PlateXZ(-7, 7, Iso.Rib, 0, -Top - 178, 20, -Top - 178, 160, -Top - 38, 160, -Top - 18, 0, -Top - 18)
                .Plate(0, 120, -75, 75, Top, Top + 10, Iso.Cover)
                .WeldY(0, Top + 10, 9, 9, -75, 75).WeldY(0, -Top - 18, 10, -10, -w, -7).WeldZ(0, -7, 9, -9, -Top - 178, -Top - 28);
            foreach (var y in new[] { -50.0, 50 }) if (!c.Channel || y > 0) c.S.Bolt('z', 100, c.Channel ? 25 : y, 0, -Top - 18, -Top + Tf, 22).Bolt('z', 80, c.Channel ? 25 : y, 0, Top - Tf, Top + 10, 20);
            return c.S.ToSketch();
        }

        static Sketch Cleats(Side c)
        {
            const double t = 10, a = 100, h = 115; bool tube = c.Col != MemberKind.ColumnI;
            c.Beam(12);
            foreach (var near in new[] { false, true })
            {
                double y0 = near ? c.Yn : c.Yf, s = near ? -1 : 1;
                c.S.Plate(0, t, Math.Min(y0, y0 + s * a), Math.Max(y0, y0 + s * a), -h, h, Iso.Cover)       // leg on the column
                   .Plate(t, a, Math.Min(y0, y0 + s * t), Math.Max(y0, y0 + s * t), -h, h, Iso.Cover);       // leg on the beam web
                if (tube) c.S.WeldZ(0, y0 + s * a, 9, s * 9, -h, h);
                else foreach (var z in Three) c.S.Bolt('x', 0, y0 + s * 60, z, t, c.Web ? -Twc : -Tfc, 20);
            }
            foreach (var z in Three) c.S.Bolt('y', 62, 0, z, c.Yf + t, c.Yn - t, 20);
            return c.S.ToSketch();
        }

        static Sketch SeatAngles(Side c)
        {
            bool tube = c.Col != MemberKind.ColumnI; double b = c.Web ? -Twc : -Tfc;
            c.Beam(12);
            c.S.Plate(0, 12, -90, 90, -Top - 150, -Top, Iso.Cover).Plate(12, 115, -90, 90, -Top - 12, -Top, Iso.Cover)
               .Plate(0, 8, -80, 80, Top, Top + 90, Iso.Cover).Plate(8, 90, -80, 80, Top, Top + 8, Iso.Cover);
            foreach (var y in new[] { -50.0, 50 })
            {
                c.S.Bolt('z', 70, y, 0, -Top - 12, -Top + Tf, 20).Bolt('z', 55, y, 0, Top - Tf, Top + 8, 20);
                if (!tube) c.S.Bolt('x', 0, y, -Top - 85, 12, b, 20).Bolt('x', 0, y, Top + 55, 8, b, 20);
            }
            if (tube) c.S.WeldZ(0, -90, 9, -9, -Top - 150, -Top).WeldY(0, Top + 90, 8, 8, -80, 80).WeldY(0, -Top - 150, 9, -9, -90, 90);
            return c.S.ToSketch();
        }

        static Sketch Bearing(Side c)
        {
            c.S.Plate(4, 24, -90, 90, -Top - 40, Top, Iso.End).Plate(0, 45, -110, 110, -Top - 200, -Top - 40, Iso.Cover);
            c.Beam(24).WebWeld(24, -Top + Tf, Top - Tf).ColBolts(24, 50, 90, -90);
            c.S.WeldZ(0, -110, 12, -12, -Top - 200, -Top - 40).WeldY(24, -Top, 8, -8, -90, 90);
            return c.S.ToSketch();
        }

        // ---------------- rigid, to a column flange ----------------
        static Sketch Rigid(Side c, double up, double dn, double[] zs)
        {
            // cap plate flush with the beam top: it takes the place of the top stiffener, the end plate and its bolts stay below it
            bool cap = c.End == ColumnEnd.Flush; if (cap) { up = Top; zs = zs.Where(z => z < Top).ToArray(); c.Column().Stiff(-Top + Tf / 2); } else c.Column().Stiff(Top - Tf / 2, -Top + Tf / 2);
            c.S.Plate(0, 20, -110, 110, -dn, up, Iso.End);
            c.Beam(20).ColBolts(20, 60, zs); if (!cap) c.TopWeld(20);
            return c.WebWeld(20, -Top + Tf, Top - Tf).S.ToSketch();
        }

        static Sketch Haunched(Side c, bool eaves)
        {
            const double hh = 240, lh = 430, zh = -Top - hh, d = 5; double up = eaves ? Top + 6 : Top + 90;
            if (!eaves && c.End != ColumnEnd.Runs) c.CapZ = Top + 110;   // the end plate needs the column up to its top
            c.Column(-620, eaves ? Top - 20 : 350); if (eaves) c.Stiff(zh + 7); else c.Stiff(Top - Tf / 2, zh + 7);
            if (eaves) c.S.At().Plate(-175, 150, -170, 170, Top - 20, Top, Iso.End).WeldY(150, Top - 20, 1, -1, -1, 1);
            c.Joint();
            c.S.Plate(0, 20, -110, 110, zh - 35, up, Iso.End);
            double q = 14 * Math.Sqrt(1 + hh * hh / (lh * lh));       // haunch flange thickness measured upright
            c.S.PlateXZ(-B / 2, B / 2, Iso.Extension, 20, zh, 20 + lh, -Top - q, 20 + lh, -Top, 20, zh + q).PlateXZ(-d, d, Iso.Extension, 20, zh + q, 20 + lh, -Top, 20, -Top);
            c.Beam(20, 620).ColBolts(20, 60, (eaves ? new double[0] : new[] { Top + 50.0 }).Concat(new[] { Top - 65, 0.0, -Top + 65, -Top - 75, zh + 75 }).ToArray());
            c.TopWeld(20).WebWeld(20, -Top + Tf, Top - Tf); c.S.WeldZ(20, -d, 8, -8, zh + q, -Top);
            return c.S.ToSketch();
        }

        /// <summary>Beam flanges butt welded to the column: the welds are drawn wide, they are all that tells this card from P1.</summary>
        static Sketch Welded(Side c)
        {
            c.Column().Stiff(Top - Tf / 2, -Top + Tf / 2);
            foreach (var z in new[] { Top - Tf, -Top }) c.S.Butt(0, 26, -B / 2 - 2, B / 2 + 2, z - 4, z + Tf + 4);
            return c.Beam(26).Fin(110, 65, 130, 10, 0, 80, 0, -80).S.ToSketch();
        }

        static Sketch Stub(Side c)
        {
            c.Column().Stiff(Top - Tf / 2, -Top + Tf / 2);
            foreach (var z in new[] { Top - Tf, -Top }) c.S.Butt(0, 26, -B / 2 - 2, B / 2 + 2, z - 4, z + Tf + 4);
            c.S.BeamI(26, 260, Top, H, B, Tf, Tw, Iso.Extension).WeldZ(0, -Tw / 2, 9, -9, -150, 150);
            Splice(c.S, 260);
            c.Beam(300, 700);
            return c.S.ToSketch();
        }
        /// <summary>Two end plates bolted together, the first from x.</summary>
        static void Splice(Iso s, double x)
        {
            s.Plate(x, x + 20, -105, 105, -275, 275, Iso.End).Plate(x + 20, x + 40, -105, 105, -275, 275, Iso.End);
            foreach (var z in new[] { 240.0, 130, -130, -240 }) foreach (var y in new[] { -58.0, 58 }) s.Bolt('x', 0, y, z, x + 40, x, 22);
            s.WeldY(x + 40, Top, 11, 11, -B / 2, B / 2).WeldZ(x + 40, -Tw / 2, 9, -9, -Top + Tf, Top - Tf).WeldY(x, Top, -11, 11, -B / 2, B / 2).WeldZ(x, -Tw / 2, -9, -9, -Top + Tf, Top - Tf);
        }

        static Sketch FlangePlates(Side c, bool welded)
        {
            bool web = c.Web; double x0 = web ? 160 : 10, L = x0 + (welded ? 230 : 260), w = welded ? 75 : 95;
            c.Column(-390, 390, -260, 260).Stiff(Top + 6, -Top - 6);
            if (web)
            {
                // full width to the tips of the column flanges, then down to the width of the beam flange
                double tip = Hc / 2 - Twc / 2; var form = new[] { new[] { 0.0, -131, tip, -131, tip, 131, 0, 131 }, new[] { tip, -131.0, L, -B / 2, L, B / 2, tip, 131 } }; w = 131;
                c.S.PlateXY(Top, Top + 12, Iso.Cover, form).PlateXY(-Top - 12, -Top, Iso.Cover, form);
            }
            else c.S.Plate(0, L, -w, w, Top, Top + 12, Iso.Cover).Plate(0, L, -(welded ? 105 : w), welded ? 105 : w, -Top - 12, -Top, Iso.Cover);
            c.S.WeldY(0, Top + 12, 11, 11, -w, w).WeldY(0, -Top - 12, 11, -11, -w, w);
            c.Beam(x0, L + 260).Fin(x0 + 105, x0 + 60, 90, 10, 0, 45, -45);
            if (welded)
                c.S.WeldY(L, Top, 11, 11, -w, w).PlateXZ(-w - 11, -w, Iso.WeldInk, x0 + 60, Top, L, Top, L, Top + 11, x0 + 60, Top + 11).PlateXZ(-B / 2 - 11, -B / 2, Iso.WeldInk, x0 + 60, -Top, L, -Top, L, -Top + 11, x0 + 60, -Top + 11);
            else foreach (var x in new[] { L - 170, L - 105, L - 40 }) foreach (var y in new[] { -52.0, 52 }) c.S.Bolt('z', x, y, 0, Top - Tf, Top + 12, 20).Bolt('z', x, y, 0, -Top + Tf, -Top - 12, 20);
            return c.S.ToSketch();
        }

        // ---------------- two beams at a column ----------------
        static Sketch TwoRigid(IsoView v)
        {
            // at the column top: one slope that runs through takes the cap plate along, else it is level
            int s0 = IsoView.Sign(v.Slopes[0]), s1 = IsoView.Sign(v.Slopes[v.Slopes.Length > 1 ? 1 : 0]); bool through = v.Top && !v.Level && s0 * s1 < 0; double m = through ? s0 * Math.Tan(Show * Math.PI / 180) : 0;
            bool two = v.Top && !v.Level && !through && (s0 != 0 || s1 != 0); double z2 = -m * Hc / 2;
            var c = New(new IsoView(), false, MemberKind.ColumnI);
            if (!v.Top) c.Column().Stiff(Top - Tf / 2, -Top + Tf / 2);
            else if (two) { z2 = TwoTops(c.S, -390, s0, s1); c.Stiff(-Top + Tf / 2); }
            else
            {
                c.S.At().ColumnI(Hc, Hc, Tfc, Twc, -390, Top - Cap, false, through ? x => x * m : (Func<double, double>)null);
                c.S.At(0, 0, 0, 0, through ? s0 * Show : 0, true).Plate(-Hc / 2, Hc / 2, -158, 158, Top - Cap, Top, Iso.End); c.Stiff(-Top + Tf / 2);
            }
            for (int i = 0; i < 2; i++)
            {
                int sg = IsoView.Sign(i < v.Slopes.Length ? v.Slopes[i] : v.Slopes[0]);
                c.S.At(i == 0 ? Hc / 2 : -Hc / 2, 0, i == 0 ? m * Hc / 2 : z2, i * 180, sg * Show, true).Plate(0, 20, -110, 110, -290, v.Top ? Top : 290, Iso.End).BeamI(20, 420, Top, H, B, Tf, Tw);
                foreach (var z in new[] { 245.0, 125, -125, -245 }.Where(q => !v.Top || q < Top)) foreach (var y in new[] { -60.0, 60 }) c.S.Bolt('x', 0, y, z, 20, -Tfc, 22);
                if (!v.Top) c.S.WeldY(20, Top, 12, 12, -B / 2, B / 2);
                c.S.WeldZ(20, i == 0 ? -Tw / 2 : Tw / 2, 9, i == 0 ? -9 : 9, -Top + Tf, Top - Tf);
            }
            return c.S.ToSketch();
        }
        static Sketch TwoWeb(IsoView v)
        {
            var c = New(new IsoView(), true, MemberKind.ColumnI); if (v.Top) c.End = ColumnEnd.Bare; c.Column();
            for (int i = 0; i < 2; i++)
            {
                c.S.At(i == 0 ? Twc / 2 : -Twc / 2, 0, 0, i * 180).Plate(0, 12, -85, 85, -115, 115, Iso.End).BeamI(12, 450, Top, H, B, Tf, Tw)
                   .WeldZ(12, i == 0 ? -Tw / 2 : Tw / 2, 9, i == 0 ? -9 : 9, -115, 115);
            }
            c.S.At(); foreach (var z in Three) foreach (var y in new[] { -50.0, 50 }) c.S.Bolt('x', 0, y, z, Twc / 2 + 12, -Twc / 2 - 12, 22);
            return c.S.ToSketch();
        }

        // ---------------- tubes with diaphragms ----------------
        /// <summary>Beam directions in the picture: turned so that one beam goes to the right and as many as possible are on the viewer's side.</summary>
        static double[] Yaws(IsoView v, string kind)
        {
            if (!kind.EndsWith("Multi", StringComparison.Ordinal)) return new[] { 0.0 };
            return Turned(v.Yaws, new[] { 0.0, -90, 180 });
        }
        static double[] Turned(double[] y, double[] usual)
        {
            if (y == null || y.Length < 2) return usual;
            double N(double a) { a %= 360; if (a > 180.01) a -= 360; if (a <= -180 + 0.01) a += 360; return a; }
            return y.Select(r => y.Select(a => N(a - r)).ToArray())
                .OrderByDescending(s => s.Count(a => a < 1 && a > -100)).ThenByDescending(s => s.Count(a => a < 1)).First();
        }
        static IEnumerable<double> BackToFront(double[] yaws) => yaws.OrderByDescending(a => a);

        static void Tube(Iso s, bool round, double z0, double z1) { s.At(); if (round) s.ColumnRound(2 * R, 9, z0, z1); else s.ColumnTube(Hc, 12, z0, z1); }

        /// <summary>K6: every beam round the tube on its own fin plate.</summary>
        static Sketch Fins(bool round, double[] yaws, bool top, double[] slopes = null)
        {
            var s = new Iso(); Tube(s, round, -390, top ? Top + 40 : 390); if (top) Lid(s, round ? MemberKind.ColumnRoundTube : MemberKind.ColumnSquareTube, Top + 40); double f = round ? R : Hc / 2;
            foreach (var a in BackToFront(yaws))
            {
                // beams at a sharp angle end where their flanges part
                double near = yaws.Where(q => q != a).Select(q => { double d = Math.Abs(q - a) % 360; return d > 180 ? 360 - d : d; }).DefaultIfEmpty(180).Min();
                double x0 = Math.Max(f + 10, near < 89 ? (B / 2 + 25 / Math.Cos(near * Math.PI / 360)) / Math.Tan(near * Math.PI / 360) : 0), r = a * Math.PI / 180;
                int n = -Math.Sin(r) - Math.Cos(r) > 0 ? 1 : -1;   // the plate is on the side of the web that looks to the viewer
                double yo = n * (Tw / 2 + 10);
                int at = Array.IndexOf(yaws, a); double up = slopes != null && at < slopes.Length ? IsoView.Sign(slopes[at]) * Show : 0;
                s.At(f * Math.Cos(r), f * Math.Sin(r), 0, a, up, true).BeamI(x0 - f, x0 - f + 400, Top, H, B, Tf, Tw).Plate(round ? -2 : 0, x0 - f + 105, Math.Min(yo, n * Tw / 2), Math.Max(yo, n * Tw / 2), -115, 115, Iso.Cover).WeldZ(0, yo, 9, n * 9, -115, 115);
                foreach (var z in Three) s.Bolt('y', x0 - f + 50, 0, z, -n * Tw / 2, yo, 22);
            }
            return s.ToSketch();
        }

        /// <summary>S1, C1: rings round the tube bolted to the beam flanges.</summary>
        /// <summary>Outline of the diaphragm round a tube with beams in these directions, h from the centre, as the plate is built; a circle when the beams stand too close.</summary>
        static double[] Outline(double[] yaws, double h, double half, bool exact)
        {
            const int N = 24; var e = RoundPolygon.Of(yaws.Select(a => ((a % 360 + 360) % 360, half, half)), h, exact);
            return e == null ? Enumerable.Range(0, N).SelectMany(i => { double q = 2 * Math.PI * i / N; return new[] { h * Math.Cos(q), h * Math.Sin(q) }; }).ToArray() : RoundPolygon.Points(e).SelectMany(p => new[] { p.u, p.w }).ToArray();
        }
        static Sketch External(bool round, double[] yaws, bool top)
        {
            var s = new Iso(); Tube(s, round, -390, top ? Top : 390);
            double f = round ? R : Hc / 2, h = f + 75, w = round ? h * Math.Tan(Math.PI / 8) : f, la = f + 300, wa = 100;
            foreach (var (z0, z1) in new[] { (Top, Top + 14), (-Top - 14, -Top) })
            {
                s.At(); bool lid = top && z0 > 0; var ink = lid ? Iso.End : Iso.Rib;   // at the column top the plate closes the tube
                // the ring: a square (octagon for a round tube) with the tube through it
                var oct = new[] { h, -w, h, w, w, h, -w, h, -h, w, -h, -w, -w, -h, w, -h };
                bool turned = round && yaws.Length > 1 && yaws.Any(a => Math.Abs(a / 45 - Math.Round(a / 45)) > 0.02);
                if (turned) oct = Outline(yaws, h, w, true);
                if (!round && yaws.Length == 1)
                {
                    // S1: one plate, the sides in one line from the ring to the flange plate, 53 mm off the tube corners
                    double e = f - wa, L = la - f, rho = 75 / Math.Sqrt(2), k = (e * L + rho * Math.Sqrt(L * L + e * e - rho * rho)) / (L * L - rho * rho), xh = la - (h - wa) / k;
                    s.At(0, 0, 0, yaws[0]).PlateXY(z0, z1, ink, new[] { la, -wa, la, wa, xh, h, -w, h, -h, w, -h, -w, -w, -h, xh, -h });
                    continue;
                }
                s.PlateXY(z0, z1, ink, oct);
                foreach (var a in yaws)
                {
                    s.At(0, 0, 0, a).PlateXY(z0, z1, ink, new[] { h, -w, la, -wa, la, wa, h, w });
                }
            }
            if (!round) { s.At(); foreach (var q in new[] { 0.0, -90 }) s.At(0, 0, 0, q).WeldY(f, top ? Top : Top + 14, 11, top ? -11 : 11, -f, f).WeldY(f, -Top - 14, 11, -11, -f, f); }
            else { s.At().WeldRing(f, top ? Top : Top + 14, 12, top ? -12 : 12).WeldRing(f, -Top - 14, 12, -12); }
            foreach (var a in BackToFront(yaws))
            {
                s.At(0, 0, 0, a).BeamI(f + 10, la + 200, Top, H, B, Tf, Tw).Plate(f - (round ? 2 : 0), f + 110, -Tw / 2 - 10, -Tw / 2, -90, 90, Iso.Cover).WeldZ(f, -Tw / 2 - 10, 9, -9, -90, 90);
                foreach (var z in new[] { 45.0, -45 }) s.Bolt('y', f + 65, 0, z, Tw / 2, -Tw / 2 - 10, 20);
                foreach (var x in new[] { la - 100, la - 38 }) foreach (var y in new[] { -52.0, 52 }) s.Bolt('z', x, y, 0, Top - Tf, Top + 14, 20).Bolt('z', x, y, 0, -Top + Tf, -Top - 14, 20);
            }
            return s.ToSketch();
        }

        /// <summary>S2, C2 (beams welded to through diaphragms), S3, C3 (stubs), T6 on a tube (cap: the upper diaphragm is the cap plate).</summary>
        static Sketch Through(bool round, bool stub, double[] yaws, double slope, bool cap)
        {
            const double t = 20, g = 8, zt = Top - Tf / 2, zb = -Top + Tf / 2;
            double f = round ? R : Hc / 2, o = f + (round ? 50 : 25), k = 25;
            // many beams: a larger diaphragm, 100 mm between their flanges
            double near = yaws.SelectMany(p => yaws.Where(q => q != p).Select(q => { double d = Math.Abs(q - p) % 360; return d > 180 ? 360 - d : d; })).DefaultIfEmpty(180).Min() * Math.PI / 360;
            if (round) o = Math.Max(o, Math.Min(f + 150, (50 + B / 2 * Math.Cos(near)) / Math.Sin(near)));
            if (round) k = Math.Min(o * (2 - Math.Sqrt(2)), o - B / 2 - 5);   // an octagon, its edge not narrower than the beam flange
            var s = new Iso();
            Tube(s, round, stub ? -420 : -390, zb - t / 2); Tube(s, round, zb + t / 2, zt - t / 2); if (!cap) Tube(s, round, zt + t / 2, stub ? 420 : 390);
            s.At(); bool turned = round && yaws.Any(q => Math.Abs(q / 90 - Math.Round(q / 90)) > 0.02);
            foreach (var z in new[] { zb, zt })
            {
                var ink = cap && z == zt ? Iso.End : Iso.Rib;
                if (turned) s.PlateXY(z - t / 2, z + t / 2, ink, Outline(yaws, o, B / 2 + 5, false));
                else s.PlateXY(z - t / 2, z + t / 2, ink, new[] { o, -o + k, o, o - k, o - k, o, -o + k, o, -o, o - k, -o, -o + k, -o + k, -o, o - k, -o });
                if (round) { if (!(cap && z == zt)) s.WeldRing(f, z + t / 2, 12, 12); s.WeldRing(f, z - t / 2, 12, -12); }
                else
                    foreach (var q in new[] { 0.0, -90 })
                    {
                        s.At(0, 0, 0, q); if (!(cap && z == zt)) s.WeldY(f, z + t / 2, 10, 10, -f, f); s.WeldY(f, z - t / 2, 10, -10, -f, f); s.At();
                    }
            }
            foreach (var y in BackToFront(yaws))
            {
                double x0 = o + g; bool side = Math.Abs(slope) > 0.1;
                s.At(0, 0, 0, y);
                if (side) s.At(o * Math.Cos(y * Math.PI / 180), o * Math.Sin(y * Math.PI / 180), 0, y, slope, true); double d = side ? o : 0;    // x from the diaphragm edge in a sloped frame
                foreach (var z in new[] { zb, zt }) s.Butt(o - d, x0 - d, -B / 2, B / 2, z - Tf / 2, z + Tf / 2);
                if (stub)
                {
                    s.BeamI(x0 - d, x0 + 190 - d, Top, H, B, Tf, Tw, Iso.Extension).Plate(f - (round ? 4 : 0) - d, x0 - d, -Tw / 2, Tw / 2, -150, 150, Iso.Extension).WeldZ(f - d, -Tw / 2, 9, -9, -150, 150);
                    Splice(s, x0 + 190 - d); s.BeamI(x0 + 230 - d, x0 + 500 - d, Top, H, B, Tf, Tw);
                }
                else
                {
                    s.BeamI(x0 - d, x0 + 345 - d, Top, H, B, Tf, Tw).Plate(f - (round ? 2 : 0) - d, f + 150 - d, -Tw / 2 - 12, -Tw / 2, -130, 130, Iso.Cover).WeldZ(f - d, -Tw / 2 - 12, 9, -9, -130, 130);
                    foreach (var z in new[] { 80.0, 0, -80 }) s.Bolt('y', f + 100 - d, 0, z, Tw / 2, -Tw / 2 - 12, 24);
                }
            }
            return s.ToSketch();
        }

        // ---------------- on the column top (z = 0: underside of the beam on the column axis) ----------------
        static double HalfOf(MemberKind k) => k == MemberKind.ColumnRoundTube ? R : Hc / 2;
        static void CapColumn(Iso s, MemberKind k, double z0, double drop, Func<double, double> top, bool cross = false)
        {
            s.At();
            if (k == MemberKind.ColumnRoundTube) s.ColumnRound(2 * R, 9, z0, -drop, top);
            else if (k == MemberKind.ColumnSquareTube) s.ColumnTube(Hc, 12, z0, -drop, top);
            else s.ColumnI(Hc, Hc, Tfc, Twc, z0, -drop, cross, top);
        }
        /// <summary>Channel beam on the cap plate: its web stands 40 mm behind the column axis, the open side with the stiffeners and bolts looks to the viewer.</summary>
        static void WebStiffU(Iso s, double u) => s.Plate(u - 8, u + 8, -58, 40 - Tw, Tf, H - Tf, Iso.Rib);
        static void WebStiff(Iso s, double u)
        {
            s.Plate(u - 8, u + 8, -B / 2 + 2, -Tw / 2, Tf, H - Tf, Iso.Rib).Plate(u - 8, u + 8, Tw / 2, B / 2 - 2, Tf, H - Tf, Iso.Rib).WeldZ(u + 8, -Tw / 2, 7, -7, Tf, H - Tf);
        }

        static Sketch CapBolted(MemberKind col, bool rigid, bool end, double[] slopes, bool channel = false, bool cross = false)
        {
            bool tube = col != MemberKind.ColumnI; double hf = HalfOf(col), tc = rigid ? 30 : 20;
            double deg = IsoView.Sign(slopes[0]) * Show, m = Math.Tan(deg * Math.PI / 180), k = Math.Cos(deg * Math.PI / 180);
            double ox = rigid ? tube ? 165 : 90 : tube ? 90 : 22, x0 = end ? -hf - (rigid || tube ? ox : 14) : -hf - 280, x1 = hf + 280;
            var s = new Iso(); CapColumn(s, col, rigid ? -470 : -420, tc / k, x => x * m, cross);
            s.At(0, 0, 0, 0, deg).Plate(-(hf + ox) / k, (hf + ox) / k, -hf - 20, hf + 20, -tc, 0, Iso.End);
            if (channel) s.At(0, 40, 0, 0, deg).BeamU(x0, x1, H, H, -100, Tf, -Tw).At(0, 0, 0, 0, deg); else s.BeamI(x0, x1, H, H, B, Tf, Tw);
            foreach (var x in cross ? new[] { 0.0 } : new[] { -hf + 9.5, hf - 9.5 }) if (channel) WebStiffU(s, x / k - tc * m); else WebStiff(s, x / k - tc * m);
            var rows = !rigid ? tube ? new[] { hf + 45 } : new[] { 60.0 } : tube ? new[] { hf + 45, hf + 115 } : new[] { hf - Tfc - 48, hf + 48 };
            foreach (var r in rows) foreach (var x in new[] { -r, r }) foreach (var y in channel ? new[] { -18.0 } : new[] { -55.0, 55 }) s.Bolt('z', x, y, 0, Tf, -tc, 22);
            if (rigid && tube)
                foreach (var sg in new[] { -1, 1 })
                    s.PlateXZ(-7, 7, Iso.Rib, sg < 0 ? new[] { -hf - 150 - tc * m, -tc, -hf - tc * m, -tc - 190, -hf - tc * m, -tc } : new[] { hf - tc * m, -tc, hf - tc * m, -tc - 190, hf + 150 - tc * m, -tc });
            if (!tube) s.WeldY(hf / k - tc * m, -tc, 9, -9, -hf, hf); else if (col == MemberKind.ColumnSquareTube) s.WeldY(hf / k - tc * m, -tc, 9, -9, -hf, -8);
            return s.ToSketch();
        }

        static Sketch CapTwo(MemberKind col, double[] slopes, bool joined = false, bool channel = false, bool cross = false)
        {
            bool tube = col != MemberKind.ColumnI; double hf = HalfOf(col), ox = tube ? 90 : 22; const double tc = 20;
            // slopes[0]: beam to the right, slopes[1]: to the left; the picture frames keep the uprights upright
            var sl = new[] { IsoView.Sign(slopes[0]) * Show, IsoView.Sign(slopes.Length > 1 ? slopes[1] : slopes[0]) * Show };
            var m = sl.Select(a => Math.Tan(a * Math.PI / 180)).ToArray();
            var s = new Iso(); CapColumn(s, col, -420, tc, x => x >= 0 ? x * m[0] : -x * m[1], cross);
            bool one = Math.Abs(m[0] + m[1]) < 1e-9;
            if (one) s.At(0, 0, 0, 0, sl[0], true).Plate(-hf - ox, hf + ox, -hf - 20, hf + 20, -tc, 0, Iso.End);
            for (int i = 1; i >= 0; i--)
            {
                s.At(0, 0, 0, i * 180, sl[i], true);
                if (!one) s.Plate(0, hf + ox, -hf - 20, hf + 20, -tc, 0, Iso.End);
                if (joined) { s.Plate(0, 20, -B / 2 - 8, B / 2 + 8, 1, H, Iso.End); s.WeldZ(20, i == 0 ? -Tw / 2 : Tw / 2, i == 0 ? 7 : -7, i == 0 ? -7 : 7, Tf, H - Tf); }
                double u = cross ? 34 : hf - 9.5; int back = i == 0 ? -1 : 1;
                if (channel) s.At(0, 40, 0, i * 180, sl[i], true).BeamU(6, hf + 280, H, H, back * 100, Tf, back * Tw).At(0, 0, 0, i * 180, sl[i], true); else s.BeamI(joined ? 20 : 6, hf + 280, H, H, B, Tf, Tw);
                if (channel) s.Plate(u - 8, u + 8, Math.Min(back * (-40 + Tw), back * 58), Math.Max(back * (-40 + Tw), back * 58), Tf, H - Tf, Iso.Rib);
                else s.Plate(u - 8, u + 8, -B / 2 + 2, -Tw / 2, Tf, H - Tf, Iso.Rib).Plate(u - 8, u + 8, Tw / 2, B / 2 - 2, Tf, H - Tf, Iso.Rib);
                if (!channel) s.WeldZ(i == 0 ? u + 8 : u - 8, i == 0 ? -Tw / 2 : Tw / 2, i == 0 ? 7 : -7, i == 0 ? -7 : 7, Tf, H - Tf);
                foreach (var y in channel ? new[] { back * 18.0 } : new[] { -55.0, 55 }) s.Bolt('z', tube ? hf + 45 : cross ? 90 : 65, y, 0, Tf, -tc, 22);
            }
            if (joined) { s.At(0, 0, 0, 0, 0, true); foreach (var z in new[] { 0.22, 0.6, 0.78 }) foreach (var y in new[] { -55.0, 55 }) s.Bolt('x', 0, y, z * H, 20, -20, 22); }
            s.At(0, 0, 0, 0, sl[0], true); if (col != MemberKind.ColumnRoundTube) s.WeldY(hf, -tc, 9, -9, -hf, hf);
            return s.ToSketch();
        }

        static Sketch CapBearing()
        {
            const double tc = 22, pk = 18;
            var s = new Iso(); CapColumn(s, MemberKind.ColumnI, -440, tc + pk, null);
            s.At().Plate(-172, 172, -170, 170, -tc - pk, -pk, Iso.End);
            foreach (var y in new[] { -1, 1 }) s.Plate(-10, 10, y < 0 ? -110 : 5.5, y < 0 ? -5.5 : 110, -tc - pk - 170, -tc - pk, Iso.Rib);
            s.WeldZ(10, -5.5, 8, -8, -tc - pk - 170, -tc - pk).WeldY(150, -tc - pk, 9, -9, -150, 150);
            for (int i = 1; i >= 0; i--)
            {
                s.At(0, 0, 0, i * 180).Plate(3, 23, -B / 2, B / 2, -pk, H, Iso.Rib).BeamI(23, 430, H, H, B, Tf, Tw).Plate(65, 125, -85, 85, -pk, 0, Iso.Cover);
                s.WeldZ(23, i == 0 ? -Tw / 2 : Tw / 2, 8, i == 0 ? -8 : 8, Tf, H - Tf);
                foreach (var y in new[] { -55.0, 55 }) s.Bolt('z', 95, y, 0, Tf, -tc - pk, 20);
            }
            s.At().Plate(-3, 3, -B / 2, B / 2, 60, 210, Iso.Cover);
            foreach (var z in new[] { 100.0, 170 }) foreach (var y in new[] { -52.0, 52 }) s.Bolt('x', 0, y, z, 23, -23, 20);
            return s.ToSketch();
        }
    }
}
