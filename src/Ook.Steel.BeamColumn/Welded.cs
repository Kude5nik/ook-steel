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
    /// <summary>R3: beam welded to the column flange (rigid). Beam flanges and web welded to the column face, optional erection
    /// fin plate with bolts (the P1 fin plate, same code and checks), column stiffeners opposite the beam flanges (R1 code).
    /// Beam to column: full penetration butt welds, flat seams in the root gap (Pavel 2026-12-22, before that fillet welds).</summary>
    public class WeldedBeam : IConnectionType, IDimViews
    {
        /// <summary>S2: square/rectangular tube column with through diaphragms at the beam flanges; the beam flanges are welded
        /// to the diaphragm edges, the web is bolted to the H1 fin plate (not optional); no stiffeners. The beam end is a + root
        /// gap from the tube face ("gap" = pr + root, used by the fin plate code).</summary>
        protected readonly bool TubeCol;
        /// <summary>C2: round tube column (TubeCol too): square-fronted through diaphragms chamfered to an octagon at the back,
        /// welds all round the tube; web on the P1 fin plate (it supports round columns).</summary>
        protected readonly bool RoundCol;
        /// <summary>T6 on a tube: the column ends at the beam, its cap plate is the top diaphragm.</summary>
        protected readonly bool CapTop;
        readonly FinPlate _fin;
        public WeldedBeam() : this(false) { }
        protected WeldedBeam(bool tube, bool round = false, bool cap = false)
        {
            CapTop = cap; TubeCol = tube || round; RoundCol = round;
            _fin = tube && !round ? new FinPlateToTube() : (FinPlate)new FinPlateToFlange();
            _fin.ButtWeb = !tube && !round;
            _fin.InRigidJoint = true; _fin.PlumbEnd = !TubeCol;
        }
        public virtual string Kind => "BeamColumn.Welded";
        public virtual string Title => "Welded beam to column flange";
        public virtual string Description => "Rigid. Beam flanges and web welded to the column flange, erection fin plate with bolts; column stiffeners.";
        public virtual Sketch Preview => Sketch.ColumnBeam(112.5)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Solid(110, 70, 2.5, 7, Sketch.Ink).Solid(110, 143, 2.5, 7, Sketch.Ink).Solid(110, 82, 2.5, 56, Sketch.Ink)   // flat butt seams: flanges, web
            .Rect(110, 95, 40, 30, Sketch.Plate, true).Dot(136, 104, 4, Sketch.Bolt).Dot(136, 116, 4, Sketch.Bolt);
        public IList<(string, BuiltInCategory)> MemberPrompts => _fin.MemberPrompts;

        public virtual object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            if (RoundCol) BeamColumnAnalysis.RequireRound(c, Title);
            else BeamColumnAnalysis.Require(c, false, TubeCol ? 0.5 : Sloped.Max, 0.5, false, Title, null, TubeCol);
            BuiltUp.Gate(Kind, c);
            if (TubeCol) c.SameLevel = TubeMulti.Neighbours(doc, c).Select(x => x.beam.Id).ToList(); // the diaphragms would clash: warned in the checks
            return c;
        }

        internal List<ColumnPlate> ColumnPlates(BeamColumnCtx ctx, ParamSet p)
        {
            if (TubeCol || !p.B("stiff")) return new List<ColumnPlate>();
            var c = ctx.Plumb(0); double leg = p.B("welds") ? p.D("kfw") : 0;
            return RibPlan.Of(new List<ColumnPlate> { Between.Plate(c, c.yTop, c.tfTop, c.V, p.D("tst"), leg), Between.Plate(c, c.yBot, c.tfBot, -c.V, p.D("tst"), leg) }, p);
        }

        static double Thick(double min) => BeamColumnAnalysis.Thicknesses.Where(t => t >= min - 1e-9).DefaultIfEmpty(BeamColumnAnalysis.Thicknesses.Last()).First();

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var p = _fin.Defaults(doc, ctx);           // erection plate: P1 defaults
            if (TubeCol)
            {
                // the fin plate carries the shear: H1 defaults, beam end a + root gap from the tube face
                double tfm = Math.Max(c.tfTop, c.tfBot), td = Thick(tfm + TubeDiaphragm.ExtraT);
                double pr = TubeDiaphragm.DefaultProjection(c);
                p.Set("pr", pr); p.Set("root", TubeDiaphragm.Root); p.Set("gap", pr + TubeDiaphragm.Root); p["td"] = U.F(td);
                p.Set("erection", true);
                p.Set("kfd", Detailing.DefaultLeg(td, c.ColFaceTf));
                p["weldTypeB"] = "Site";
                p.Set("stiff", false); p["webRf"] = ColumnWeb.None;
                TubeDiaphragm.FitFin(p, c.yTop, c.yBot + Math.Max(TubeDiaphragm.InnerDepth(td, c.tfBot) + p.D("kfd"), c.tfBot + c.r),
                    c.yTop - Math.Max(TubeDiaphragm.InnerDepth(td, c.tfTop) + p.D("kfd"), c.tfTop + c.r), false, 0.6 * c.hb);
                if (!CapTop) TubeTop.Default(doc, c, p);
                Evaluate(ctx, p);
                return p;
            }
            // erection plate at least 0.6 of the beam depth, as many rows as that takes and as fit between the flanges
            double clear = c.hb - c.tfTop - c.tfBot - 2 * c.r, p1 = p.D("p1"), ends = 2 * p.D("e1");
            int fit = Math.Max(2, (int)Math.Floor((clear - ends) / p1 + 1e-6) + 1);
            p.Set("rows", Math.Min(fit, Math.Max(2, (int)Math.Ceiling((0.6 * c.hb - ends) / p1 - 1e-6) + 1)));
            p.Set("gap", TubeDiaphragm.Root);   // root gap of the butt welds
            p.Set("top", Math.Round((c.hb - (ends + (p.I("rows") - 1) * p1)) / 2 * 2) / 2);
            p.Set("erection", true);
            p.Set("stiff", c.Near?.NoStiff != true); p.Set("stiffBy", c.Near?.StiffBy == true); if (c.Near?.Ribs != null) p[RibPlan.Key] = c.Near.Ribs; p["tst"] = U.F(Thick(Math.Max(c.tfTop, c.tfBot)));
            p.Set("kfw", Detailing.DefaultLeg(p.D("tst"), Math.Min(U.Mm(c.Col.Tw), c.ColFaceTf)));
            p["weldTypeB"] = "Site";   // beam welded to the column on site; erection plate and stiffeners in the shop
            p["webRf"] = ColumnWeb.None; p["trf"] = U.F(Thick(U.Mm(c.Col.Tw)));
            Evaluate(ctx, p);
            return p;
        }

        public IList<(string name, Sketch sketch)> DimViews => DimSketches.Welded(TubeCol, RoundCol);

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var keep = new HashSet<string> { "bolt", "rows", "p1", "e1", "eb", "e2", "info_boltL", "tp", "top", "side", "info_H", "info_W", "kf" };
            if (TubeCol)
            {
                var th0 = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
                var T = new List<FieldDef> { new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                    new FieldDef("Diaphragms", "td", "Diaphragm thickness", FieldKind.Choice) { Options = th0, Sym = "td" },
                    new FieldDef("Diaphragms", "pr", "Diaphragm projection beyond the tube") { Sym = "a" },
                    new FieldDef("Diaphragms", "info_dia", "Diaphragm t × length × width", FieldKind.Info),
                    new FieldDef("Beam", "root", "Gap beam end to diaphragm (weld root)") { Sym = "g" } };
                foreach (var f in _fin.Fields(doc, ctx).Where(f => keep.Contains(f.Key))) { f.Group = "Web fin plate"; T.Add(f); }
                if (!CapTop) TubeTop.Field(doc, (BeamColumnCtx)ctx, T, "Diaphragms");
                T.Add(new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool));
                T.Add(new FieldDef("Welds", "kfd", "Weld leg, diaphragms to tube") { Sym = "kfd" });
                T.Add(new FieldDef("Welds", "weldType", "Weld type, fin plate", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } });
                T.Add(new FieldDef("Welds", "weldTypeB", "Weld type, beam flanges", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } });
                return T;
            }
            var L = new List<FieldDef> { new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Beam", "gap", "Gap beam end to column (weld root)") { Sym = "g" } };
            L.Add(new FieldDef("Erection plate", "erection", "Erection fin plate with bolts", FieldKind.Bool));
            foreach (var f in _fin.Fields(doc, ctx).Where(f => keep.Contains(f.Key))) { f.Group = "Erection plate"; f.Needs = new[] { "erection" }; L.Add(f); }
            var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
            L.Add(new FieldDef("Column", "stiff", "Column stiffeners opposite the beam flanges", FieldKind.Bool));
            L.Add(new FieldDef("Column", "tst", "Stiffener thickness", FieldKind.Choice) { Options = th, Sym = "ts" });
            L.Add(new FieldDef("Column", "webRf", "Column web reinforcement", FieldKind.Choice) { Options = ColumnWeb.Options });
            L.Add(new FieldDef("Column", "trf", "Reinforcement thickness", FieldKind.Choice) { Options = th });
            L.Add(new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool));
            L.Add(new FieldDef("Welds", "kfw", "Weld leg, column stiffeners") { Sym = "kf2", Needs = new[] { "stiff" } });
            L.Add(new FieldDef("Welds", "weldType", "Weld type, fin plate and stiffeners", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } });
            L.Add(new FieldDef("Welds", "weldTypeB", "Weld type, beam to column", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } });
            return L;
        }

        public virtual List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = (BeamColumnCtx)ctx;
            if (TubeCol) return EvaluateTube(c, p);
            var L = p.B("erection") ? _fin.Evaluate(ctx, p).Select(k => k.With("Erection plate: ")).ToList() : new List<Check>();
            if (!p.B("erection"))
                p["info_members"] = $"{BeamColumnAnalysis.Members(c)}\nbeam h={U.F(c.hb)}, tw={U.F(c.tw)}";
            Sloped.Note(L, c); p.Set("sloped", Sloped.Is(c));
            if (Sloped.Is(c)) L.Add(new Check(Severity.Info, $"Sloped beam {U.F(c.SlopeDeg)}°: beam end cut parallel to the column face"));
            double gap = p.D("gap"), kfw = p.D("kfw"), tst = p.D("tst"); bool welds = p.B("welds");
            L.Add(Check.Rule(gap <= 10 + 1e-6, Severity.Warning, $"Weld root gap {U.F(gap)} ≤ 10"));
            L.Add(Check.Rule(gap >= 2 - 1e-6, welds ? Severity.Error : Severity.Warning, $"Weld root gap {U.F(gap)} ≥ 2"));
            var v = c.Plumb(0);   // sloped beam: thicknesses in the plane of the column face
            p[WeldButtFamily.SizesKey] = string.Join(";", new[] { v.tfTop, v.tfBot, c.tw }.Select(t => WeldButtFamily.Size(gap, t)).Distinct());
            double bf = 2 * Math.Min(U.Mm(c.Bm.Outer(c.Right)), U.Mm(c.Bm.Outer(-c.Right)));
            double webC = BeamColumnAnalysis.WebCenterRight(c), sgn = c.Right.DotProduct(c.ColA), pc = c.BeamLineOnColA + sgn * webC;
            BeamColumnAnalysis.OnColumnFace(L, c, false, "Beam flanges", pc - bf / 2, pc + bf / 2);
            if (welds)
            {
                if (p.B("stiff")) Detailing.FilletWeld(L, "Stiffener weld", kfw, tst, Math.Min(U.Mm(c.Col.Tw), c.ColFaceTf), 100);
                L.Add(new Check(Severity.Info, "Beam flanges and web to the column: full penetration butt welds, modelled as a flat seam in the root gap (backing bars and web access holes on the drawing)"));
                if (p.B("erection")) L.Add(new Check(Severity.Info, "The erection plate is the backing of the web butt weld: fillet weld to the column on its outer side only"));
            }
            if (p.B("stiff"))
                L.Add(Check.Rule(tst >= Math.Max(c.tfTop, c.tfBot) - 1e-6, Severity.Warning, $"Stiffener t = {U.F(tst)} ≥ beam flange t = {U.F(Math.Max(c.tfTop, c.tfBot))}"));
            else if (p.B("stiffBy")) L.Add(new Check(Severity.Info, "The flange plates of the beam on the other side of the column web work as column stiffeners"));
            else L.Add(new Check(Severity.Warning, "No column stiffeners: check the column web and flange by calculation (EN 1993-1-8 6.2.6)"));
            Between.Stiffeners(L, c, ColumnPlates(c, p)); RibPlan.Evaluate(L, c, p, ColumnPlates(c, p));
            ColumnWeb.Evaluate(L, c, p, p.B("stiff"));
            BuiltUp.Note(L, c);
            return L;
        }

        List<Check> EvaluateTube(BeamColumnCtx c, ParamSet p)
        {
            double pr = p.D("pr"), root = p.D("root", TubeDiaphragm.Root), td = p.D("td"), kfd = p.D("kfd");
            bool welds = p.B("welds");
            p.Set("gap", pr + root); p.Set("erection", true);
            var L = _fin.Evaluate(c, p).Select(k => k.With("Web fin plate: ")).ToList();
            p["info_dia"] = TubeDiaphragm.ThroughInfo(c, td, pr);
            TubeDiaphragm.RootChecks(L, root, welds);
            p[WeldButtFamily.SizesKey] = WeldButtFamily.Size(root, c.tfTop) + ";" + WeldButtFamily.Size(root, c.tfBot);
            TubeDiaphragm.ThroughChecks(L, c, td, pr, Math.Max(c.tfTop, c.tfBot), welds, kfd);
            if (!CapTop && c.Node == null) TubeTop.Evaluate(L, c, p, c.yTop - TubeDiaphragm.InnerDepth(td, c.tfTop));
            // the fin plate stays between the diaphragms (and clear of their welds)
            double m = welds ? kfd : 0, top = p.D("top"), H = p.D("H");
            // the diaphragms are centred on the flanges: their inner faces stand in from the flange inner faces
            double inT = TubeDiaphragm.InnerDepth(td, c.tfTop), inB = TubeDiaphragm.InnerDepth(td, c.tfBot);
            L.Add(Check.Rule(top - inT >= m - 1e-6, Severity.Error, $"Fin plate clears the top diaphragm{(welds ? " weld" : "")}: {U.F(top - inT)} ≥ {U.F(m)}"));
            double below = (c.yTop - top - H) - (c.yBot + inB);
            if (c.Haunch > 0) below = double.MaxValue;   // haunched beam: its diaphragm is lower (TubeMulti checks the levels)
            if (below < double.MaxValue) L.Add(Check.Rule(below >= m - 1e-6, Severity.Error, $"Fin plate clears the bottom diaphragm{(welds ? " weld" : "")}: {U.F(below)} ≥ {U.F(m)}"));
            BuiltUp.Note(L, c);
            return L;
        }

        public void Prepare(Document doc, ParamSet p) => Sloped.Prepare(doc, p);

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var c = (BeamColumnCtx)ctx;
            Evaluate(ctx, p);
            if (TubeCol) return BuildTube(doc, c, p, rec);
            bool welds = p.B("welds"), site = p.S("weldType") == "Site", erection = p.B("erection");
            bool siteB = p.ContainsKey("weldTypeB") ? p.S("weldTypeB") == "Site" : site; // older connections: one weld type
            Element main = null;
            if (erection) main = _fin.Build(doc, ctx, p, rec);       // trims the beam to 'gap' too
            else if (Sloped.Is(c)) BeamColumnAnalysis.TrimBeamPlumb(doc, c, p.D("gap"), rec);
            else BeamColumnAnalysis.TrimBeam(doc, c, p.D("gap"), rec);
            // sloped beam: heights in the plane of the column face
            double gap = p.D("gap"); var cw = c.Plumb(gap / 2);   // welds: heights in the middle of the root gap
            c = c.Plumb(0);

            var notes = new List<string>();
            if (welds)
            {
                var R = cw.Right; var Up = cw.V;
                double zL = -U.Mm(cw.Bm.Outer(-R)), zR = U.Mm(cw.Bm.Outer(R)), wL = BeamColumnAnalysis.WebCenterRight(cw) - cw.tw / 2;
                void W(double y, double z, XYZ dir, XYZ side, double len, double t)
                {
                    if (len < 10) return;
                    try
                    {
                        var w = Place.WeldButt(doc, cw.Column, cw.Pc + Up * U.Ft(y) + R * U.Ft(z), dir, cw.N, side, len, gap, t, siteB);
                        if (w == null) notes.Add("butt weld: the weld family " + WeldButtFamily.Name(WeldButtFamily.Size(gap, t)) + " is not loaded"); else rec.Parts.Add(w.Id);
                    }
                    catch (Exception ex) { Log.Write("Weld: " + ex.Message); notes.Add(ex.Message); }
                }
                // flanges full width, web between the root radii (web access holes there)
                W(cw.yTop, zL, R, -Up, zR - zL, cw.tfTop);
                W(cw.yBot, zL, R, Up, zR - zL, cw.tfBot);
                double w0 = cw.yBot + cw.tfBot + cw.r;
                W(w0, wL, Up, R, cw.yTop - cw.tfTop - cw.r - w0, cw.tw);
            }
            if (p.B("stiff")) ExtendedEndPlate.Stiffeners(doc, c, p.D("tst"), welds, p.I("kfw"), site, rec, notes, hostless: c.PlumbCut, plan: p);
            ColumnWeb.Build(doc, c, p, welds, p.I("kfw"), site, rec, notes);
            if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
            return main ?? (rec.Parts.Count > 0 ? doc.GetElement(rec.Parts[0]) : c.Beam);
        }

        Element BuildTube(Document doc, BeamColumnCtx c, ParamSet p, ConnectionRecord rec)
        {
            if (CapTop)
            {
                double z = U.Mm((c.Pc - c.ColAxisPt).DotProduct(c.Up)) + c.yTop - TubeDiaphragm.InnerDepth(p.D("td"), c.tfTop);
                ColumnTop.Fit(doc, c, z, z, new (XYZ, XYZ, XYZ, bool)[0], rec);
            }
            else if (c.Node == null) TubeTop.Fit(doc, c, p, c.yTop - TubeDiaphragm.InnerDepth(p.D("td"), c.tfTop), rec);
            bool onEnd = CapTop || p.B(TubeTop.Key);
            var main = _fin.Build(doc, c, p, rec);   // trims the beam to a + root gap from the tube face
            bool welds = p.B("welds"), siteB = p.S("weldTypeB") == "Site";
            double pr = p.D("pr"), td = p.D("td"), root = p.D("root", TubeDiaphragm.Root); int kfd = p.I("kfd");
            var notes = new List<string>();
            var (fl, fh) = TubeDiaphragm.Flange(c);
            foreach (var (yIn, yOut, tf, n) in new[] { (c.yTop - TubeDiaphragm.InnerDepth(td, c.tfTop), c.yTop, c.tfTop, c.V), (c.yBot + TubeDiaphragm.InnerDepth(td, c.tfBot), c.yBot, c.tfBot, -c.V) })
            {
                // several beams (S2m/C2m): the diaphragms are shared, made by TubeMulti
                var dia = c.Node != null ? (n.DotProduct(c.V) > 0 ? c.Node.Top : c.Node.Bot) : TubeDiaphragm.Through(doc, c, yIn, n, td, pr, welds, kfd, null, rec, notes, onEnd && n.DotProduct(c.V) > 0);
                // haunched beam (TubeMulti, beams of different depth): the haunch flange is welded to the bottom diaphragm instead
                if (welds && !(c.Haunch > 0 && n.DotProduct(c.V) < 0)) TubeDiaphragm.FlangeToDiaphragm(doc, c, dia, yOut, n, pr, fl, fh, root, tf, siteB, rec, notes);
            }
            if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
            return main;
        }

        /// <summary>A further web fin plate of a tube joint (TubeMulti: below a middle diaphragm): only the plate, its bolts and welds; the beam
        /// end stays where it is.</summary>
        internal void BuildFin(Document doc, BeamColumnCtx c, ParamSet p, ConnectionRecord rec)
        {
            _fin.Evaluate(c, p);   // plate height, grip and bolt length of this beam
            _fin.Build(doc, c, p, rec);
        }
        internal List<Check> EvaluateFin(BeamColumnCtx c, ParamSet p) => _fin.Evaluate(c, p);

        public void Restore(Document doc, ConnectionRecord rec)
        {
            if (TubeCol) BeamColumnAnalysis.UncutColumn(doc, rec);
            BeamColumnAnalysis.RestoreBeam(doc, rec);
            if (CapTop) ColumnTop.Restore(doc, rec); else if (TubeCol) TubeTop.Restore(doc, rec);
        }
    }

    /// <summary>S2: beam welded to through diaphragms of a square/rectangular tube column, web bolted to a fin plate.</summary>
    public class WeldedBeamTube : WeldedBeam
    {
        public WeldedBeamTube() : base(true) { }
        public override string Kind => "BeamColumn.TubeThroughDiaphragms";
        public override string Title => "Welded beam, through diaphragms (square tube)";
        public override string Description => "Rigid. Diaphragms through the tube; beam flanges welded to them, web bolted to a fin plate.";
        public override Sketch Preview => Sketch.SquareTubeBeam(118)
            .Rect(34, 68, 81, 11, Sketch.Plate, true).Rect(34, 141, 81, 11, Sketch.Plate, true)
            .Solid(115, 70, 3.5, 7, Sketch.Ink).Solid(115, 143, 3.5, 7, Sketch.Ink)   // flange butt welds, flat
            .Solid(110, 84, 3, 52, Sketch.Ink).Rect(110, 84, 46, 52, Sketch.Plate, true).Dot(142, 94, 4, Sketch.Bolt).Dot(142, 110, 4, Sketch.Bolt).Dot(142, 126, 4, Sketch.Bolt);
    }

    /// <summary>C2: beam welded to through diaphragms of a round tube column, web bolted to a fin plate.</summary>
    public class WeldedBeamRound : WeldedBeam
    {
        public WeldedBeamRound() : base(false, true) { }
        public override string Kind => "BeamColumn.RoundThroughDiaphragms";
        public override string Title => "Welded beam, through diaphragms (round tube)";
        public override string Description => "Rigid. Diaphragms through the tube; beam flanges welded to them, web bolted to a fin plate.";
        public override Sketch Preview => Sketch.RoundTubeBeam(118)
            .Rect(34, 68, 81, 11, Sketch.Plate, true).Rect(34, 141, 81, 11, Sketch.Plate, true)
            .Solid(115, 70, 3.5, 7, Sketch.Ink).Solid(115, 143, 3.5, 7, Sketch.Ink)   // flange butt welds, flat
            .Solid(110, 84, 3, 52, Sketch.Ink).Rect(110, 84, 46, 52, Sketch.Plate, true).Dot(142, 94, 4, Sketch.Bolt).Dot(142, 110, 4, Sketch.Bolt).Dot(142, 126, 4, Sketch.Bolt);
    }
}
