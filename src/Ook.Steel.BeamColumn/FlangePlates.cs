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
    /// <summary>R4: bolted flange plates (rigid). A plate on top of the top flange and one under the bottom flange, welded to the
    /// column flange and bolted to the beam flanges (2 bolt lines × n rows); beam web on a fin plate (P1 code); column stiffeners (R1 code).</summary>
    public class FlangePlates : IConnectionType, IDimViews
    {
        /// <summary>To the column web: the beam sits between the column flanges; each flange plate spans between the column flanges
        /// (welded to the web and both flanges, so it is also the column stiffener on that side); stiffeners only on the back side.</summary>
        protected readonly bool Web;
        /// <summary>R7: flange plates welded to the beam flanges (no flange bolts): narrower than the flange, fillet welds
        /// along both plate edges and across the plate end.</summary>
        protected readonly bool WeldedPl;
        /// <summary>S1: square/rectangular tube column. The flange plates are the front pieces of external diaphragms (rings round
        /// the tube, one plate, see TubeDiaphragm); web on the H1 fin plate; no column stiffeners.</summary>
        protected readonly bool TubeCol;
        /// <summary>C1: round tube column (TubeCol too). The external diaphragm is one ring plate round the tube that runs on as
        /// the flange plate (TubeDiaphragm.RingRound); web on the P1 fin plate (it supports round columns).</summary>
        protected readonly bool RoundCol;
        readonly FinPlate _fin;
        public FlangePlates() : this(false) { }
        protected FlangePlates(bool web, bool welded = false, bool tube = false, bool round = false)
        {
            Web = web; WeldedPl = welded; TubeCol = tube || round; RoundCol = round;
            _fin = round ? new FinPlateToFlange() : tube ? new FinPlateToTube() : web ? (FinPlate)new FinPlateToWeb() : new FinPlateToFlange();
            _fin.InRigidJoint = true;
        }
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
            if (RoundCol) BeamColumnAnalysis.RequireRound(c, Title);
            else if (TubeCol) BeamColumnAnalysis.Require(c, false, 0.5, 0.5, false, Title, null, true);
            else BeamColumnAnalysis.Require(c, Web, 0.5, 0.5, false, "Flange plates to column flange", "Flange plates to column web");
            BuiltUp.Gate(Kind, c);
            if (TubeCol) c.SameLevel = TubeMulti.Neighbours(doc, c).Select(x => x.beam.Id).ToList(); // the diaphragms would clash: warned in the checks
            return c;
        }

        /// <summary>Column stiffeners and (R4w) flange plates between the column flanges that Build makes.</summary>
        internal List<ColumnPlate> ColumnPlates(BeamColumnCtx c, ParamSet p)
        {
            var l = new List<ColumnPlate>(); if (TubeCol) return l;
            double ft = p.D("ft"), leg = p.B("welds") ? p.D("kfp") : 0; int side = Web ? Between.Side(c) : 0;
            foreach (var (y, tf, n) in new[] { (c.yTop, c.tfTop, c.V), (c.yBot, c.tfBot, -c.V) })
            {
                if (Web) l.Add(Between.Plate(c, y, -ft, n, ft, leg, side, true));   // outside the beam flange
                if (p.B("stiff")) l.Add(Between.Plate(c, y, -ft, n, p.D("tst"), p.B("welds") ? p.D("kf") : 0, -side));
            }
            return RibPlan.Of(l, p);
        }

        static double Thick(double min) => BeamColumnAnalysis.Thicknesses.Where(t => t >= min - 1e-9).DefaultIfEmpty(BeamColumnAnalysis.Thicknesses.Last()).First();
        static double Bf(BeamColumnCtx c) => 2 * Math.Min(U.Mm(c.Bm.Outer(c.Right)), U.Mm(c.Bm.Outer(-c.Right)));

        /// <summary>Plate width between the column flanges (tapered ones: at their tips), down to 0.1 mm.</summary>
        static double BetweenFlanges(BeamColumnCtx c) => Math.Floor((c.ColFlangeInHi - c.ColFlangeInLo + 2 * BuiltUp.ColTipLess(c)) * 10 + 1e-6) / 10;

        /// <summary>R4: the plate may be wider at the column and taper to the beam (tick, Pavel 2026-12-24).</summary>
        bool CanWiden => !Web && !TubeCol && !WeldedPl;
        /// <summary>Outline of a flange plate: width at the column, distance x0 from the column face where the straight taper starts, and what it takes off
        /// both sides at the plate end. R4w (Pavel 2026-12-24): full width as far as the column flange tips, where the welds are, then down to the
        /// beam flange, as is usual (Driscoll, AISC Engineering Journal, on moment connections to column webs).</summary>
        (double w, double beam, double x0, double lo, double hi) Shape(BeamColumnCtx c, ParamSet p)
        {
            double fB = p.D("fB"), webC = BeamColumnAnalysis.WebCenterRight(c), L = p.D("fL"), end;
            if (CanWiden)
            {
                double wc = p.D("fBc"); if (!p.B("wide") || wc <= fB + 1) return (fB, fB / 2, 0, 0, 0);
                double from = p.B("welds") ? p.D("kfp") + 5 : 5; return (wc, wc / 2, from, (wc - fB) / 2, (wc - fB) / 2);
            }
            if (!Web) return (fB, fB / 2, 0, 0, 0);
            double w = BetweenFlanges(c), beam = c.BeamLineOnColA + c.Right.DotProduct(c.ColA) * webC - c.ColFlangeInLo + BuiltUp.ColTipLess(c), x0 = c.ColOutstand;
            if (!p.B("taper") || L - x0 < 20) return (w, beam, x0, 0, 0);
            end = EndWidth(c, p); double lo = Math.Max(0, beam - end / 2), hi = Math.Max(0, w - beam - end / 2);
            return (w, beam, x0, lo < 3 ? 0 : lo, hi < 3 ? 0 : hi);
        }
        /// <summary>R4w: plate width at its end: the beam flange, or what the bolts need.</summary>
        static double EndWidth(BeamColumnCtx c, ParamSet p) => Math.Max(Math.Round(Bf(c)), U.Ceil5(p.D("fg") + 2 * Detailing.Cut * Detailing.D0(FBolt(p))));
        static int FBolt(ParamSet p) => int.TryParse(p.S("fbolt", "M20").TrimStart('M', 'М'), out var d) ? d : 20;

        /// <summary>Middle of the beam web on the column face, along ColA (mm).</summary>
        static double Middle(BeamColumnCtx c) => c.BeamLineOnColA + c.Right.DotProduct(c.ColA) * BeamColumnAnalysis.WebCenterRight(c);

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var p = _fin.Defaults(doc, ctx); // web fin plate: P1 defaults (bolt, rows, p1, e1, eb, e2, gap, tp, top, side, welds, kf, weldType)
            double bf = Bf(c);
            // gauge clear of the root radii; a narrow flange takes a smaller bolt so that the edge distance stays
            double Gauge(int x) => Math.Max(U.Ceil5(2.4 * Detailing.D0(x)), U.Ceil5(2 * (c.tw / 2 + c.r + BeamColumnAnalysis.Dims(c, x).e / 2 + 2)));
            int d = BeamColumnAnalysis.DefaultBolt(Math.Max(c.hb, 200), c.BoltSizes, x => bf >= Gauge(x) + 2 * Detailing.Cut * Detailing.D0(x) ? double.MaxValue : 0);
            double g = Gauge(d);
            // the heads or nuts inside the beam need room for the socket beside the web fin plate, where the flange is wide enough for it
            if (!WeldedPl) { double free = U.Ceil5(2 * (c.tw / 2 + p.D("tp") + Erection.WrenchRadius(BeamColumnAnalysis.Dims(c, d).e * Math.Sqrt(3) / 2) + 1)); if (bf >= free + 2 * Detailing.Cut * Detailing.D0(d)) g = Math.Max(g, free); }
            double tf = Math.Max(c.tfTop, c.tfBot);
            p["fbolt"] = "M" + d; p.Set("fg", g); p.Set("frows", c.hb >= 500 ? 4 : c.hb >= 300 ? 3 : 2);
            p.Set("fp", Detailing.DefaultPitch(d, Math.Min(c.tfTop, c.tfBot))); p.Set("feb", Detailing.DefaultEdge(d, Math.Min(c.tfTop, c.tfBot))); p.Set("fe1", Detailing.DefaultEdge(d));
            p["ft"] = U.F(Thick(tf + 2)); p.Set("fB", Web ? BetweenFlanges(c) : Math.Max(Math.Round(bf, 1), WeldedPl ? 0 : U.Ceil5(g + 2 * Detailing.Cut * Detailing.D0(d))));
            // to the column web the beam ends outside the column flanges, like P1w: all bolts can be tightened (Pavel's 250 mm plate, 2026-12-23;
            // before: 10 mm, and the plugin itself moved it to about 120 only sometimes)
            p.Set("kfp", Detailing.DefaultLeg(Thick(tf + 2), c.ColFaceTf));
            if (WeldedPl)
            {
                double kfb = Detailing.DefaultLeg(Thick(tf + 2), tf);
                p.Set("kfb", kfb);
                p.Set("fB", Math.Floor((bf - 2 * (kfb + 5)) / 5) * 5);   // room for the side welds on the flange
                p.Set("fLw", U.Ceil5(Math.Max(150, bf)));                  // weld length along the beam ≥ plate width
                p["weldTypeB"] = "Site";                                   // plates shop-welded to the column, beam welded on site
            }
            if (Web) { p.Set("ribs", true); p.Set("taper", BetweenFlanges(c) >= bf + 20); }
            if (CanWiden)
            {
                // the taper is no more than about 1:2 on each side over a plate of the usual length
                double face = 2 * Math.Min(c.ColAMax - Middle(c), Middle(c) - c.ColAMin) - 2 * (p.D("kfp") + 3);
                p.Set("wide", false); p.Set("fBc", Math.Max(Math.Max(Math.Round(bf, 1), p.D("fB")), Math.Floor(Math.Min(face, 1.5 * bf) / 5) * 5));
            }
            p.Set("stiff", !TubeCol && c.Near?.NoStiff != true); p["tst"] = U.F(Thick(tf)); p.Set("stiffBy", c.Near?.StiffBy == true); if (!TubeCol && c.Near?.Ribs != null) p[RibPlan.Key] = c.Near.Ribs;
            p["webRf"] = ColumnWeb.None; p["trf"] = U.F(Thick(U.Mm(c.Col?.Tw ?? 0)));
            if (TubeCol) { p.Set("hr", TubeDiaphragm.DefaultRing(c)); TubeTop.Default(doc, c, p); }
            Evaluate(ctx, p);
            if (TubeCol)   // a narrow beam on a wide tube: more bolt rows make the plate longer and its taper flatter
                for (double wc = BeamColumnAnalysis.WebCenterRight(c), h = p.D("fB") / 2; p.I("frows") < 4 && TubeDiaphragm.TaperAngle(c, p.D("hr"), p.D("fL"), wc - h, wc + h, false) > 45;)
                { p.Set("frows", p.I("frows") + 1); Evaluate(ctx, p); }
            return p;
        }

        public IList<(string name, Sketch sketch)> DimViews => DimSketches.FlangePlates(Web, WeldedPl, TubeCol, RoundCol);

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
            var L = new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Flange plates", "ft", "Plate thickness", FieldKind.Choice) { Options = th, Sym = "tf" },
                Web ? new FieldDef("Flange plates", "fB", "Plate width (between the column flanges)", FieldKind.Info) { Sym = "b" } : new FieldDef("Flange plates", "fB", "Plate width") { Sym = "b" },
                Web ? new FieldDef("Flange plates", "taper", "Taper to the beam flange", FieldKind.Bool) : null,
                CanWiden ? new FieldDef("Flange plates", "wide", "Wider at the column, tapering to the beam", FieldKind.Bool) : null,
                CanWiden ? new FieldDef("Flange plates", "fBc", "Plate width at the column") { Sym = "bc", Needs = new[] { "wide" } } : null,
            }.Where(f => f != null).ToList();
            if (WeldedPl)
            {
                L.Add(new FieldDef("Flange plates", "fLw", "Plate on the beam flange (weld length)") { Sym = "Lw" });
                L.Add(FieldDef.Size("Flange plates", "fL", "Plate length (from the column face)", "", null, "fLw"));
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
                L.Add(FieldDef.Size("Flange plates", "fL", "Plate length (from the column face)", "", null, "frows", "fp", "feb", "fe1"));
                L.Add(new FieldDef("Flange plates", "info_fplate", "Plate t × length × width, bolts", FieldKind.Info));
                L.Add(TubeCol ? new FieldDef("Flange plates", "kfp", "Weld leg, diaphragm to tube") { Sym = "kfp" } : new FieldDef("Flange plates", "kfp", "Weld leg, plate to column") { Sym = "kfp" });
            }
            if (TubeCol)
            {
                L.Insert(1, new FieldDef("Flange plates", "hr", "Diaphragm ring width round the tube") { Sym = "hr" });
                L[2].Label = "Plate thickness (diaphragms)";
                TubeTop.Field(doc, c, L, "Flange plates");
            }
            var keep = new HashSet<string> { "bolt", "rows", "p1", "e1", "eb", "e2", "info_boltL", "tp", "top", "side", "gap", "info_H", "info_W", "kf" };
            foreach (var f in _fin.Fields(doc, ctx).Where(f => keep.Contains(f.Key)).OrderBy(f => f.Key == "gap" ? 0 : 1)) { if (f.Key != "gap") f.Group = "Web fin plate"; L.Add(f); }
            if (!TubeCol)
            {
                L.Add(new FieldDef("Column", "stiff", "Column stiffeners opposite the beam flanges", FieldKind.Bool));
                if (Web) L.Insert(L.FindIndex(f => f.Group == "Web fin plate"), new FieldDef("Web fin plate", "ribs", "Web plate up to the flange plates, welded to them", FieldKind.Bool));
                L.Add(new FieldDef("Column", "tst", "Stiffener thickness", FieldKind.Choice) { Options = th, Sym = "ts" });
            }
            if (!Web && !TubeCol)
            {
                L.Add(new FieldDef("Column", "webRf", "Column web reinforcement", FieldKind.Choice) { Options = ColumnWeb.Options });
                L.Add(new FieldDef("Column", "trf", "Reinforcement thickness", FieldKind.Choice) { Options = th });
            }
            L.Add(new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool));
            L.Add(new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } });
            if (WeldedPl) L.Add(new FieldDef("Welds", "weldTypeB", "Weld type, plates to beam flanges", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } });
            return L;
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = (BeamColumnCtx)ctx;
            var L = _fin.Evaluate(ctx, p).Select(k => k.With("Web fin plate: ")).ToList();
            int d = int.TryParse(p.S("fbolt", "M20").TrimStart('M', 'М'), out var dd) ? dd : 20;
            double d0 = Detailing.D0(d), nut = BeamColumnAnalysis.Dims(c, d).e / 2;
            int n = p.I("frows"); double g = p.D("fg"), fp = p.D("fp"), feb = p.D("feb"), fe1 = p.D("fe1"), ft = p.D("ft"), fB = p.D("fB"), gap = p.D("gap"), kfp = p.D("kfp");
            double Lp = gap + feb + (n - 1) * fp + fe1, bf = Bf(c), tf = Math.Min(c.tfTop, c.tfBot);
            if (WeldedPl)
            {
                double Lw = p.D("fLw"), kfb = p.D("kfb");
                Lp = gap + Lw; p.Set("fL", Lp);
                p["info_fplate"] = $"{U.F(ft)} × {U.F(Lp)} × {U.F(fB)}";
                L.Add(Check.Rule(fB <= bf - 2 * (kfb + 3) + 1e-6, Severity.Error, $"Plate narrower than the beam flange for the side welds: {U.F(fB)} ≤ {U.F(bf - 2 * (kfb + 3))}"));
                L.Add(Check.Rule(Lw >= fB - 1e-6, Severity.Warning, $"Weld length along the beam {U.F(Lw)} ≥ plate width {U.F(fB)}"));
                L.Add(Check.Rule(ft >= tf - 1e-6, Severity.Warning, $"Flange plate t = {U.F(ft)} ≥ beam flange t = {U.F(tf)}"));
                if (p.B("welds")) Detailing.FilletWeld(L, "Plate to beam flange weld", kfb, ft, tf, Lw);
                double webC0 = BeamColumnAnalysis.WebCenterRight(c), pc0 = c.BeamLineOnColA + c.Right.DotProduct(c.ColA) * webC0;
                double m0 = p.B("welds") ? p.D("kfp") : 0;
                BeamColumnAnalysis.OnColumnFace(L, c, false, m0 > 0 ? "Flange plates + welds" : "Flange plates", pc0 - fB / 2 - m0, pc0 + fB / 2 + m0);
                if (p.B("welds"))
                {
                    Detailing.FilletWeld(L, "Flange plate to column weld", p.D("kfp"), ft, c.ColFaceTf, fB);
                    L.Add(new Check(Severity.Info, "Flange plates are usually full penetration butt welded to the column; modelled as fillet welds, confirm by calculation"));
                }
                if (p.B("stiff")) L.Add(Check.Rule(p.D("tst") >= Math.Max(c.tfTop, c.tfBot) - 1e-6, Severity.Warning, $"Stiffener t = {p.S("tst")} ≥ beam flange t = {U.F(Math.Max(c.tfTop, c.tfBot))}"));
                else if (p.B("stiffBy")) L.Add(new Check(Severity.Info, "The flange plates of the beam on the other side of the column web work as column stiffeners"));
                else L.Add(new Check(Severity.Warning, "No column stiffeners: check the column web and flange by calculation (EN 1993-1-8 6.2.6)"));
                Between.Stiffeners(L, c, ColumnPlates(c, p)); RibPlan.Evaluate(L, c, p, ColumnPlates(c, p));
                ColumnWeb.Evaluate(L, c, p, p.B("stiff"));
                BuiltUp.Note(L, (BeamColumnCtx)ctx);
                return L;
            }
            double wash = BeamColumnAnalysis.Dims(c, d).e + 2, grip = ft + (c.FlTaper > 0 ? Math.Max(BuiltUp.BeamT(c, true, g / 2, wash), BuiltUp.BeamT(c, false, g / 2, wash)) : tf), boltL = BeamColumnAnalysis.BoltLength(c, d, grip + BuiltUp.BeamWash(c));
            BuiltUp.BeamNote(L, c);
            p.Set("fL", Lp); p.Set("fgrip", Math.Round(grip, 2)); p.Set("fboltL", boltL);
            p["info_fplate"] = $"{U.F(ft)} × {U.F(Lp)} × {U.F(fB)}, M{d} L={U.F(boltL)}";

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            L.Add(Check.Rule(n >= 2, Severity.Error, $"At least 2 bolt rows on each flange (now {n})").NormIf(n >= 1));
            Detailing.EdgeMin(L, "First row to beam end", feb, d); Detailing.EdgeMax(L, "First row to beam end", feb, d, tf);
            Detailing.EdgeMin(L, "Last row to plate end", fe1, d); Detailing.EdgeMax(L, "Last row to plate end", fe1, d, ft);
            if (!Web) Detailing.EdgeMin(L, "Flange plate side edge", (fB - g) / 2, d);
            Detailing.EdgeMin(L, "Beam flange side edge", (bf - g) / 2, d, Detailing.Rolled);
            Detailing.Pitch(L, "Gauge across the flange", g, d, true, Math.Min(ft, tf));
            if (n >= 2) Detailing.Pitch(L, "Pitch along the beam", fp, d, false, Math.Min(ft, tf));
            Detailing.ClearOfRoot(L, "Beam web", g / 2 - c.tw / 2 - c.r, d, nut);
            if (Web) { fB = BetweenFlanges(c); p.Set("fB", fB); }
            else L.Add(Check.Width(bf - fB, fB <= U.Ceil5(g + 2 * Detailing.Cut * Detailing.D0(d)) + 1e-6, $"Flange plate width {U.F(fB)} ≤ beam flange width {U.F(bf)}"));
            L.Add(Check.Rule(ft >= tf - 1e-6, Severity.Warning, $"Flange plate t = {U.F(ft)} ≥ beam flange t = {U.F(tf)}"));
            double webC = BeamColumnAnalysis.WebCenterRight(c), sgn = c.Right.DotProduct(c.ColA), pc = c.BeamLineOnColA + sgn * webC;
            double m = p.B("welds") ? kfp : 0;
            if (CanWiden && p.B("wide")) L.Add(Check.Rule(p.D("fBc") >= fB - 1e-6, Severity.Error, $"Plate width at the column {U.F(p.D("fBc"))} ≥ plate width {U.F(fB)}"));
            var sh = Shape(c, p); if (CanWiden) fB = sh.w;
            if (sh.lo > 0 || sh.hi > 0)
            {
                p["info_fplate"] = $"{U.F(ft)} × {U.F(Lp)} × {U.F(sh.w)} / {U.F(sh.w - sh.lo - sh.hi)}, M{d} L={U.F(boltL)}";
                // the bolts stand beside a slanted edge: square to it, the nearest one is not always in the last row
                double Free(double off, double x, double side) { double k = off / (Lp - sh.x0); return (side - k * Math.Max(0, x - sh.x0)) / Math.Sqrt(1 + k * k); }
                double least = Enumerable.Range(0, Math.Max(1, n)).Select(i => gap + feb + i * fp).Min(x => Math.Min(Free(sh.lo, x, sh.beam - g / 2), Free(sh.hi, x, sh.w - sh.beam - g / 2)));
                Detailing.EdgeMin(L, "Bolt to the slanted plate edge", least, d);
                double steep = Math.Atan(Math.Max(sh.lo, sh.hi) / (Lp - sh.x0)) * 180 / Math.PI;
                L.Add(Check.Rule(steep <= 45 + 1e-6, Severity.Info, $"Taper of the flange plate {U.F(Math.Round(steep))}° to the beam axis ≤ 45° (a longer plate makes it flatter)"));
            }
            if (!Web && !TubeCol) BeamColumnAnalysis.OnColumnFace(L, c, false, m > 0 ? "Flange plates + welds" : "Flange plates", pc - fB / 2 - m, pc + fB / 2 + m);
            // flange bolt heads inside the beam vs the web fin plate (fin plate top below the flange root)
            double headIn = g / 2 - c.tw / 2 - p.D("tp") - nut;
            double headK = FamilyService.Iso.TryGetValue(d, out var iso) ? iso.k + iso.h : 0.9 * d;
            double finTopFree = p.D("top") - c.tfTop - headK - 1;
            L.Add(Check.Rule(headIn >= 2 || finTopFree >= 0, Severity.Error, "Flange bolts clear the web fin plate"));
            if (TubeCol)
            {
                double hr = p.D("hr"), wc = BeamColumnAnalysis.WebCenterRight(c), fLo = wc - fB / 2, fHi = wc + fB / 2;
                var (rlo, rhi) = TubeDiaphragm.RingRoundWidth(c, hr, fLo, fHi);
                double len = Lp + c.ColDepthN + hr;
                p["info_fplate"] = $"{U.F(ft)} × {U.F(len)} × {U.F(rhi - rlo)} (ring hr {U.F(hr)}), M{d} L={U.F(boltL)}";
                L.Add(Check.Rule(Lp >= hr + 50 - 1e-6, Lp < hr + 10 ? Severity.Error : Severity.Warning, // no arm left outside the ring
                    $"Flange plate beyond the tube {U.F(Lp)} ≥ hr + 50 = {U.F(hr + 50)} (room for the taper from the ring)"));
                var (a0, b0) = TubeDiaphragm.Across(c);
                L.Add(Check.Rule(fLo >= a0 - hr - 1e-6 && fHi <= b0 + hr + 1e-6, Severity.Warning, $"Flange plate width {U.F(fB)} within the ring width {U.F(b0 - a0 + 2 * hr)} (otherwise no taper, the plate is wider than the ring)"));
                double ang = TubeDiaphragm.TaperAngle(c, hr, Lp, fLo, fHi, c.Node != null);
                L.Add(Check.Rule(ang <= 45 + 1e-6, Severity.Warning, $"Taper of the diaphragm to the flange plate {U.F(Math.Round(ang))}° ≤ 45° (better ≤ 30°, CIDECT Design Guide 9): a longer flange plate makes it flatter"));
                TubeDiaphragm.ExternalChecks(L, c, p.D("hr"), ft, Math.Max(c.tfTop, c.tfBot), p.B("welds"), kfp);
                if (p.B("welds") && kfp >= gap) L.Add(new Check(Severity.Info, $"Weld under the flange plates not modelled (leg {U.F(kfp)} ≥ gap {U.F(gap)})"));
                if (c.Node == null) TubeTop.Evaluate(L, c, p, c.yTop);
                BuiltUp.Note(L, (BeamColumnCtx)ctx);
                return L;
            }
            if (p.B("welds"))
            {
                Detailing.FilletWeld(L, "Flange plate to column weld", kfp, ft, c.ColFaceTf, fB);
                if (kfp >= gap) L.Add(new Check(Severity.Info, $"Weld under the flange plates not modelled (leg {U.F(kfp)} ≥ gap {U.F(gap)})"));
                L.Add(new Check(Severity.Info, "Flange plates are usually full penetration butt welded to the column; modelled as fillet welds, confirm by calculation"));
            }
            if (p.B("stiff"))
                L.Add(Check.Rule(p.D("tst") >= Math.Max(c.tfTop, c.tfBot) - 1e-6, Severity.Warning, $"Stiffener t = {p.S("tst")} ≥ beam flange t = {U.F(Math.Max(c.tfTop, c.tfBot))}"));
            else if (p.B("stiffBy")) L.Add(new Check(Severity.Info, "The flange plates of the beam on the other side of the column web work as column stiffeners"));
            else L.Add(new Check(Severity.Warning, "No column stiffeners: check the column web and flange by calculation (EN 1993-1-8 6.2.6)"));
            if (!Web) Between.Stiffeners(L, c, ColumnPlates(c, p));
            RibPlan.Evaluate(L, c, p, ColumnPlates(c, p));
            if (!Web) ColumnWeb.Evaluate(L, c, p, p.B("stiff"));
            BuiltUp.Note(L, (BeamColumnCtx)ctx);
            return L;
        }

        public void Prepare(Document doc, ParamSet p) { FamilyService.PrepareStandard(doc, p.B("welds")); if (p.B("ribs")) CutterFamily.Ensure(doc); }

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var c = (BeamColumnCtx)ctx;
            Evaluate(ctx, p);
            if (TubeCol && c.Node == null) TubeTop.Fit(doc, c, p, c.yTop, rec);
            var main = _fin.Build(doc, ctx, p, rec);   // trims the beam to 'gap'
            int d = int.TryParse(p.S("fbolt", "M20").TrimStart('M', 'М'), out var dd) ? dd : 20;
            int n = p.I("frows"); double g = p.D("fg"), fp = p.D("fp"), feb = p.D("feb"), ft = p.D("ft"), fB = p.D("fB"), gap = p.D("gap"), Lp = p.D("fL");
            bool welds = p.B("welds"), site = p.S("weldType") == "Site"; int kfp = p.I("kfp");
            var Out = -c.O; var R = c.Right; var Up = c.V;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            var notes = new List<string>();
            var sh = Shape(c, p); if (CanWiden) fB = sh.w;
            double slope = Web ? BuiltUp.ColTaper(c) : 0, less = Web ? BuiltUp.ColTipLess(c) : 0;   // tapered column flanges: the plate is made for their tips and cut to them
            foreach (var (y, nrm) in new[] { (c.yTop, Up), (c.yBot, -Up) })
            {
                // plate on the outer face of the flange: x along the beam from the column face, across from its side edge
                // flange connection: plate centred on the beam web; web connection: plate spans between the column flanges (along ColA)
                var V = Web ? c.ColA : R;
                double v0 = Web ? c.ColFlangeInLo - less - c.BeamLineOnColA : webC - fB / 2;                 // plate side edge from the beam line, along V
                double vb = Web ? c.BeamLineOnColA + R.DotProduct(c.ColA) * webC - c.ColFlangeInLo + less : fB / 2; // beam web centre on the plate
                double W = fB, hr = p.D("hr");
                bool topLevel = nrm.DotProduct(Up) > 0;
                if (TubeCol && c.Node != null)
                {
                    // several beams (S1m, C1m): the central ring is made by TubeMulti; this beam gets its own arm from the ring edge,
                    // butt welded to the ring in the shop; bolts on the ring side of the joint go through the ring
                    var ringC = topLevel ? c.Node.Top : c.Node.Bot;
                    FamilyInstance arm;
                    try { arm = TubeDiaphragm.Arm(doc, c, y, nrm, ft, hr, Lp, webC - fB / 2, webC + fB / 2, notes); }
                    catch (Exception ex) { Log.Write("Diaphragm arm: " + ex); notes.Add("diaphragm arm: " + ex.Message); continue; }
                    rec.Parts.Add(arm.Id);
                    if (topLevel) c.Node.ArmTop = arm; else c.Node.ArmBot = arm;
                    double up = nrm.DotProduct(Up);
                    for (int i = 0; i < n; i++)
                    {
                        double xb = gap + feb + i * fp;
                        var hostB = xb < hr && ringC != null ? ringC : arm;
                        foreach (var s in new[] { -1, 1 })
                            rec.Parts.Add(Place.Bolt(doc, hostB, TubeDiaphragm.At(c, xb, webC + s * g / 2, y + up * ft), nrm, Out, d, p.D("fgrip"), p.D("fboltL")).Id);
                    }
                    continue;
                }
                if (TubeCol)
                {
                    // one ring plate round the tube running on as the flange plate (its frame f keeps x = 0 at the tube front)
                    var (rlo, rhi) = TubeDiaphragm.RingRoundWidth(c, hr, webC - fB / 2, webC + fB / 2);
                    v0 = rlo; vb = webC - rlo;
                    var fr = new LocalFrame { O = c.Pc + Up * U.Ft(y) + V * U.Ft(v0), U = Out, V = V, N = nrm };
                    FamilyInstance ring; bool onEnd = topLevel && p.B(TubeTop.Key);
                    try { ring = RoundCol ? TubeDiaphragm.RingRound(doc, c, y, nrm, ft, hr, Lp, webC - fB / 2, webC + fB / 2, notes, onEnd) : TubeDiaphragm.RingSquare(doc, c, y, nrm, ft, hr, Lp, webC - fB / 2, webC + fB / 2, notes, onEnd); }
                    catch (Exception ex) { Log.Write("Diaphragm ring: " + ex); notes.Add("diaphragm ring: " + ex.Message); continue; }
                    rec.Parts.Add(ring.Id);
                    for (int i = 0; i < n; i++)
                        foreach (var s in new[] { -1, 1 })
                            rec.Parts.Add(Place.Bolt(doc, ring, fr.P(gap + feb + i * fp, vb + s * g / 2, ft), nrm, Out, d, p.D("fgrip"), p.D("fboltL")).Id);
                    if (welds && !RoundCol)
                    {
                        if (!onEnd) TubeDiaphragm.RingWelds(doc, c, y + ft * nrm.DotProduct(Up), nrm, w => ring, kfp, true, null, rec, notes);
                        // beam side face: the front weld only if it fits in the gap to the beam end
                        TubeDiaphragm.RingWelds(doc, c, y, -nrm, w => w == 0 && kfp >= gap ? null : ring, kfp, true, null, rec, notes);
                    }
                    else if (welds)
                    {
                        double yOut = y + ft * nrm.DotProduct(Up);
                        if (!onEnd) TubeDiaphragm.RoundWelds(doc, c, yOut, nrm, ring, kfp, null, rec);
                        // beam side face: leave out the front part where the weld would reach the beam end (tube closer than kf − g)
                        var gaps = new List<(double, double)>();
                        double dl = kfp - gap, R0 = c.ColRadius;
                        if (dl > 0)
                        {
                            double am = Math.Sqrt(Math.Max(0, R0 * R0 - (R0 - dl) * (R0 - dl))), m0 = TubeDiaphragm.RoundCentre(c);
                            double a1 = Math.Max(m0 - am, webC - fB / 2), a2 = Math.Min(m0 + am, webC + fB / 2);
                            if (a2 > a1) gaps.Add((a1, a2));
                        }
                        TubeDiaphragm.RoundWelds(doc, c, y, -nrm, ring, kfp, gaps, rec);
                    }
                    continue;
                }
                var o = c.Pc + Up * U.Ft(y) + V * U.Ft(v0);
                var f = new LocalFrame { O = o, U = Out, V = V, N = nrm };
                var plate = Place.Plate(doc, c.Beam, f, Lp, W, ft, f.P(WeldedPl ? gap + p.D("fLw") / 2 : gap + feb, vb, 0));
                rec.Parts.Add(plate.Id);
                doc.Regenerate();
                if (sh.lo > 0) Place.Chamfer(doc, plate, f.P(Lp, 0, ft / 2), Out, Lp - sh.x0, sh.lo);
                if (sh.hi > 0) Place.Chamfer(doc, plate, f.P(Lp, W, ft / 2), Out, Lp - sh.x0, sh.hi);
                bool coped = false;
                if (Web && (c.ColR > 0.5 || slope > 0))
                    try { plate.get_Parameter(BuiltInParameter.STRUCTURAL_COPING_DISTANCE)?.Set(0.0); plate.AddCoping((FamilyInstance)c.Column); doc.Regenerate(); coped = true; }
                    catch (Exception ex) { Log.Write("Flange plate coping: " + ex.Message); notes.Add("flange plate not fitted to the column root radius"); }
                if (!WeldedPl)
                for (int i = 0; i < n; i++)
                    foreach (var s in new[] { -1, 1 })
                        rec.Parts.Add(Place.Bolt(doc, plate, f.P(gap + feb + i * fp, vb + s * g / 2, ft), nrm, Out, d, p.D("fgrip"), p.D("fboltL")).Id);
                if (welds)
                    try
                    {
                        double r0 = Web && coped ? c.ColR + less : 0;
                        rec.Parts.Add(Place.Weld(doc, plate, f.P(0, r0, ft), V, nrm, Out, fB - 2 * r0, kfp, site).Id);        // outer face
                        if (kfp < gap) rec.Parts.Add(Place.Weld(doc, plate, f.P(0, r0, 0), V, -nrm, Out, fB - 2 * r0, kfp, site).Id); // under the plate, in the gap
                        if (Web)
                        {
                            // to both column flanges, on the outer face, from the root radius to the flange tips
                            foreach (int e in new[] { 1, -1 })
                            {
                                XYZ On(double x) { double q = slope * (c.ColOutstand - x); return f.P(x, e > 0 ? q : fB - q, ft); }
                                var (dir, sd, len) = BuiltUp.Along(On(r0), On(c.ColOutstand), V * e);
                                rec.Parts.Add(Place.Weld(doc, plate, On(r0), dir, nrm, sd, len, kfp, site).Id);
                            }
                        }
                        if (WeldedPl)
                        {
                            // to the beam flange: along both plate edges and across the plate end (hosted on the beam flange face)
                            int kfb = p.I("kfb"); double Lw = p.D("fLw");
                            bool siteB = p.ContainsKey("weldTypeB") ? p.S("weldTypeB") == "Site" : site; // older connections: one weld type
                            rec.Parts.Add(Place.Weld(doc, c.Beam, f.P(gap, 0, 0), Out, nrm, -V, Lw, kfb, siteB).Id);
                            rec.Parts.Add(Place.Weld(doc, c.Beam, f.P(gap, fB, 0), Out, nrm, V, Lw, kfb, siteB).Id);
                            rec.Parts.Add(Place.Weld(doc, c.Beam, f.P(Lp, 0, 0), V, nrm, Out, fB, kfb, siteB).Id);
                        }
                    }
                    catch (Exception ex) { Log.Write("Flange plate weld: " + ex.Message); notes.Add(ex.Message); }
            }
            if (TubeCol)
            {
                if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
                return main;
            }
            // stiffeners in line with the flange plates; to the web only on the back side (the flange plates stiffen the beam side)
            if (p.B("stiff")) ExtendedEndPlate.Stiffeners(doc, c, p.D("tst"), welds, p.I("kf"), site, rec, notes,
                Web ? -Math.Sign(c.N.DotProduct(c.Col.W)) : 0, (Math.Max(c.tfTop, c.tfBot) + ft) / 2, plan: p);
            if (!Web) ColumnWeb.Build(doc, c, p, welds, p.I("kf"), site, rec, notes);
            if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
            return main;
        }

        public void Restore(Document doc, ConnectionRecord rec) { BeamColumnAnalysis.RestoreBeam(doc, rec); if (TubeCol) TubeTop.Restore(doc, rec); }
    }

    /// <summary>R4 to the column web.</summary>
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

    /// <summary>R7: flange plates welded to the beam flanges (welded R4), to the column flange.</summary>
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

    /// <summary>S1: external diaphragms round a square/rectangular tube; their front pieces are the flange plates bolted to the
    /// beam flanges (R4 code); beam web on the H1 fin plate.</summary>
    public class ExternalDiaphragms : FlangePlates
    {
        public ExternalDiaphragms() : base(false, false, true) { }
        public override string Kind => "BeamColumn.TubeExternalDiaphragms";
        public override string Title => "External diaphragms, bolted flange plates (square tube)";
        public override string Description => "Rigid. Diaphragm rings welded round the tube, bolted to the beam flanges; web on a fin plate.";
        public override Sketch Preview => Sketch.SquareTubeBeam(120)
            .Rect(26, 61, 180, 9, Sketch.Plate, true).Rect(26, 150, 180, 9, Sketch.Plate, true)
            .BoltV(160, 61, 77).BoltV(190, 61, 77).BoltV(160, 159, 143).BoltV(190, 159, 143)
            .Solid(110, 92, 3, 36, Sketch.Ink).Rect(110, 92, 40, 36, Sketch.Plate, true).Dot(136, 102, 4, Sketch.Bolt).Dot(136, 118, 4, Sketch.Bolt);
    }

    /// <summary>C1: external ring diaphragm round a round tube, running on as the flange plates bolted to the beam flanges
    /// (R4/S1 code); beam web on the P1 fin plate.</summary>
    public class ExternalRingRound : FlangePlates
    {
        public ExternalRingRound() : base(false, false, true, true) { }
        public override string Kind => "BeamColumn.RoundExternalRing";
        public override string Title => "External ring diaphragms, bolted flange plates (round tube)";
        public override string Description => "Rigid. Ring diaphragms welded round the tube, bolted to the beam flanges; web on a fin plate.";
        public override Sketch Preview => Sketch.RoundTubeBeam(120)
            .Rect(26, 61, 180, 9, Sketch.Plate, true).Rect(26, 150, 180, 9, Sketch.Plate, true)
            .BoltV(160, 61, 77).BoltV(190, 61, 77).BoltV(160, 159, 143).BoltV(190, 159, 143)
            .Solid(110, 92, 3, 36, Sketch.Ink).Rect(110, 92, 40, 36, Sketch.Plate, true).Dot(136, 102, 4, Sketch.Bolt).Dot(136, 118, 4, Sketch.Bolt);
    }
}
