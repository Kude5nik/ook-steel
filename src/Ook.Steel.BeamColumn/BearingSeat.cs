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
    /// <summary>P6: beam end bearing stiffener (опорное ребро) resting on a thick seat (столик) welded to the column flange
    /// (series 2.440-1 / ЦНИИПСК practice). The rib is welded to the beam end, its planed lower end projects below the beam
    /// and bears on the seat; erection bolts through the rib into the column flange carry no design force. Pinned.</summary>
    public class BearingSeat : IConnectionType, IDimViews
    {
        public string Kind => "BeamColumn.BearingSeat";
        public string Title => "Bearing stiffener on seat to column flange";
        public string Description => "Pinned. Beam end stiffener (planed end) bears on a thick seat welded to the column flange; erection bolts.";
        public Sketch Preview => Sketch.ColumnBeam(124)
            .Rect(114, 70, 10, 95, Sketch.Plate, true).Solid(124, 77, 3, 66, Sketch.Ink)
            .Rect(110, 165, 16, 42, Sketch.Plate, true).Weld(110, 207, 6, 6).Weld(110, 165, 6, -6)
            .BoltH(124, 101, 95, 3.5).BoltH(124, 101, 125, 3.5);
        public IList<(string, BuiltInCategory)> MemberPrompts => new List<(string, BuiltInCategory)>
        { ("Select the column", BuiltInCategory.OST_StructuralColumns), ("Select the beam", BuiltInCategory.OST_StructuralFraming) };

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            BeamColumnAnalysis.Require(c, false, 0.5, 0.5, false, Title, null);
            BuiltUp.Gate(Kind, c);
            return c;
        }

        static double Thick(double min) => BeamColumnAnalysis.Thicknesses.Where(t => t >= min - 1e-9).DefaultIfEmpty(BeamColumnAnalysis.Thicknesses.Last()).First();
        static double HalfL(BeamColumnCtx c) => U.Mm(c.Bm.Outer(-c.Right));
        static double HalfR(BeamColumnCtx c) => U.Mm(c.Bm.Outer(c.Right));

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx; var p = new ParamSet();
            int d = BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes);
            double d0 = Detailing.D0(d), nut = BeamColumnAnalysis.Dims(c, d).e / 2;
            double bf = HalfL(c) + HalfR(c);
            double tr = Thick(Math.Max(12, Math.Ceiling(c.tw * 1.5)));
            double kf = Detailing.DefaultLeg(tr, c.tw);
            double g = Math.Max(U.Ceil5(2.4 * d0), U.Ceil5(2 * (c.tw / 2 + kf + nut + 2)));
            g = Math.Max(g, U.Ceil5(2 * (U.Mm(c.Col.Tw) / 2 + c.ColR + nut + 2)));
            p["bolt"] = "M" + d; p.Set("g", g); p.Set("bt", U.Ceil5(Math.Max(c.tfTop + kf + nut + 2, 1.5 * d0) + 10)); p.Set("bp", Detailing.DefaultPitch(d));
            p["tr"] = U.F(tr); p.Set("ar", Math.Min(20, Math.Floor(1.5 * tr))); p.Set("br", Math.Round(bf));
            p["ts"] = U.F(Thick(tr + 10 + 10)); p.Set("hs", Math.Ceiling(Math.Max(150, 0.5 * c.hb) / 10) * 10); p.Set("bs", Math.Round(bf) + 40);
            p.Set("welds", true); p.Set("kf", kf); p.Set("kfs", Detailing.DefaultLeg(Thick(tr + 20), c.ColFaceTf)); p["weldType"] = "Shop";
            Evaluate(ctx, p);
            return p;
        }

        public IList<(string name, Sketch sketch)> DimViews => DimSketches.BearingSeat();

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
            return new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Bearing stiffener", "tr", "Stiffener thickness", FieldKind.Choice) { Options = th, Sym = "tr" },
                new FieldDef("Bearing stiffener", "br", "Stiffener width") { Sym = "br" },
                new FieldDef("Bearing stiffener", "ar", "Projection below the beam (planed end)") { Sym = "ar" },
                new FieldDef("Seat", "ts", "Seat thickness (projection from the column)", FieldKind.Choice) { Options = th, Sym = "ts" },
                new FieldDef("Seat", "bs", "Seat width") { Sym = "bs" },
                new FieldDef("Seat", "hs", "Seat height") { Sym = "hs" },
                new FieldDef("Erection bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(c), Sym = "d" },
                new FieldDef("Erection bolts", "g", "Gauge") { Sym = "p2" },
                new FieldDef("Erection bolts", "bt", "Top row below the beam top") { Sym = "c" },
                new FieldDef("Erection bolts", "bp", "Second row below the first (0 = one row)") { Sym = "p1" },
                new FieldDef("Erection bolts", "info_boltL", "Bolt length", FieldKind.Info),
                new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool),
                new FieldDef("Welds", "kf", "Weld leg, stiffener to beam") { Sym = "kf" },
                new FieldDef("Welds", "kfs", "Weld leg, seat to column") { Sym = "kfs" },
                new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } },
            };
        }

        List<double> Rows(BeamColumnCtx c, ParamSet p)
        {
            var r = new List<double> { c.yTop - p.D("bt") };
            if (p.D("bp") > 0) r.Add(r[0] - p.D("bp"));
            return r;
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = (BeamColumnCtx)ctx; var L = new List<Check>();
            int d = BeamColumnAnalysis.BoltD(p); double d0 = Detailing.D0(d), nut = BeamColumnAnalysis.Dims(c, d).e / 2;
            double tr = p.D("tr"), ar = p.D("ar"), br = p.D("br"), ts = p.D("ts"), bs = p.D("bs"), hs = p.D("hs"), g = p.D("g"), kf = p.D("kf"), kfs = p.D("kfs");
            bool welds = p.B("welds");
            double bf = HalfL(c) + HalfR(c);
            double grip = tr + c.ColFaceTf, boltL = BeamColumnAnalysis.BoltLength(c, d, grip);
            var rows = Rows(c, p);
            p["info_members"] = $"{BeamColumnAnalysis.Members(c)}\nbeam h={U.F(c.hb)}, b={U.F(bf)}, tw={U.F(c.tw)}";
            p["info_boltL"] = U.F(boltL);
            p.Set("grip", Math.Round(grip, 2)); p.Set("boltL", boltL);

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            // bearing stiffener (DBN В.2.6-198 / SP 16: projection of the planed end ≤ 1.5 t)
            L.Add(Check.Rule(ar <= 1.5 * tr + 1e-6, Severity.Warning, $"Stiffener projection below the beam {U.F(ar)} ≤ 1.5·t = {U.F(1.5 * tr)} (longer: check the end for buckling, DBN V.2.6-198)"));
            L.Add(Check.Rule(ar >= 10 - 1e-6, Severity.Warning, $"Stiffener projection below the beam {U.F(ar)} ≥ 10 (bearing clear of the bottom flange)"));
            L.Add(Check.Rule(br >= bf - 1e-6, Severity.Warning, $"Stiffener width {U.F(br)} ≥ beam flange width {U.F(bf)}"));
            L.Add(Check.Rule(tr >= c.tw - 1e-6, Severity.Warning, $"Stiffener t = {U.F(tr)} ≥ beam web tw = {U.F(c.tw)}"));
            L.Add(new Check(Severity.Info, "Bearing end of the stiffener planed; bearing stress, stiffener buckling and the seat welds by calculation"));
            // seat
            L.Add(Check.Rule(ts >= tr + 10 - 1e-6, ts < tr ? Severity.Error : Severity.Warning, $"Seat projects beyond the stiffener: t seat {U.F(ts)} ≥ t stiffener + 10 = {U.F(tr + 10)}"));
            L.Add(Check.Rule(bs >= br + 20 - 1e-6, Severity.Warning, $"Seat width {U.F(bs)} ≥ stiffener width + 20 = {U.F(br + 20)}"));
            L.Add(Check.Rule(hs >= 100, Severity.Warning, $"Seat height {U.F(hs)} ≥ 100 (weld length)"));
            double webC = BeamColumnAnalysis.WebCenterRight(c), sgn = c.Right.DotProduct(c.ColA), pc = c.BeamLineOnColA + sgn * webC;
            BeamColumnAnalysis.OnColumnFace(L, c, false, welds ? "Seat + welds" : "Seat", pc - bs / 2 - (welds ? kfs : 0), pc + bs / 2 + (welds ? kfs : 0));
            BeamColumnAnalysis.OnColumnFace(L, c, false, "Stiffener", pc - br / 2, pc + br / 2, true);
            // erection bolts
            Detailing.Pitch(L, "Gauge", g, d, true, Math.Min(tr, c.ColFaceTf));
            Detailing.EdgeMin(L, "Stiffener side edge", (br - g) / 2, d);
            double kfl = welds ? kf : 0;
            L.Add(Check.Rule(p.D("bt") - c.tfTop - kfl >= nut + 2, Severity.Warning, $"Top bolts clear the top flange{(welds ? " weld" : "")}: {U.F(p.D("bt") - c.tfTop - kfl)} ≥ {U.F(nut + 2)}"));
            L.Add(Check.Rule(rows.Last() > c.yBot + c.tfBot + kfl + nut + 2, Severity.Error, "Erection bolts above the bottom flange"));
            if (rows.Count > 1) Detailing.Pitch(L, "Row pitch", p.D("bp"), d, false, Math.Min(tr, c.ColFaceTf));
            L.Add(Check.Rule(g / 2 - c.tw / 2 - kfl >= nut + 2, Severity.Warning, $"Nuts clear the beam web{(welds ? " weld" : "")}: {U.F(g / 2 - c.tw / 2 - kfl)} ≥ {U.F(nut + 2)}"));
            double wc = U.Mm(c.Col.WebCenter);
            Detailing.ClearOfRoot(L, "Column web", Math.Min(Math.Abs(pc - g / 2 - wc), Math.Abs(pc + g / 2 - wc)) - U.Mm(c.Col.Tw) / 2 - c.ColR, d, nut);
            L.Add(new Check(Severity.Info, "Erection bolts (normal accuracy) only fix the beam; they carry no design reaction"));
            if (welds)
            {
                Detailing.FilletWeld(L, "Stiffener to beam web weld", kf, tr, c.tw, c.hb - c.tfTop - c.tfBot - 2 * c.r);
                Detailing.FilletWeld(L, "Seat to column weld", kfs, ts, c.ColFaceTf, hs);
            }
            return L;
        }

        public void Prepare(Document doc, ParamSet p) => FamilyService.PrepareStandard(doc, p.B("welds"));

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var c = (BeamColumnCtx)ctx;
            Evaluate(c, p);
            int d = BeamColumnAnalysis.BoltD(p);
            double tr = p.D("tr"), ar = p.D("ar"), br = p.D("br"), ts = p.D("ts"), bs = p.D("bs"), hs = p.D("hs"), g = p.D("g");
            bool welds = p.B("welds"), site = p.S("weldType") == "Site";
            int kf = p.I("kf"), kfs = p.I("kfs");

            BeamColumnAnalysis.TrimBeam(doc, c, tr, rec);      // beam end bears on the stiffener

            var N = -c.O; var Uv = c.Right; var Up = c.V;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            // bearing stiffener: on the column face, from the beam top down to ar below the beam
            double yR0 = c.yBot - ar, hR = c.yTop - yR0;
            var fr = new LocalFrame { O = c.Pc + Up * U.Ft(yR0) + Uv * U.Ft(webC - br / 2), U = Uv, V = Up, N = N };
            var rib = Place.Plate(doc, c.Column, fr, br, hR, tr, fr.P(br / 2, hR / 2, 0)).As(PartRole.End);
            rec.Parts.Add(rib.Id);
            // seat: below the stiffener, thickness from the column face
            var notes = new List<string>();
            ShearSeat.Build(doc, c, fr.P(br / 2, 0, 0), Uv, Up, N, bs, hs, ts, welds, kfs, site, rec, notes);

            foreach (var y in Rows(c, p))
                foreach (var s in new[] { -1, 1 })
                    rec.Parts.Add(Place.Bolt(doc, rib, fr.P(br / 2 + s * g / 2, y - yR0, tr), N, Up, d, p.D("grip"), p.D("boltL")).Id);

            if (welds)
            {
                void W(Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double len, int leg)
                {
                    if (len < 10) return;
                    try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, len, leg, site).Id); }
                    catch (Exception ex) { Log.Write("Weld: " + ex.Message); notes.Add(ex.Message); }
                }
                double wL = br / 2 - c.tw / 2, wR = br / 2 + c.tw / 2;
                double w0 = c.yBot + c.tfBot + c.r - yR0, w1 = c.yTop - c.tfTop - c.r - yR0;
                // stiffener to beam web, both sides; to the top flange (outer face) and the bottom flange (underside)
                W(rib, fr.P(wL, w0, tr), Up, N, -Uv, w1 - w0, kf);
                W(rib, fr.P(wR, w0, tr), Up, N, Uv, w1 - w0, kf);
                double uL = br / 2 - HalfL(c), uR = br / 2 + HalfR(c);
                W(rib, fr.P(uL, ar, tr), Uv, N, -Up, uR - uL, kf);
            }
            if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
            return rib;
        }

        public void Restore(Document doc, ConnectionRecord rec) => BeamColumnAnalysis.RestoreBeam(doc, rec);
    }

    /// <summary>Thick plate welded to the column face that carries a planed plate end from below (P6; tick in R1, R2, R5).</summary>
    static class ShearSeat
    {
        /// <summary>top: middle of the bearing face on the column. Welded on both sides and below; the top is the bearing face.</summary>
        public static FamilyInstance Build(Document doc, BeamColumnCtx c, XYZ top, XYZ across, XYZ up, XYZ n, double bs, double hs, double ts, bool welds, int kf, bool site, ConnectionRecord rec, List<string> notes)
        {
            var f = new LocalFrame { O = top - up * U.Ft(hs) - across * U.Ft(bs / 2), U = across, V = up, N = n };
            var seat = Place.Plate(doc, c.Column, f, bs, hs, ts, f.P(bs / 2, hs / 2, 0));
            rec.Parts.Add(seat.Id);
            doc.Regenerate();
            if (!welds) return seat;
            foreach (var (start, dir, side, len) in new[] { (f.P(0, 0, 0), up, -across, hs), (f.P(bs, 0, 0), up, across, hs), (f.P(0, 0, 0), across, -up, bs) })
                try { rec.Parts.Add(Place.Weld(doc, seat, start, dir, side, n, len, kf, site).Id); }
                catch (Exception ex) { Log.Write("Seat weld: " + ex.Message); notes.Add(ex.Message); }
            return seat;
        }
    }
}
