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
    public class FlangePlates : IConnectionType, IDimViews
    {
        /// <summary>To the column web: the beam sits between the column flanges; each flange plate spans between the column flanges
        /// (welded to the web and both flanges, so it is also the column stiffener on that side); stiffeners only on the back side.</summary>
        protected readonly bool Web;
        /// <summary>Ж7: flange plates welded to the beam flanges (no flange bolts): narrower than the flange, fillet welds
        /// along both plate edges and across the plate end.</summary>
        protected readonly bool WeldedPl;
        readonly FinPlate _fin;
        public FlangePlates() : this(false) { }
        protected FlangePlates(bool web, bool welded = false) { Web = web; WeldedPl = welded; _fin = web ? (FinPlate)new FinPlateToWeb() : new FinPlateToFlange(); }
        public virtual string Kind => "BeamColumn.FlangePlates";
        public virtual string Title => "Flange plates to column flange";
        public virtual string Description => "Rigid. Plates on the beam flanges welded to the column flange and bolted to the beam; web on a fin plate; column stiffeners.";
        public virtual Sketch Preview => Sketch.ColumnBeam(118)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Rect(110, 61, 95, 9, Sketch.Plate, true).Rect(110, 150, 95, 9, Sketch.Plate, true)
            .BoltV(160, 61, 77).BoltV(190, 61, 77).BoltV(160, 159, 143).BoltV(190, 159, 143)
            .Rect(110, 92, 45, 36, Sketch.Plate, true).Dot(142, 102, 4, Sketch.Bolt).Dot(142, 118, 4, Sketch.Bolt);
        public IList<(string, BuiltInCategory)> MemberPrompts => _fin.MemberPrompts;

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            BeamColumnAnalysis.Require(c, Web, 0.5, 0.5, false, "Flange plates to column flange", "Flange plates to column web");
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
            p["ft"] = U.F(Thick(tf + 2)); p.Set("fB", Web ? c.ColFlangeInHi - c.ColFlangeInLo : bf);
            if (Web) p.Set("gap", 10);
            p.Set("kfp", Detailing.DefaultLeg(Math.Min(Thick(tf + 2), c.ColFaceTf)));
            if (WeldedPl)
            {
                double kfb = Detailing.DefaultLeg(Math.Min(Thick(tf + 2), tf));
                p.Set("kfb", kfb);
                p.Set("fB", Math.Floor((bf - 2 * (kfb + 5)) / 5) * 5);   // room for the side welds on the flange
                p.Set("fLw", U.Ceil5(Math.Max(150, bf)));                  // weld length along the beam ≥ plate width
            }
            p.Set("stiff", true); p["tst"] = U.F(Thick(tf));
            p["webRf"] = ColumnWeb.None; p["trf"] = U.F(Thick(U.Mm(c.Col?.Tw ?? 0)));
            Evaluate(ctx, p);
            return p;
        }

        public IList<(string name, Sketch sketch)> DimViews => DimSketches.FlangePlates(Web, WeldedPl);

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
            var L = new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Flange plates", "ft", "Plate thickness", FieldKind.Choice) { Options = th, Sym = "tf" },
                Web ? new FieldDef("Flange plates", "fB", "Plate width (between the column flanges)", FieldKind.Info) { Sym = "b" } : new FieldDef("Flange plates", "fB", "Plate width") { Sym = "b" },
            };
            if (WeldedPl)
            {
                L.Add(new FieldDef("Flange plates", "fLw", "Plate on the beam flange (weld length)") { Sym = "Lw" });
                L.Add(new FieldDef("Flange plates", "info_fplate", "Plate t × length × width", FieldKind.Info));
                L.Add(new FieldDef("Flange plates", "kfp", "Weld leg, plate to column") { Sym = "kfp" });
                L.Add(new FieldDef("Flange plates", "kfb", "Weld leg, plate to beam flange") { Sym = "kfb" });
            }
            else
            {
                L.Add(new FieldDef("Flange plates", "fbolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(c), Sym = "d" });
                L.Add(new FieldDef("Flange plates", "frows", "Bolt rows (2 bolts each)", FieldKind.Number, ""));
                L.Add(new FieldDef("Flange plates", "fg", "Gauge across the flange") { Sym = "p2" });
                L.Add(new FieldDef("Flange plates", "fp", "Pitch along the beam") { Sym = "p1" });
                L.Add(new FieldDef("Flange plates", "feb", "First row to beam end") { Sym = "eb" });
                L.Add(new FieldDef("Flange plates", "fe1", "Last row to plate end") { Sym = "e1" });
                L.Add(new FieldDef("Flange plates", "info_fplate", "Plate t × length × width, bolts", FieldKind.Info));
                L.Add(new FieldDef("Flange plates", "kfp", "Weld leg, plate to column") { Sym = "kfp" });
            }
            var keep = new HashSet<string> { "bolt", "rows", "p1", "e1", "eb", "e2", "info_boltL", "tp", "top", "side", "gap", "info_H", "info_W", "kf" };
            foreach (var f in _fin.Fields(doc, ctx).Where(f => keep.Contains(f.Key))) { if (f.Key != "gap") f.Group = "Web fin plate"; L.Add(f); }
            L.Add(new FieldDef("Column", "stiff", "Column stiffeners opposite the beam flanges", FieldKind.Bool));
            L.Add(new FieldDef("Column", "tst", "Stiffener thickness", FieldKind.Choice) { Options = th, Sym = "ts" });
            if (!Web)
            {
                L.Add(new FieldDef("Column", "webRf", "Column web reinforcement", FieldKind.Choice) { Options = ColumnWeb.Options });
                L.Add(new FieldDef("Column", "trf", "Reinforcement thickness", FieldKind.Choice) { Options = th });
            }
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
            if (WeldedPl)
            {
                double Lw = p.D("fLw"), kfb = p.D("kfb");
                Lp = gap + Lw; p.Set("fL", Lp);
                p["info_fplate"] = $"{U.F(ft)} × {U.F(Lp)} × {U.F(fB)}, welded to the beam flange over {U.F(Lw)}";
                L.Add(Check.Rule(fB <= bf - 2 * (kfb + 3) + 1e-6, Severity.Error, $"Plate narrower than the beam flange for the side welds: {U.F(fB)} ≤ {U.F(bf - 2 * (kfb + 3))}"));
                L.Add(Check.Rule(Lw >= fB - 1e-6, Severity.Warning, $"Weld length along the beam {U.F(Lw)} ≥ plate width {U.F(fB)}"));
                L.Add(Check.Rule(ft >= tf - 1e-6, Severity.Warning, $"Flange plate t = {U.F(ft)} ≥ beam flange t = {U.F(tf)}"));
                if (p.B("welds")) Detailing.FilletWeld(L, "Plate to beam flange weld", kfb, Math.Min(ft, tf), Lw);
                double webC0 = BeamColumnAnalysis.WebCenterRight(c), pc0 = c.BeamLineOnColA + c.Right.DotProduct(c.ColA) * webC0;
                double m0 = p.B("welds") ? p.D("kfp") : 0;
                BeamColumnAnalysis.OnColumnFace(L, c, false, m0 > 0 ? "Flange plates + welds" : "Flange plates", pc0 - fB / 2 - m0, pc0 + fB / 2 + m0);
                if (p.B("welds"))
                {
                    Detailing.FilletWeld(L, "Flange plate to column weld", p.D("kfp"), Math.Min(ft, c.ColFaceTf), fB);
                    L.Add(new Check(Severity.Info, "Flange plates are usually full penetration butt welded to the column; modelled as fillet welds, confirm by calculation"));
                }
                if (p.B("stiff")) L.Add(Check.Rule(p.D("tst") >= Math.Max(c.tfTop, c.tfBot) - 1e-6, Severity.Warning, $"Stiffener t = {p.S("tst")} ≥ beam flange t = {U.F(Math.Max(c.tfTop, c.tfBot))}"));
                else L.Add(new Check(Severity.Warning, "No column stiffeners: check the column web and flange by calculation (EN 1993-1-8 6.2.6)"));
                ColumnWeb.Evaluate(L, c, p, p.B("stiff"));
                return L;
            }
            double grip = ft + tf, boltL = BeamColumnAnalysis.BoltLength(c, d, grip);
            p.Set("fL", Lp); p.Set("fgrip", Math.Round(grip, 2)); p.Set("fboltL", boltL);
            p["info_fplate"] = $"{U.F(ft)} × {U.F(Lp)} × {U.F(fB)}, 2 × {4 * n} M{d} L={U.F(boltL)} (grip {U.F(grip)})";

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            L.Add(Check.Rule(n >= 2, Severity.Error, $"At least 2 bolt rows on each flange (now {n})"));
            Detailing.EdgeMin(L, "First row to beam end", feb, d); Detailing.EdgeMax(L, "First row to beam end", feb, tf);
            Detailing.EdgeMin(L, "Last row to plate end", fe1, d); Detailing.EdgeMax(L, "Last row to plate end", fe1, ft);
            if (!Web) Detailing.EdgeMin(L, "Flange plate side edge", (fB - g) / 2, d);
            Detailing.EdgeMin(L, "Beam flange side edge", (bf - g) / 2, d);
            Detailing.Pitch(L, "Gauge across the flange", g, d, true, Math.Min(ft, tf));
            if (n >= 2) Detailing.Pitch(L, "Pitch along the beam", fp, d, false, Math.Min(ft, tf));
            Detailing.ClearOfRoot(L, "Beam web", g / 2 - c.tw / 2 - c.r, d, nut);
            if (Web) { fB = c.ColFlangeInHi - c.ColFlangeInLo; p.Set("fB", fB); }
            else L.Add(Check.Rule(fB <= bf + 1e-6, Severity.Warning, $"Flange plate width {U.F(fB)} ≤ beam flange width {U.F(bf)}"));
            L.Add(Check.Rule(ft >= tf - 1e-6, Severity.Warning, $"Flange plate t = {U.F(ft)} ≥ beam flange t = {U.F(tf)}"));
            double webC = BeamColumnAnalysis.WebCenterRight(c), sgn = c.Right.DotProduct(c.ColA), pc = c.BeamLineOnColA + sgn * webC;
            double m = p.B("welds") ? kfp : 0;
            if (!Web) BeamColumnAnalysis.OnColumnFace(L, c, false, m > 0 ? "Flange plates + welds" : "Flange plates", pc - fB / 2 - m, pc + fB / 2 + m);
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
            if (!Web) ColumnWeb.Evaluate(L, c, p, p.B("stiff"));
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
                // flange connection: plate centred on the beam web; web connection: plate spans between the column flanges (along ColA)
                var V = Web ? c.ColA : R;
                double v0 = Web ? c.ColFlangeInLo - c.BeamLineOnColA : webC - fB / 2;                 // plate side edge from the beam line, along V
                double vb = Web ? c.BeamLineOnColA + R.DotProduct(c.ColA) * webC - c.ColFlangeInLo : fB / 2; // beam web centre on the plate
                var o = c.Pc + Up * U.Ft(y) + V * U.Ft(v0);
                var f = new LocalFrame { O = o, U = Out, V = V, N = nrm };
                var plate = Place.Plate(doc, c.Beam, f, Lp, fB, ft, f.P(WeldedPl ? gap + p.D("fLw") / 2 : gap + feb, vb, 0));
                rec.Parts.Add(plate.Id);
                doc.Regenerate();
                bool coped = false;
                if (Web && c.ColR > 0.5)
                    try { plate.get_Parameter(BuiltInParameter.STRUCTURAL_COPING_DISTANCE)?.Set(0.0); plate.AddCoping((FamilyInstance)c.Column); doc.Regenerate(); coped = true; }
                    catch (Exception ex) { Log.Write("Flange plate coping: " + ex.Message); notes.Add("flange plate not fitted to the column root radius"); }
                if (!WeldedPl)
                for (int i = 0; i < n; i++)
                    foreach (var s in new[] { -1, 1 })
                        rec.Parts.Add(Place.Bolt(doc, plate, f.P(gap + feb + i * fp, vb + s * g / 2, ft), nrm, Out, d, p.D("fgrip"), p.D("fboltL")).Id);
                if (welds)
                    try
                    {
                        double r0 = Web && coped ? c.ColR : 0;
                        rec.Parts.Add(Place.Weld(doc, plate, f.P(0, r0, ft), V, nrm, Out, fB - 2 * r0, kfp, site).Id);        // outer face
                        if (kfp < gap) rec.Parts.Add(Place.Weld(doc, plate, f.P(0, r0, 0), V, -nrm, Out, fB - 2 * r0, kfp, site).Id); // under the plate, in the gap
                        if (Web)
                        {
                            // to both column flanges, on the outer face, from the root radius to the flange tips
                            rec.Parts.Add(Place.Weld(doc, plate, f.P(r0, 0, ft), Out, nrm, V, c.ColOutstand - r0, kfp, site).Id);
                            rec.Parts.Add(Place.Weld(doc, plate, f.P(r0, fB, ft), Out, nrm, -V, c.ColOutstand - r0, kfp, site).Id);
                        }
                        if (WeldedPl)
                        {
                            // to the beam flange: along both plate edges and across the plate end (hosted on the beam flange face)
                            int kfb = p.I("kfb"); double Lw = p.D("fLw");
                            rec.Parts.Add(Place.Weld(doc, c.Beam, f.P(gap, 0, 0), Out, nrm, -V, Lw, kfb, site).Id);
                            rec.Parts.Add(Place.Weld(doc, c.Beam, f.P(gap, fB, 0), Out, nrm, V, Lw, kfb, site).Id);
                            rec.Parts.Add(Place.Weld(doc, c.Beam, f.P(Lp, 0, 0), V, nrm, Out, fB, kfb, site).Id);
                        }
                    }
                    catch (Exception ex) { Log.Write("Flange plate weld: " + ex.Message); notes.Add(ex.Message); }
            }
            // stiffeners in line with the flange plates; to the web only on the back side (the flange plates stiffen the beam side)
            if (p.B("stiff")) ExtendedEndPlate.Stiffeners(doc, c, p.D("tst"), welds, p.I("kf"), site, rec, notes,
                Web ? -Math.Sign(c.N.DotProduct(c.Col.W)) : 0, (Math.Max(c.tfTop, c.tfBot) + ft) / 2);
            if (!Web) ColumnWeb.Build(doc, c, p, welds, p.I("kf"), site, rec, notes);
            if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
            return main;
        }

        public void Restore(Document doc, ConnectionRecord rec) => BeamColumnAnalysis.RestoreBeam(doc, rec);
    }

    /// <summary>Ж4 to the column web.</summary>
    public class FlangePlatesToWeb : FlangePlates
    {
        public FlangePlatesToWeb() : base(true) { }
        public override string Kind => "BeamColumn.FlangePlatesWeb";
        public override string Title => "Flange plates to column web";
        public override string Description => "Rigid. Plates between the column flanges welded to the web and flanges, bolted to the beam flanges; web on a fin plate.";
        public override Sketch Preview => Sketch.ColumnWebBeam(122)
            .Rect(73, 61, 130, 9, Sketch.Plate, true).Rect(73, 150, 130, 9, Sketch.Plate, true)
            .BoltV(160, 61, 77).BoltV(190, 61, 77).BoltV(160, 159, 143).BoltV(190, 159, 143)
            .Rect(73, 92, 80, 36, Sketch.Plate, true).Dot(142, 102, 4, Sketch.Bolt).Dot(142, 118, 4, Sketch.Bolt);
    }

    /// <summary>Ж7: flange plates welded to the beam flanges (welded Ж4), to the column flange.</summary>
    public class FlangePlatesWelded : FlangePlates
    {
        public FlangePlatesWelded() : base(false, true) { }
        public override string Kind => "BeamColumn.FlangePlatesWelded";
        public override string Title => "Welded flange plates to column flange";
        public override string Description => "Rigid. Plates welded to the column flange and to the beam flanges; web on a fin plate; column stiffeners.";
        public override Sketch Preview => Sketch.ColumnBeam(122)
            .Line(49, 65, 101, 65, Sketch.Plate, 4).Line(49, 155, 101, 155, Sketch.Plate, 4)
            .Rect(110, 61, 85, 9, Sketch.Plate, true).Rect(110, 150, 85, 9, Sketch.Plate, true)
            .Weld(195, 70, 6, -6).Weld(195, 150, 6, 6).Weld(110, 61, 6, -6).Weld(110, 159, 6, 6)
            .Solid(110, 92, 3, 36, Sketch.Ink).Rect(110, 92, 45, 36, Sketch.Plate, true).Dot(142, 102, 4, Sketch.Bolt).Dot(142, 118, 4, Sketch.Bolt);
    }
}
