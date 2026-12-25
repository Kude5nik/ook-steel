using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Sketch = Ook.Steel.Core.UI.Sketch;

namespace Ook.Steel.BeamColumn
{
    /// <summary>P5 / P5w / H5: seat angle under the beam bottom flange + top angle on the top flange, pinned. The seat angle carries
    /// the reaction; the top angle only restrains the beam and must be thin (EN 1993-1-8 6.2.6.6 / 5.2.2: top and seat angles are
    /// semi-rigid unless the top angle is flexible). Angles run across the beam (length = beam flange width), legs on the column face,
    /// 2 bolts into each beam flange and 2 into the column per angle (one row, EN 1993-1-8 6.2.6.6); on a square tube the angles are
    /// welded to the wall at their ends (seat) / along the toe (top angle). Optional stiffener under the seat (stiffened seat).</summary>
    public abstract class SeatAngles : IConnectionType, IDimViews
    {
        protected readonly bool Web;
        protected virtual bool Tube => false;
        protected SeatAngles(bool web) { Web = web; }
        public abstract string Kind { get; }
        public abstract string Title { get; }
        public abstract string Description { get; }
        public abstract Sketch Preview { get; }
        public IList<(string, BuiltInCategory)> MemberPrompts => new List<(string, BuiltInCategory)>
        { ("Select the column", BuiltInCategory.OST_StructuralColumns), ("Select the beam", BuiltInCategory.OST_StructuralFraming) };

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            if (Tube) BeamColumnAnalysis.Require(c, false, 0.5, 0.5, false, Title, null, true);
            else BeamColumnAnalysis.Require(c, Web, 0.5, 0.5, false, "Seat and top angles to column flange", "Seat and top angles to column web");
            BuiltUp.Gate(Kind, c);
            return c;
        }

        public IList<(string name, Sketch sketch)> DimViews => DimSketches.SeatAngles(Web, Tube);

        static double Bf(BeamColumnCtx c) => 2 * Math.Min(U.Mm(c.Bm.Outer(c.Right)), U.Mm(c.Bm.Outer(-c.Right)));
        /// <summary>Stiffener under the seat: snip at the heel (root radius), 5 mm short of the toes.</summary>
        static double Snip(AngleSize s) => Math.Ceiling(s.R + 3);

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx; var p = new ParamSet();
            int d = BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes);
            // narrow beam flanges: a smaller bolt while two bolts do not fit across the flange (edge 1.2·d0, nut clear of the web root)
            double GaugeFor(int dd) => Math.Max(U.Ceil5(2 * (c.tw / 2 + c.r + BeamColumnAnalysis.Dims(c, dd).e / 2 + 2)), U.Ceil5(2.4 * Detailing.D0(dd)));
            var smaller = new[] { 20, 16, 12 }.Where(x => x < d && (c.BoltSizes.Count == 0 || c.BoltSizes.Contains(x))).ToList();
            foreach (var x in smaller) if ((Bf(c) - GaugeFor(d)) / 2 < 1.2 * Detailing.D0(d)) d = x;
            double d0 = Detailing.D0(d);
            var dims = BeamColumnAnalysis.Dims(c, d);
            var seat = AngleFamily.Parse("L150x100x12");
            var top = AngleFamily.Parse(d <= 12 ? "L80x6" : d <= 16 ? "L90x6" : "L120x8");
            double g = GaugeFor(d);
            double gc = g;
            if (!Web && !Tube) gc = Math.Max(g, U.Ceil5(2 * (U.Mm(c.Col.Tw) / 2 + c.ColR + dims.e / 2 + 2)));
            double Ls = Math.Max(Math.Round(Bf(c)), U.Ceil5(Math.Max(g, gc) + 2 * Detailing.Cut * d0));
            p["bolt"] = "M" + d; p["seat"] = seat.Name; p.Set("gap", 10); p.Set("Ls", Ls);
            p.Set("g", g); p.Set("gc", gc);
            p.Set("ws", AngleFamily.Gauge(seat.B)); p.Set("wsv", AngleFamily.Gauge(seat.A));
            p.Set("top", true); p["topAngle"] = top.Name; p.Set("wt", AngleFamily.Gauge(top.B)); p.Set("wtv", AngleFamily.Gauge(top.A));
            p.Set("stiff", false); p["tst"] = "10";
            p.Set("welds", true); p.Set("kf", (Tube ? Detailing.DefaultLeg(seat.T, c.ColFaceTf) : Detailing.DefaultLeg(Math.Min(seat.T, 10), Math.Max(seat.T, 10)))); p["weldType"] = "Shop";
            Evaluate(ctx, p);
            return p;
        }

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
            return new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(c), Sym = "d" },
                new FieldDef("Bolts", "g", "Gauge across the beam flange") { Sym = "p2" },
                Tube ? null : new FieldDef("Bolts", "gc", "Gauge of the column bolts") { Sym = "p2c" },
                new FieldDef("Bolts", "info_boltL", "Bolt length", FieldKind.Info),
                new FieldDef("Seat angle", "seat", "Seat angle (long leg on the column)", FieldKind.Choice) { Options = AngleRules.Options(true, true), Sym = "L1" },
                new FieldDef("Seat angle", "Ls", "Angle length (across the beam)") { Sym = "b" },
                new FieldDef("Seat angle", "gap", "Gap to column") { Sym = "g" },
                new FieldDef("Seat angle", "ws", "Beam bolts from the heel") { Sym = "w1" },
                Tube ? null : new FieldDef("Seat angle", "wsv", "Column bolts from the heel") { Sym = "w2" },
                new FieldDef("Seat angle", "stiff", "Stiffener under the seat (stiffened seat)", FieldKind.Bool),
                new FieldDef("Seat angle", "tst", "Stiffener thickness", FieldKind.Choice) { Options = th, Sym = "tst" },
                new FieldDef("Top angle", "top", "Top angle on the top flange", FieldKind.Bool),
                new FieldDef("Top angle", "topAngle", "Top angle", FieldKind.Choice) { Options = AngleRules.Options(true, false), Sym = "L2" },
                new FieldDef("Top angle", "wt", "Beam bolts from the heel") { Sym = "w3" },
                Tube ? null : new FieldDef("Top angle", "wtv", "Column bolts from the heel") { Sym = "w4" },
                new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool),
                new FieldDef("Welds", "kf", Tube ? "Weld leg" : "Weld leg (stiffener)") { Sym = "kf", Needs = Tube ? null : new[] { "stiff" } },
                new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } },
            }.Where(x => x != null).ToList();
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = (BeamColumnCtx)ctx; var L = new List<Check>();
            int d = BeamColumnAnalysis.BoltD(p);
            var sa = AngleRules.Size(p, "seat"); var ta = AngleRules.Size(p, "topAngle");
            bool top = p.B("top"), stiff = p.B("stiff"), welds = p.B("welds");
            double gap = p.D("gap"), Ls = p.D("Ls"), g = p.D("g"), gc = Tube ? g : p.D("gc"), ws = p.D("ws"), wsv = p.D("wsv"), wt = p.D("wt"), wtv = p.D("wtv"),
                   tst = p.D("tst"), kf = p.D("kf");
            p["info_members"] = $"{BeamColumnAnalysis.Members(c)}\nbeam h={U.F(c.hb)}, b={U.F(Bf(c))}, tw={U.F(c.tw)}"
                + (c.Box ? $"\ntube section {U.F(c.ColDepthN)}×{U.F(c.ColFaceB)}×{U.F(c.ColFaceTf)}" : "");
            if (sa == null) { L.Add(new Check(Severity.Error, "Unknown angle size: " + p.S("seat"))); return L; }
            if (top && ta == null) { L.Add(new Check(Severity.Error, "Unknown angle size: " + p.S("topAngle"))); return L; }
            var dims = BeamColumnAnalysis.Dims(c, d);
            double nut = dims.e / 2, bf = Bf(c);
            double tfc = BuiltUp.ColFlangeAt(c, gc / 2, d), wB = BuiltUp.BeamWash(c), wC = BuiltUp.ColWash(c);
            double gS = sa.T + BuiltUp.BeamT(c, false, g / 2, dims.e + 2), gSc = sa.T + tfc, gT = top ? ta.T + BuiltUp.BeamT(c, true, g / 2, dims.e + 2) : 0, gTc = top ? ta.T + tfc : 0;
            double LS = BeamColumnAnalysis.BoltLength(c, d, gS + wB), LSc = BeamColumnAnalysis.BoltLength(c, d, gSc + wC);
            double LT = top ? BeamColumnAnalysis.BoltLength(c, d, gT + wB) : 0, LTc = top ? BeamColumnAnalysis.BoltLength(c, d, gTc + wC) : 0;
            BuiltUp.BeamNote(L, c);
            p["info_boltL"] = $"seat angle {U.F(LS)}" + (Tube ? "" : $" / {U.F(LSc)}") + (top ? $", top angle {U.F(LT)}" + (Tube ? "" : $" / {U.F(LTc)}") : "") + (Tube ? "" : " (beam / column)");
            p.Set("gS", Math.Round(gS, 2)); p.Set("gSc", Math.Round(gSc, 2)); p.Set("gT", Math.Round(gT, 2)); p.Set("gTc", Math.Round(gTc, 2));
            p.Set("LS", LS); p.Set("LSc", LSc); p.Set("LT", LT); p.Set("LTc", LTc);

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            // bolts in the beam flanges
            Detailing.Pitch(L, "Gauge p2", g, d, true, Math.Min(sa.T, c.tfBot));
            Detailing.EdgeMin(L, "Bolt to beam flange edge", (bf - g) / 2, d, Detailing.Rolled);
            Detailing.ClearOfRoot(L, "Beam web", g / 2 - c.tw / 2 - c.r, d, nut);
            Detailing.EdgeMin(L, "Bolt to beam end", ws - gap, d);
            if (top) Detailing.EdgeMin(L, "Top angle bolt to beam end", wt - gap, d);
            Detailing.EdgeMin(L, "Bolt to angle end", (Ls - Math.Max(g, gc)) / 2, d);
            L.Add(Check.Width(bf + 40 - Ls, Ls <= U.Ceil5(Math.Max(g, gc) + 2 * Detailing.Cut * Detailing.D0(d)) + 1e-6, $"Angle length {U.F(Ls)} ≤ beam flange {U.F(bf)} + 40"));
            // seat angle
            AngleRules.LegBolt(L, "Seat angle, leg under the beam", sa.B, ws, sa, d, nut);
            L.Add(Check.Rule(sa.B - gap >= 60, Severity.Warning, $"Bearing length of the beam on the seat {U.F(sa.B - gap)} ≥ 60"));
            L.Add(Check.Rule(sa.A >= sa.B, Severity.Warning, $"Seat angle: long leg on the column {U.F(sa.A)} ≥ {U.F(sa.B)}"));
            Between.Bolts(L, c, Between.FlangeRows(this, c, p), nut);
            if (!Tube)
            {
                AngleRules.LegBolt(L, "Seat angle, leg on the column", sa.A, wsv, sa, d, nut);
                AngleRules.CornerBolts(L, c, "Seat angle", ws, wsv, sa.T, d, BuiltUp.ColWash(c) > 0);
                Detailing.Pitch(L, "Gauge of the column bolts", gc, d, true, Math.Min(sa.T, c.ColFaceTf));
            }
            // top angle: thin, so the joint stays pinned
            if (top)
            {
                AngleRules.LegBolt(L, "Top angle, leg on the beam", ta.B, wt, ta, d, nut);
                if (!Tube) { AngleRules.LegBolt(L, "Top angle, leg on the column", ta.A, wtv, ta, d, nut); AngleRules.CornerBolts(L, c, "Top angle", wt, wtv, ta.T, d, BuiltUp.ColWash(c) > 0); }
                L.Add(Check.Rule(ta.T <= 8 + 1e-6, Severity.Warning, $"Top angle t = {U.F(ta.T)} ≤ 8 (a thick top angle makes the joint semi-rigid, EN 1993-1-8 5.2.2)"));
                L.Add(Check.Rule(ta.T < sa.T, Severity.Warning, $"Top angle t = {U.F(ta.T)} < seat angle t = {U.F(sa.T)} (the top angle only restrains the beam)"));
            }
            L.Add(new Check(Severity.Info, "The seat angle carries the reaction, the top angle only restrains the beam. An unstiffened seat suits small reactions: for larger ones add the stiffener or use P6 (not calculated)"));
            if (stiff)
            {
                L.Add(Check.Rule(tst >= 8, Severity.Warning, $"Stiffener thickness {U.F(tst)} ≥ 8"));
                double clr = Math.Min(g, gc) / 2 - tst / 2 - (welds ? kf : 0);
                L.Add(Check.Rule(clr >= nut + 2, Severity.Warning, $"Seat nuts clear the stiffener{(welds ? " welds" : "")}: {U.F(clr)} ≥ {U.F(nut + 2)}"));
            }

            // on the column
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            double pc = c.BeamLineOnColA + c.Right.DotProduct(c.ColA) * webC;
            double m = Tube && welds ? kf : 0;
            BeamColumnAnalysis.OnColumnFace(L, c, Web, m > 0 ? "Angles + welds" : "Angles", pc - Ls / 2 - m, pc + Ls / 2 + m, !Tube);
            var colBolts = new[] { pc - gc / 2, pc + gc / 2 };
            if (Tube) BeamColumnAnalysis.TubeWall(L, c, "Seat angle", sa.T);
            else if (Web) { BeamColumnAnalysis.BeamBetweenColumnFlanges(L, c, gap); AngleRules.ColumnWebBolts(L, c, colBolts, nut); }
            else AngleRules.ColumnFlangeBolts(L, c, colBolts, d, nut);

            if (welds && (Tube || stiff))
            {
                if (Tube)
                {
                    Detailing.FilletWeld(L, "Seat angle to tube (both ends)", kf, sa.T, c.ColFaceTf, sa.A);
                    if (top) Detailing.FilletWeld(L, "Top angle to tube (along the toe)", kf, ta.T, c.ColFaceTf, Ls);
                }
                if (stiff) Detailing.FilletWeld(L, "Stiffener weld", kf, tst, sa.T, Math.Min(sa.A, sa.B) - sa.T - Snip(sa) - 5);
            }
            return L;
        }

        public void Prepare(Document doc, ParamSet p) =>
            AngleRules.Prepare(doc, p.B("welds") && (Tube || p.B("stiff")), AngleRules.Size(p, "seat"), p.B("top") ? AngleRules.Size(p, "topAngle") : null);

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var c = (BeamColumnCtx)ctx;
            Evaluate(c, p);
            int d = BeamColumnAnalysis.BoltD(p);
            var sa = AngleRules.Size(p, "seat") ?? throw new OokException("Unknown angle size: " + p.S("seat"));
            bool top = p.B("top"), stiff = p.B("stiff");
            var ta = top ? AngleRules.Size(p, "topAngle") ?? throw new OokException("Unknown angle size: " + p.S("topAngle")) : null;
            double gap = p.D("gap"), Ls = p.D("Ls"), g = p.D("g"), gc = Tube ? g : p.D("gc"), ws = p.D("ws"), wsv = p.D("wsv"), wt = p.D("wt"), wtv = p.D("wtv"), tst = p.D("tst");
            BeamColumnAnalysis.TrimBeam(doc, c, gap, rec);

            var R = c.Right; var Vv = c.V; var Out = -c.O;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            XYZ P(double x, double y, double r) => c.Pc + Out * U.Ft(x) + Vv * U.Ft(y) + R * U.Ft(r); // x from the column face, y from the beam line, r along Right
            var level = Place.LevelFor(doc, c.Beam, P(0, c.yBot, 0));

            // seat: heel at the column face under the bottom flange; long leg A down the column, leg B under the beam
            var seat = Place.Angle(doc, sa, P(0, c.yBot, webC - Ls / 2), R, -Vv, Out, Ls, level);
            rec.Parts.Add(seat.Id);
            FamilyInstance topA = null;
            if (top)
            {
                topA = Place.Angle(doc, ta, P(0, c.yTop, webC - Ls / 2), R, Vv, Out, Ls, level);
                rec.Parts.Add(topA.Id);
            }
            doc.Regenerate();
            // head on the angle, nut inside the column; on a tapered flange the head is inside, on the taper washer
            FamilyInstance ColBolt(FamilyInstance on, double t, double y, double r, double grip, double len) => BuiltUp.ColWash(c) > 0 ? Place.Bolt(doc, on, P(t, y, r), Out, Vv, d, grip, len)
                : Place.Bolt(doc, c.Column, P(-c.ColFaceTf, y, r), c.O, Vv, d, grip, len);
            foreach (var s in new[] { -1, 1 })
            {
                rec.Parts.Add(Place.Bolt(doc, seat, P(ws, c.yBot - sa.T, webC + s * g / 2), -Vv, Out, d, p.D("gS"), p.D("LS")).Id);
                if (!Tube) rec.Parts.Add(ColBolt(seat, sa.T, c.yBot - wsv, webC + s * gc / 2, p.D("gSc"), p.D("LSc")).Id);
                if (topA == null) continue;
                rec.Parts.Add(Place.Bolt(doc, topA, P(wt, c.yTop + ta.T, webC + s * g / 2), Vv, Out, d, p.D("gT"), p.D("LT")).Id);
                if (!Tube) rec.Parts.Add(ColBolt(topA, ta.T, c.yTop + wtv, webC + s * gc / 2, p.D("gTc"), p.D("LTc")).Id);
            }

            // stiffener in the plane of the beam web, inside the seat angle: snipped at the heel, chamfered at the outer corner
            FamilyInstance st = null;
            double sn = Snip(sa), wst = sa.B - sa.T - 5, hst = sa.A - sa.T - 5;
            if (stiff)
            {
                var f = new LocalFrame { O = P(sa.T, c.yBot - sa.T - hst, webC + c.tw / 2), U = Out, V = Vv, N = R };
                st = Place.Plate(doc, c.Beam, f, wst, hst, tst, P(sa.T + wst / 2, (c.yTop + c.yBot) / 2, webC + c.tw / 2), -(c.tw + tst) / 2).As(PartRole.Rib);
                rec.Parts.Add(st.Id);
                Place.Chamfer(doc, st, P(sa.T, c.yBot - sa.T, webC), Out, sn, sn);
                Place.Chamfer(doc, st, P(sa.T + wst, c.yBot - sa.T - hst, webC), -Out, wst - 15, hst - 15);
            }

            if (p.B("welds") && (Tube || stiff))
            {
                int kf = p.I("kf"); bool site = p.S("weldType") == "Site";
                var nF = -c.O;
                void W(Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double len)
                {
                    try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, len, kf, site).Id); }
                    catch (Exception ex) { Log.Write("Weld: " + ex); Flow.Warnings.Add("A weld was not created: " + ex.Message); }
                }
                if (Tube)
                {
                    // seat: both ends of the leg on the tube; top angle: along the toe of the leg on the tube
                    W(c.Column, P(0, c.yBot - sa.A, webC - Ls / 2), Vv, nF, -R, sa.A);
                    W(c.Column, P(0, c.yBot - sa.A, webC + Ls / 2), Vv, nF, R, sa.A);
                    if (topA != null) W(c.Column, P(0, c.yTop + ta.A, webC - Ls / 2), R, nF, Vv, Ls);
                }
                if (st != null)
                    foreach (var s in new[] { -1, 1 })
                    {
                        double rf = webC + s * tst / 2;
                        W(seat, P(sa.T + sn, c.yBot - sa.T, rf), Out, -Vv, R * s, wst - sn);              // under the leg on the beam
                        W(seat, P(sa.T, c.yBot - sa.T - hst, rf), Vv, Out, R * s, hst - sn);              // on the leg on the column
                    }
            }
            return seat;
        }

        public void Restore(Document doc, ConnectionRecord rec) => BeamColumnAnalysis.RestoreBeam(doc, rec);
    }

    public class SeatAnglesToFlange : SeatAngles
    {
        public SeatAnglesToFlange() : base(false) { }
        public override string Kind => "BeamColumn.SeatAngles";
        public override string Title => "Seat and top angles to column flange";
        public override string Description => "Pinned. Seat angle under the beam and a thin top angle, bolted to the beam flanges and to the column flange.";
        public override Sketch Preview => Sketch.ColumnBeam(120).Rect(110, 150, 8, 45, Sketch.Plate, true).Rect(118, 150, 47, 8, Sketch.Plate, true)
            .Rect(110, 25, 8, 45, Sketch.Plate, true).Rect(118, 62, 37, 8, Sketch.Plate, true)
            .BoltV(145, 159, 143).BoltV(138, 61, 77).BoltH(118, 101, 180).BoltH(118, 101, 40);
    }

    public class SeatAnglesToWeb : SeatAngles
    {
        public SeatAnglesToWeb() : base(true) { }
        public override string Kind => "BeamColumn.SeatAnglesWeb";
        public override string Title => "Seat and top angles to column web";
        public override string Description => "Pinned. Seat angle under the beam and a thin top angle, bolted to the beam flanges and to the column web.";
        public override Sketch Preview => Sketch.ColumnWebBeam(87).Rect(77, 150, 8, 45, Sketch.Plate, true).Rect(85, 150, 47, 8, Sketch.Plate, true)
            .Rect(77, 25, 8, 45, Sketch.Plate, true).Rect(85, 62, 37, 8, Sketch.Plate, true)
            .BoltV(112, 159, 143).BoltV(105, 61, 77).BoltH(85, 68, 180).BoltH(85, 68, 40);
    }

    /// <summary>H5: seat and top angles welded to the wall of a square/rectangular tube column.</summary>
    public class SeatAnglesToTube : SeatAngles
    {
        public SeatAnglesToTube() : base(false) { }
        protected override bool Tube => true;
        public override string Kind => "BeamColumn.SeatAnglesTube";
        public override string Title => "Seat and top angles welded to square tube";
        public override string Description => "Pinned. Seat angle and a thin top angle welded to the tube wall, bolted to the beam flanges.";
        public override Sketch Preview => Sketch.SquareTubeBeam(120).Rect(110, 150, 8, 45, Sketch.Plate, true).Rect(118, 150, 47, 8, Sketch.Plate, true)
            .Rect(110, 25, 8, 45, Sketch.Plate, true).Rect(118, 62, 37, 8, Sketch.Plate, true)
            .BoltV(145, 159, 143).BoltV(138, 61, 77).Solid(110, 150, 3, 45, Sketch.Ink).Solid(110, 25, 3, 45, Sketch.Ink);
    }
}
