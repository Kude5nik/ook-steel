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
    /// <summary>Ж4: bolted flange plates (rigid). A plate on top of the top flange and one under the bottom flange, welded to the
    /// column flange and bolted to the beam flanges (2 bolt lines × n rows); beam web on a fin plate (P1 code); column stiffeners (Ж1 code).</summary>
    public class FlangePlates : IConnectionType
    {
        readonly FinPlateToFlange _fin = new FinPlateToFlange();
        public string Kind => "BeamColumn.FlangePlates";
        public string Title => "Flange plates to column flange";
        public string Description => "Rigid. Plates on the beam flanges welded to the column flange and bolted to the beam; web on a fin plate; column stiffeners.";
        public Sketch Preview => Sketch.ColumnBeam(118)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Rect(110, 61, 95, 9, Sketch.Plate, true).Rect(110, 150, 95, 9, Sketch.Plate, true)
            .Line(160, 56, 160, 82, Sketch.Bolt, 3).Line(190, 56, 190, 82, Sketch.Bolt, 3).Line(160, 138, 160, 164, Sketch.Bolt, 3).Line(190, 138, 190, 164, Sketch.Bolt, 3)
            .Rect(110, 92, 45, 36, Sketch.Plate, true).Dot(142, 102, 4, Sketch.Bolt).Dot(142, 118, 4, Sketch.Bolt);
        public IList<(string, BuiltInCategory)> MemberPrompts => _fin.MemberPrompts;

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            BeamColumnAnalysis.Require(c, false, 0.5, 0.5, false, Title, Title);
            return c;
        }

        static double Thick(double min) => BeamColumnAnalysis.Thicknesses.Where(t => t >= min - 1e-9).DefaultIfEmpty(BeamColumnAnalysis.Thicknesses.Last()).First();
        static double Bf(BeamColumnCtx c) => 2 * Math.Min(U.Mm(c.Bm.Outer(c.Right)), U.Mm(c.Bm.Outer(-c.Right)));

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var p = _fin.Defaults(doc, ctx); // web fin plate: P1 defaults (bolt, rows, p1, e1, eb, e2, gap, tp, top, side, welds, kf, weldType)
            int d = Math.Max(20, BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes));
            if (c.BoltSizes.Count > 0 && !c.BoltSizes.Contains(d)) d = c.BoltSizes.OrderBy(x => Math.Abs(x - d)).First();
            double d0 = Detailing.D0(d), nut = BeamColumnAnalysis.Dims(c, d).e / 2, bf = Bf(c);
            double g = Math.Max(U.Ceil5(2.4 * d0), U.Ceil5(2 * (c.tw / 2 + c.r + nut + 2)));
            double tf = Math.Max(c.tfTop, c.tfBot);
            p["fbolt"] = "M" + d; p.Set("fg", g); p.Set("frows", c.hb >= 300 ? 3 : 2);
            p.Set("fp", Detailing.DefaultPitch(d)); p.Set("feb", Detailing.DefaultEdge(d)); p.Set("fe1", Detailing.DefaultEdge(d));
            p["ft"] = U.F(Thick(tf + 2)); p.Set("fB", bf);
            p.Set("kfp", Detailing.DefaultLeg(Math.Min(Thick(tf + 2), c.ColFaceTf)));
            p.Set("stiff", true); p["tst"] = U.F(Thick(tf));
            Evaluate(ctx, p);
            return p;
        }

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
            var L = new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Flange plates", "ft", "Plate thickness", FieldKind.Choice) { Options = th },
                new FieldDef("Flange plates", "fB", "Plate width"),
                new FieldDef("Flange plates", "fbolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(c) },
                new FieldDef("Flange plates", "frows", "Bolt rows (2 bolts each)", FieldKind.Number, ""),
                new FieldDef("Flange plates", "fg", "Gauge across the flange"),
                new FieldDef("Flange plates", "fp", "Pitch along the beam"),
                new FieldDef("Flange plates", "feb", "First row to beam end"),
                new FieldDef("Flange plates", "fe1", "Last row to plate end"),
                new FieldDef("Flange plates", "info_fplate", "Plate t × length × width, bolts", FieldKind.Info),
                new FieldDef("Flange plates", "kfp", "Weld leg, plate to column"),
            };
            var keep = new HashSet<string> { "bolt", "rows", "p1", "e1", "eb", "e2", "info_boltL", "tp", "top", "side", "gap", "info_plate", "kf" };
            foreach (var f in _fin.Fields(doc, ctx).Where(f => keep.Contains(f.Key))) { if (f.Key != "gap") f.Group = "Web fin plate"; L.Add(f); }
            L.Add(new FieldDef("Column", "stiff", "Column stiffeners opposite the beam flanges", FieldKind.Bool));
            L.Add(new FieldDef("Column", "tst", "Stiffener thickness", FieldKind.Choice) { Options = th });
            L.Add(new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool));
            L.Add(new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } });
            return L;
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = (BeamColumnCtx)ctx;
            var L = _fin.Evaluate(ctx, p).Select(k => new Check(k.Level, "Web fin plate: " + k.Text)).ToList();
            int d = int.TryParse(p.S("fbolt", "M20").TrimStart('M', 'М'), out var dd) ? dd : 20;
            double d0 = Detailing.D0(d), nut = BeamColumnAnalysis.Dims(c, d).e / 2;
            int n = p.I("frows"); double g = p.D("fg"), fp = p.D("fp"), feb = p.D("feb"), fe1 = p.D("fe1"), ft = p.D("ft"), fB = p.D("fB"), gap = p.D("gap"), kfp = p.D("kfp");
            double Lp = gap + feb + (n - 1) * fp + fe1, bf = Bf(c), tf = Math.Min(c.tfTop, c.tfBot);
            double grip = ft + tf, boltL = BeamColumnAnalysis.BoltLength(c, d, grip);
            p.Set("fL", Lp); p.Set("fgrip", Math.Round(grip, 2)); p.Set("fboltL", boltL);
            p["info_fplate"] = $"{U.F(ft)} × {U.F(Lp)} × {U.F(fB)}, 2 × {4 * n} M{d} L={U.F(boltL)} (grip {U.F(grip)})";

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            L.Add(Check.Rule(n >= 2, Severity.Error, $"At least 2 bolt rows on each flange (now {n})"));
            Detailing.EdgeMin(L, "First row to beam end", feb, d); Detailing.EdgeMax(L, "First row to beam end", feb, tf);
            Detailing.EdgeMin(L, "Last row to plate end", fe1, d); Detailing.EdgeMax(L, "Last row to plate end", fe1, ft);
            Detailing.EdgeMin(L, "Flange plate side edge", (fB - g) / 2, d);
            Detailing.EdgeMin(L, "Beam flange side edge", (bf - g) / 2, d);
            Detailing.Pitch(L, "Gauge across the flange", g, d, true, Math.Min(ft, tf));
            if (n >= 2) Detailing.Pitch(L, "Pitch along the beam", fp, d, false, Math.Min(ft, tf));
            Detailing.ClearOfRoot(L, "Beam web", g / 2 - c.tw / 2 - c.r, d, nut);
            L.Add(Check.Rule(fB <= bf + 1e-6, Severity.Warning, $"Flange plate width {U.F(fB)} ≤ beam flange width {U.F(bf)}"));
            L.Add(Check.Rule(ft >= tf - 1e-6, Severity.Warning, $"Flange plate t = {U.F(ft)} ≥ beam flange t = {U.F(tf)}"));
            double webC = BeamColumnAnalysis.WebCenterRight(c), sgn = c.Right.DotProduct(c.ColA), pc = c.BeamLineOnColA + sgn * webC;
            double m = p.B("welds") ? kfp : 0;
            BeamColumnAnalysis.OnColumnFace(L, c, false, m > 0 ? "Flange plates + welds" : "Flange plates", pc - fB / 2 - m, pc + fB / 2 + m);
            // flange bolt heads inside the beam vs the web fin plate (fin plate top below the flange root)
            double headIn = g / 2 - c.tw / 2 - p.D("tp") - nut;
            double headK = FamilyService.Iso.TryGetValue(d, out var iso) ? iso.k : 0.7 * d;
            double finTopFree = p.D("top") - c.tfTop - headK - 1;
            L.Add(Check.Rule(headIn >= 2 || finTopFree >= 0, Severity.Error, "Flange bolts clear the web fin plate"));
            if (p.B("welds"))
            {
                Detailing.FilletWeld(L, "Flange plate to column weld", kfp, Math.Min(ft, c.ColFaceTf), fB);
                if (kfp >= gap) L.Add(new Check(Severity.Info, $"Weld under the flange plates not modelled (leg {U.F(kfp)} ≥ gap {U.F(gap)})"));
                L.Add(new Check(Severity.Info, "Flange plates are usually full penetration butt welded to the column; modelled as fillet welds, confirm by calculation"));
            }
            if (p.B("stiff"))
                L.Add(Check.Rule(p.D("tst") >= Math.Max(c.tfTop, c.tfBot) - 1e-6, Severity.Warning, $"Stiffener t = {p.S("tst")} ≥ beam flange t = {U.F(Math.Max(c.tfTop, c.tfBot))}"));
            else L.Add(new Check(Severity.Warning, "No column stiffeners: check the column web and flange by calculation (EN 1993-1-8 6.2.6)"));
            return L;
        }

        public void Prepare(Document doc, ParamSet p) => FamilyService.PrepareStandard(doc, p.B("welds"));

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var c = (BeamColumnCtx)ctx;
            Evaluate(ctx, p);
            var main = _fin.Build(doc, ctx, p, rec);   // trims the beam to 'gap'
            int d = int.TryParse(p.S("fbolt", "M20").TrimStart('M', 'М'), out var dd) ? dd : 20;
            int n = p.I("frows"); double g = p.D("fg"), fp = p.D("fp"), feb = p.D("feb"), ft = p.D("ft"), fB = p.D("fB"), gap = p.D("gap"), Lp = p.D("fL");
            bool welds = p.B("welds"), site = p.S("weldType") == "Site"; int kfp = p.I("kfp");
            var Out = -c.O; var R = c.Right; var Up = c.V;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            var notes = new List<string>();
            foreach (var (y, nrm) in new[] { (c.yTop, Up), (c.yBot, -Up) })
            {
                // plate on the outer face of the flange: x along the beam from the column face, across from its side edge
                var o = c.Pc + Up * U.Ft(y) + R * U.Ft(webC - fB / 2);
                var f = new LocalFrame { O = o, U = Out, V = R, N = nrm };
                var plate = Place.Plate(doc, c.Beam, f, Lp, fB, ft, f.P(gap + feb, fB / 2, 0));
                rec.Parts.Add(plate.Id);
                doc.Regenerate();
                for (int i = 0; i < n; i++)
                    foreach (var s in new[] { -1, 1 })
                        rec.Parts.Add(Place.Bolt(doc, plate, f.P(gap + feb + i * fp, fB / 2 + s * g / 2, ft), nrm, Out, d, p.D("fgrip"), p.D("fboltL")).Id);
                if (welds)
                    try
                    {
                        rec.Parts.Add(Place.Weld(doc, plate, f.P(0, 0, ft), R, nrm, Out, fB, kfp, site).Id);        // outer face
                        if (kfp < gap) rec.Parts.Add(Place.Weld(doc, plate, f.P(0, 0, 0), R, -nrm, Out, fB, kfp, site).Id); // under the plate, in the gap
                    }
                    catch (Exception ex) { Log.Write("Flange plate weld: " + ex.Message); notes.Add(ex.Message); }
            }
            if (p.B("stiff")) ExtendedEndPlate.Stiffeners(doc, c, p.D("tst"), welds, p.I("kf"), site, rec, notes);
            if (notes.Count > 0) Flow.Warnings.Add("Some welds were not created: " + notes.First());
            return main;
        }

        public void Restore(Document doc, ConnectionRecord rec) => BeamColumnAnalysis.RestoreBeam(doc, rec);
    }
}
