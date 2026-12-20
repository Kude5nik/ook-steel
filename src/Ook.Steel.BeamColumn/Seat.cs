using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;
using Sketch = Ook.Steel.Core.UI.Sketch;

namespace Ook.Steel.BeamColumn
{
    /// <summary>P3: seated connection (опорный столик), pinned. Seat plate welded to the column with a stiffener under it
    /// in the plane of the beam web, 2 bolts through the beam bottom flange and the seat, a top restraint plate welded to the
    /// column and bolted to the top flange. All plates are rectangular (Pavel's plate family).</summary>
    public abstract class Seat : IConnectionType
    {
        protected readonly bool Web;
        protected Seat(bool web) { Web = web; }
        public abstract string Kind { get; }
        public abstract string Title { get; }
        public abstract string Description { get; }
        public abstract Sketch Preview { get; }
        public IList<(string, BuiltInCategory)> MemberPrompts => new List<(string, BuiltInCategory)>
        { ("Select the column", BuiltInCategory.OST_StructuralColumns), ("Select the beam", BuiltInCategory.OST_StructuralFraming) };

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            if (Web && c.ToFlange) throw new OokException("The beam frames into the column flange: use 'Seat to column flange'.");
            if (!Web && !c.ToFlange) throw new OokException("The beam frames into the column web: use 'Seat to column web'.");
            return c;
        }

        static double Bf(BeamColumnCtx c) => 2 * Math.Min(U.Mm(c.Bm.Outer(c.Right)), U.Mm(c.Bm.Outer(-c.Right)));

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx; var p = new ParamSet();
            int d = BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes);
            double d0 = d + BeamColumnAnalysis.HoleClearance(d);
            var dims = BeamColumnAnalysis.Dims(c, d);
            double e = U.Ceil5(2 * d0), gap = 10;
            double g = Math.Max(U.Ceil5(2 * (c.tw / 2 + c.r + dims.e / 2 + 2)), U.Ceil5(2.4 * d0));
            double a = Math.Max(100, gap + e + e);
            p["bolt"] = "M" + d; p.Set("g", g); p.Set("eb", e); p.Set("gap", gap);
            p["ts"] = "20"; p.Set("a", a); p.Set("bs", Math.Round(Bf(c)));
            p["tst"] = "12"; p.Set("hs", U.Ceil5(1.2 * a));
            p.Set("top", true); p["tt"] = "8"; p.Set("et", e);
            p.Set("welds", true); p.Set("kf", Math.Max(5, Math.Ceiling(0.8 * Math.Min(12, Math.Min(8, c.ColFaceTf)) - 1e-9))); p["weldType"] = "Shop";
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
                new FieldDef("Bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(c) },
                new FieldDef("Bolts", "g", "Gauge across the beam flange"),
                new FieldDef("Bolts", "eb", "Bolt to beam end"),
                new FieldDef("Bolts", "info_boltL", "Bolt length (seat / top)", FieldKind.Info),
                new FieldDef("Seat", "gap", "Gap beam end to column"),
                new FieldDef("Seat", "ts", "Seat thickness", FieldKind.Choice) { Options = th },
                new FieldDef("Seat", "a", "Seat projection from the column"),
                new FieldDef("Seat", "bs", "Seat width"),
                new FieldDef("Seat", "tst", "Stiffener thickness", FieldKind.Choice) { Options = th },
                new FieldDef("Seat", "hs", "Stiffener height"),
                new FieldDef("Top restraint", "top", "Top plate on the top flange", FieldKind.Bool),
                new FieldDef("Top restraint", "tt", "Top plate thickness", FieldKind.Choice) { Options = th },
                new FieldDef("Top restraint", "et", "Top plate end distance past the bolts"),
                new FieldDef("Top restraint", "info_plates", "Plates", FieldKind.Info),
                new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool),
                new FieldDef("Welds", "kf", "Weld leg"),
                new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } },
            };
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = (BeamColumnCtx)ctx; var L = new List<Check>();
            int d = BeamColumnAnalysis.BoltD(p); double d0 = d + BeamColumnAnalysis.HoleClearance(d);
            double g = p.D("g"), eb = p.D("eb"), gap = p.D("gap"), ts = p.D("ts"), a = p.D("a"), bs = p.D("bs"),
                   tst = p.D("tst"), hs = p.D("hs"), tt = p.D("tt"), et = p.D("et"), kf = p.D("kf");
            bool top = p.B("top"), welds = p.B("welds");
            var dims = BeamColumnAnalysis.Dims(c, d);
            double nut = dims.e / 2, pitch = BeamColumnAnalysis.Pitch(d);
            double gripS = ts + c.tfBot, gripT = tt + c.tfTop;
            double LS = BeamColumnAnalysis.NominalBoltLength(gripS + dims.h + dims.m + 2 * pitch);
            double LT = BeamColumnAnalysis.NominalBoltLength(gripT + dims.h + dims.m + 2 * pitch);
            double at = gap + eb + et, bt = bs;
            double bf = Bf(c);
            p["info_members"] = $"{Ids.Value(c.Column.Id)} / {Ids.Value(c.Beam.Id)}\nbeam h={U.F(c.hb)}, b={U.F(bf)}, tw={U.F(c.tw)}";
            p["info_boltL"] = $"{U.F(LS)} (grip {U.F(gripS)})" + (top ? $" / {U.F(LT)} (grip {U.F(gripT)})" : "");
            p["info_plates"] = $"seat {U.F(ts)}×{U.F(a)}×{U.F(bs)}, stiffener {U.F(tst)}×{U.F(hs)}×{U.F(a)}" + (top ? $", top {U.F(tt)}×{U.F(at)}×{U.F(bt)}" : "");
            p.Set("gripS", Math.Round(gripS, 2)); p.Set("gripT", Math.Round(gripT, 2)); p.Set("LS", LS); p.Set("LT", LT); p.Set("at", at); p.Set("bt", bt);

            if (!c.BoltSizes.Contains(d) && c.BoltSizes.Count > 0) L.Add(new Check(Severity.Error, $"Bolt family has no M{d}."));
            L.Add(Check.Rule(g >= 2.4 * d0, Severity.Error, $"Gauge p2 = {U.F(g)} ≥ 2.4·d0 = {U.F(2.4 * d0)} (EN 1993-1-8 Tab. 3.3)"));
            double eFl = (bf - g) / 2;
            L.Add(Check.Rule(eFl >= 1.2 * d0 - 1e-6, Severity.Error, $"Bolt to beam flange edge {U.F(eFl)} ≥ 1.2·d0 = {U.F(1.2 * d0)}"));
            double holeFree = g / 2 - c.tw / 2 - c.r;
            L.Add(Check.Rule(holeFree >= d0 / 2 - 1e-6, Severity.Error, $"Holes clear the beam web root radius: {U.F(holeFree)} ≥ d0/2 = {U.F(d0 / 2)}"));
            L.Add(Check.Rule(holeFree >= nut - 1e-6, Severity.Warning, $"Bolt heads inside the beam clear the root radius: {U.F(holeFree)} ≥ {U.F(nut)}"));
            L.Add(Check.Rule(eb >= 1.2 * d0, Severity.Error, $"Bolt to beam end {U.F(eb)} ≥ 1.2·d0 = {U.F(1.2 * d0)}"));
            double eSeat = a - gap - eb;
            L.Add(Check.Rule(eSeat >= 1.2 * d0, Severity.Error, $"Bolt to seat edge {U.F(eSeat)} ≥ 1.2·d0 = {U.F(1.2 * d0)}"));
            L.Add(Check.Rule(a - gap >= 60, Severity.Warning, $"Bearing length of the beam on the seat {U.F(a - gap)} ≥ 60"));
            L.Add(Check.Rule(bs <= bf + 2 * kf + 1e-6, Severity.Warning, $"Seat width {U.F(bs)} ≤ beam flange {U.F(bf)} + 2·kf"));
            L.Add(Check.Rule(bs >= g + 2 * 1.2 * d0 - 1e-6, Severity.Error, $"Seat width {U.F(bs)} ≥ gauge + 2·1.2·d0 = {U.F(g + 2.4 * d0)}"));
            L.Add(Check.Rule(hs >= a - 1e-6, Severity.Warning, $"Stiffener height {U.F(hs)} ≥ seat projection {U.F(a)} (1.0…1.5×)"));
            L.Add(Check.Rule(tst >= 0.8 * ts - 1e-6 || tst >= 10, Severity.Warning, $"Stiffener thickness {U.F(tst)} ≥ 10"));
            double nutStiff = g / 2 - tst / 2 - (welds ? kf : 0);
            L.Add(Check.Rule(nutStiff >= nut + 2, Severity.Warning, $"Seat nuts clear the stiffener{(welds ? " welds" : "")}: {U.F(nutStiff)} ≥ {U.F(nut + 2)}"));
            if (top)
            {
                L.Add(Check.Rule(et >= 1.2 * d0, Severity.Error, $"Top plate end distance {U.F(et)} ≥ 1.2·d0 = {U.F(1.2 * d0)}"));
                L.Add(new Check(Severity.Info, "The top plate only restrains the beam laterally/torsionally; its bolts are in slotted holes in practice (not modelled)"));
            }

            // seat on the column
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            double sgn = c.Right.DotProduct(c.ColA);
            double pc = c.BeamLineOnColA + sgn * webC;
            double m = welds ? kf : 0;
            double room = Math.Min(pc - bs / 2 - m - c.ColAMin, c.ColAMax - (pc + bs / 2 + m));
            L.Add(Check.Rule(room >= -1e-6, Severity.Error, Web
                ? $"Seat{(m > 0 ? " + welds" : "")} on the flat part of the column web: free {U.F(room)} ≥ 0"
                : $"Seat{(m > 0 ? " + welds" : "")} within the column flange width: free edge {U.F(room)} ≥ 0"));
            if (Web)
            {
                double clr = BeamColumnAnalysis.BeamFlangeClearance(c);
                L.Add(Check.Rule(clr >= 0, Severity.Error, $"Beam fits between the column flanges: clearance {U.F(clr)} ≥ 0 (otherwise the beam flanges must be coped)"));
                if (clr >= 0) L.Add(Check.Rule(clr >= 5, Severity.Warning, $"Beam flange to column flange clearance {U.F(clr)} ≥ 5 (erection)"));
                double r = c.ColR;
                bool fillet = clr >= 0 && gap < r && clr < r && (r - gap) * (r - gap) + (r - clr) * (r - clr) > r * r;
                L.Add(Check.Rule(!fillet, Severity.Error, $"Beam flange corner clears the column root radius r = {U.F(r)}"));
            }

            if (welds)
            {
                double aw = 0.7 * kf;
                L.Add(Check.Rule(kf >= WeldFamily.MinLeg && kf <= WeldFamily.MaxLeg && Math.Abs(kf - Math.Round(kf)) < 1e-9, Severity.Error, $"Weld leg is a whole number {WeldFamily.MinLeg}…{WeldFamily.MaxLeg} mm"));
                L.Add(Check.Rule(aw >= 3 - 1e-9, Severity.Error, $"Weld throat a = 0.7·kf = {U.F(aw)} ≥ 3 mm (EN 1993-1-8 4.5.2)"));
                double tmin = Math.Min(Math.Min(ts, tst), c.ColFaceTf); if (top) tmin = Math.Min(tmin, tt);
                L.Add(Check.Rule(kf <= 1.2 * tmin + 1e-9, Severity.Error, $"kf = {U.F(kf)} ≤ 1.2·t min = {U.F(1.2 * tmin)} (DBN V.2.6-198)"));
                L.Add(Check.Rule(kf < gap, Severity.Warning, $"Weld leg {U.F(kf)} < gap {U.F(gap)} (top plate weld must not hit the beam end)"));
                double seg = (bs - tst) / 2 - kf;
                L.Add(Check.Rule(seg >= Math.Max(30, 6 * aw), Severity.Error, $"Seat weld each side of the stiffener {U.F(seg)} ≥ max(30; 6a) = {U.F(Math.Max(30, 6 * aw))}"));
                L.Add(new Check(Severity.Info, "Minimum leg by DBN table (thicker element) is not checked yet"));
            }
            return L;
        }

        public void Prepare(Document doc, ParamSet p)
        {
            if (p.B("welds")) WeldFamily.Ensure(doc);
            using (var t = new Transaction(doc, "Load Ook families"))
            {
                t.Start(); FamilyService.EnsurePlate(doc); FamilyService.EnsureBolts(doc); t.Commit();
            }
        }

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var c = (BeamColumnCtx)ctx;
            Evaluate(c, p);
            int d = BeamColumnAnalysis.BoltD(p);
            double g = p.D("g"), eb = p.D("eb"), gap = p.D("gap"), ts = p.D("ts"), a = p.D("a"), bs = p.D("bs"),
                   tst = p.D("tst"), hs = p.D("hs"), tt = p.D("tt"), at = p.D("at"), bt = p.D("bt");
            BeamColumnAnalysis.TrimBeam(doc, c, gap, rec);

            var R = c.Right; var Vv = c.V; var Out = -c.O;          // Out: from the column face along the beam
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            XYZ P(double x, double y, double r) => c.Pc + Out * U.Ft(x) + Vv * U.Ft(y) + R * U.Ft(r); // x from column face, y from beam line, r along Right

            // seat: hosted on the underside of the beam bottom flange, thickness downwards
            var fs = new LocalFrame { O = P(0, c.yBot, webC - bs / 2), U = Out, V = R, N = -Vv };
            var seat = Place.Plate(doc, c.Beam, fs, a, bs, ts, P(gap + (a - gap) / 2, c.yBot, webC), 0);
            rec.Parts.Add(seat.Id);
            // stiffener under the seat, centred on the web plane: hosted on the web face (+Right side), shifted back by tw/2 + tst/2
            double ySt = c.yBot - ts - hs;
            var fst = new LocalFrame { O = P(0, ySt, webC + c.tw / 2), U = Out, V = Vv, N = R };
            var stiff = Place.Plate(doc, c.Beam, fst, a, hs, tst, P(gap + (a - gap) / 2, (c.yTop + c.yBot) / 2, webC + c.tw / 2), -(c.tw + tst) / 2);
            rec.Parts.Add(stiff.Id);
            doc.Regenerate();

            foreach (var s in new[] { -1, 1 })
                rec.Parts.Add(Place.Bolt(doc, seat, P(gap + eb, c.yBot - ts, webC + s * g / 2), -Vv, Out, d, p.D("gripS"), p.D("LS")).Id);

            FamilyInstance topPl = null;
            if (p.B("top"))
            {
                var ft = new LocalFrame { O = P(0, c.yTop, webC - bt / 2), U = Out, V = R, N = Vv };
                topPl = Place.Plate(doc, c.Beam, ft, at, bt, tt, P(gap + (at - gap) / 2, c.yTop, webC), 0);
                rec.Parts.Add(topPl.Id);
                doc.Regenerate();
                foreach (var s in new[] { -1, 1 })
                    rec.Parts.Add(Place.Bolt(doc, topPl, P(gap + eb, c.yTop + tt, webC + s * g / 2), Vv, Out, d, p.D("gripT"), p.D("LT")).Id);
            }

            if (p.B("welds"))
            {
                int kf = p.I("kf"); bool site = p.S("weldType") == "Site";
                var nF = -c.O;
                void W(Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double len)
                {
                    try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, len, kf, site).Id); }
                    catch (Exception ex) { Log.Write("Weld: " + ex); Flow.Warnings.Add("A weld was not created: " + ex.Message); }
                }
                double seg = (bs - tst) / 2 - kf;
                // seat to column, under the seat, both sides of the stiffener (stops kf short of the stiffener welds)
                W(c.Column, P(0, c.yBot - ts, webC - bs / 2), R, nF, -Vv, seg);
                W(c.Column, P(0, c.yBot - ts, webC + tst / 2 + kf), R, nF, -Vv, seg);
                // stiffener to column, both sides
                W(c.Column, P(0, ySt, webC - tst / 2), Vv, nF, -R, hs);
                W(c.Column, P(0, ySt, webC + tst / 2), Vv, nF, R, hs);
                // stiffener to seat underside, both sides (start kf from the column)
                W(seat, P(kf, c.yBot - ts, webC - tst / 2), Out, -Vv, -R, a - kf);
                W(seat, P(kf, c.yBot - ts, webC + tst / 2), Out, -Vv, R, a - kf);
                // top plate to column, on top
                if (topPl != null) W(c.Column, P(0, c.yTop + tt, webC - bt / 2), R, nF, Vv, bt);
            }
            return seat;
        }

        public void Restore(Document doc, ConnectionRecord rec) => BeamColumnAnalysis.RestoreBeam(doc, rec);
    }

    public class SeatToFlange : Seat
    {
        public SeatToFlange() : base(false) { }
        public override string Kind => "BeamColumn.Seat";
        public override string Title => "Seat to column flange";
        public override string Description => "Pinned. Stiffened seat welded to the column flange, beam bolted to it; top restraint plate.";
        public override Sketch Preview => Sketch.ColumnBeam(120).Rect(110, 150, 45, 9, Sketch.Plate, true).Rect(110, 159, 30, 40, Sketch.Plate, true)
            .Rect(110, 62, 30, 8, Sketch.Plate, true).Line(140, 139, 140, 165, Sketch.Bolt, 3).Line(128, 52, 128, 82, Sketch.Bolt, 3);
    }

    public class SeatToWeb : Seat
    {
        public SeatToWeb() : base(true) { }
        public override string Kind => "BeamColumn.SeatWeb";
        public override string Title => "Seat to column web";
        public override string Description => "Pinned. Stiffened seat welded to the column web between the flanges, beam bolted to it; top restraint plate.";
        public override Sketch Preview => Sketch.ColumnWebBeam(87).Rect(77, 150, 45, 9, Sketch.Plate, true).Rect(77, 159, 30, 40, Sketch.Plate, true)
            .Rect(77, 62, 30, 8, Sketch.Plate, true).Line(107, 139, 107, 165, Sketch.Bolt, 3).Line(95, 52, 95, 82, Sketch.Bolt, 3);
    }
}
