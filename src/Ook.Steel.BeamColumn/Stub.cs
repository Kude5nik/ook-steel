using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Sketch = Ook.Steel.Core.UI.Sketch;

namespace Ook.Steel.BeamColumn
{
    /// <summary>R6: short welded stub (консоль) on the column flange, made of plates (two flanges and a web of the beam's size),
    /// shop welded to the column; the beam is spliced to the stub on site with two extended end plates bolted together.
    /// Everything about the end plates (bolts, rows, checks, column stiffeners) is R1; the bolts clamp the two end plates
    /// instead of an end plate and the column flange. Beams square to the face in plan. Sloped beam: the stub runs along the beam and is cut
    /// parallel to the column face; the splice plates stand square to the beam.</summary>
    public class StubSplice : ExtendedEndPlate
    {
        public override string Kind => "BeamColumn.StubSplice";
        public override string Title => "Beam stub on column flange, end plate splice";
        public override string Description => "Rigid. Short stub welded to the column flange in the shop; the beam is bolted to it on site with two extended end plates; column stiffeners.";
        public override Sketch Preview => Sketch.ColumnBeam(177)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Rect(110, 77, 55, 66, Sketch.Plate, true, 1).Rect(110, 70, 55, 7, Sketch.Plate, true).Rect(110, 143, 55, 7, Sketch.Plate, true)
            .Solid(165, 56, 6, 108, Sketch.Plate).Rect(165, 56, 6, 108, Sketch.Plate).Solid(171, 56, 6, 108, Sketch.Plate).Rect(171, 56, 6, 108, Sketch.Plate).Line(171, 56, 171, 164, Sketch.Ink, 1)
            .Weld(110, 70, 6, -6).Weld(110, 150, 6, 6).Weld(177, 70, 6, -6).Weld(177, 150, 6, 6)
            .BoltH(165, 177, 63, 3).BoltH(165, 177, 88, 3).BoltH(165, 177, 132, 3).BoltH(165, 177, 157, 3);

        public override object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            BeamColumnAnalysis.Require(c, false, MaxSlope, 0.5, false, Title, null);
            BuiltUp.Gate(Kind, c);
            return c;
        }

        public override IList<(string name, Sketch sketch)> DimViews => DimSketches.StubSplice();
        protected override bool BoltsToColumn => false;
        protected override double OtherT(BeamColumnCtx c, double tp) => tp;
        protected override double Grip(BeamColumnCtx c, ParamSet p) => 2 * p.D("tp");
        /// <summary>The beam end plate sits Ls + tp out from the column face (stub, then the stub end plate).</summary>
        protected override BeamColumnCtx AtPlate(BeamColumnCtx c, ParamSet p) =>
            Sloped.Is(c) ? c.EndOn(StubEnd(c, p) + p.D("tp")) : c.Shifted(p.D("Ls") + p.D("tp"));
        /// <summary>Stub end along the beam line from Pc (mm). Ls is measured along the middle of the beam depth.</summary>
        static double StubEnd(BeamColumnCtx c, ParamSet p) => p.D("Ls") + (c.yTop + c.yBot) / 2 * Sloped.Tan(c);
        /// <summary>The slope shortens the stub at one flange by this much against its middle (mm).</summary>
        protected static double Shorter(BeamColumnCtx c) => c.hb / 2 * Math.Abs(Sloped.Tan(c));
        protected override BeamColumnCtx View(BeamColumnCtx c, double atMm) => c;
        protected override Element PlateHost(BeamColumnCtx c) => Sloped.Is(c) ? null : base.PlateHost(c);
        protected override BeamColumnCtx AtColumn(BeamColumnCtx c) => c.Plumb(0);
        protected override BeamColumnCtx ForColumnWeb(BeamColumnCtx c, ParamSet p) => c.Plumb(0);
        // ---- hooks for S3 (stub on a square tube with through diaphragms) ----
        /// <summary>true: the stub flanges are welded to through diaphragms of a tube column, its web to the tube wall.</summary>
        protected virtual bool OnTube => false;
        /// <summary>Where the stub flanges start, from the column face (mm): 0, or the diaphragm projection.</summary>
        protected virtual double FlangeStart(ParamSet p) => 0;
        /// <summary>Column-side parts built before the stub (S3: through diaphragms); returns the plates the stub flanges are welded to.</summary>
        protected virtual (Element top, Element bot) BuildColumnSide(Document doc, BeamColumnCtx c, ParamSet p, ConnectionRecord rec, List<string> notes) => (null, null);
        /// <summary>Where the stub web starts, from the column face plane (mm): 0, or behind it on a round tube (the web end touches
        /// the tube; the other web face is WebBevel off the tube, filled by the weld).</summary>
        internal static double WebStart(BeamColumnCtx c, double tws) => -WebDepths(c, tws).min;
        protected static double WebBevel(BeamColumnCtx c, double tws) { var (mn, mx) = WebDepths(c, tws); return mx - mn; }
        static (double min, double max) WebDepths(BeamColumnCtx c, double tws)
        {
            if (!c.Round) return (0, 0);
            double webC = BeamColumnAnalysis.WebCenterRight(c), s = c.Right.DotProduct(c.ColA) >= 0 ? 1 : -1;
            double a1 = c.BeamLineOnColA + s * (webC - tws / 2), a2 = c.BeamLineOnColA + s * (webC + tws / 2);
            double d1 = BeamColumnAnalysis.TubeDepth(c, a1), d2 = BeamColumnAnalysis.TubeDepth(c, a2);
            return (a1 * a2 <= 0 ? 0 : Math.Min(d1, d2), Math.Max(d1, d2));
        }

        public override ParamSet Defaults(Document doc, object ctx)
        {
            var p = base.Defaults(doc, ctx);
            var c = (BeamColumnCtx)ctx;
            p["tfs"] = U.F(Thick(Math.Max(c.tfTop, c.tfBot))); p["tws"] = U.F(Thick(c.tw));
            if (!OnTube)   // stub welded to the column face: legs also meet the DBN minimum for the column flange
            {
                // but not above 1.2·t of the beam flange and web, which get the same welds on their end plate
                p.Set("kff", FitLeg(Math.Max(p.D("kff"), Detailing.DefaultLeg(p.D("tfs"), c.ColFaceTf)), Math.Min(c.tfTop, c.tfBot), InnerRun(c)));
                p.Set("kfw", FitLeg(Math.Max(p.D("kfw"), Detailing.DefaultLeg(p.D("tws"), c.ColFaceTf)), c.tw, 999));
            }
            p.Set("Ls", Math.Max(500, Math.Ceiling((p.D("boltL") + 30 + Shorter(c)) / 50) * 50));
            Evaluate(ctx, p);
            return p;
        }

        public override List<FieldDef> Fields(Document doc, object ctx)
        {
            var L = base.Fields(doc, ctx);
            var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
            L.InsertRange(1, new[]
            {
                new FieldDef("Stub", "Ls", "Stub length from the column face") { Sym = "Ls" },
                new FieldDef("Stub", "tfs", "Stub flange thickness", FieldKind.Choice) { Options = th, Sym = "tfs" },
                new FieldDef("Stub", "tws", "Stub web thickness", FieldKind.Choice) { Options = th, Sym = "tws" },
                new FieldDef("Stub", "info_stub", "Stub plates: 2 flanges + web (t × width × length)", FieldKind.Info),
            });
            var tp = L.FirstOrDefault(f => f.Key == "tp"); if (tp != null) tp.Label = "End plate thickness (both plates)";
            return L;
        }

        public override List<Check> Evaluate(object ctx, ParamSet p)
        {
            var L = base.Evaluate(ctx, p);
            if (!p.ContainsKey("Ls")) return L; // first pass from the base defaults
            var c = (BeamColumnCtx)ctx;
            double Ls = p.D("Ls"), tfs = p.D("tfs"), tws = p.D("tws"), boltL = p.D("boltL"), kff = p.D("kff"), kfw = p.D("kfw");
            bool welds = p.B("welds");
            double bf = HalfL(c) + HalfR(c), hw = c.hb - 2 * tfs;
            p["info_stub"] = $"2 × ({U.F(tfs)} × {U.F(bf)} × {U.F(Ls)}) + {U.F(tws)} × {U.F(hw)} × {U.F(Ls)}";

            L.Add(Check.Rule(Ls - Shorter(c) >= boltL + 30 - 1e-6, Severity.Warning, $"Room to put the bolts in from the stub side: Ls {U.F(Ls - Shorter(c))} ≥ bolt length + 30 = {U.F(boltL + 30)}"));
            if (Sloped.Is(c)) L.Add(new Check(Severity.Info, $"Sloped beam {U.F(c.SlopeDeg)}°: the stub runs along the beam, its end at the column is cut parallel to the face; the splice plates stand square to the beam"));
            L.Add(Check.Rule(Ls <= 1500 + 1e-6, Severity.Warning, $"Stub length {U.F(Ls)} ≤ 1500 (longer stubs: check transport of the column)"));
            L.Add(Check.Rule(tfs >= Math.Max(c.tfTop, c.tfBot) - 1e-6, Severity.Warning, $"Stub flange t = {U.F(tfs)} ≥ beam flange t = {U.F(Math.Max(c.tfTop, c.tfBot))}"));
            L.Add(Check.Rule(tws >= c.tw - 1e-6, Severity.Warning, $"Stub web t = {U.F(tws)} ≥ beam web t = {U.F(c.tw)}"));
            L.Add(Check.Rule(hw >= 50, Severity.Error, $"Stub web width {U.F(hw)} ≥ 50"));
            double sgn = c.Right.DotProduct(c.ColA);
            double a1 = c.BeamLineOnColA - sgn * HalfL(c), a2 = c.BeamLineOnColA + sgn * HalfR(c);
            if (!OnTube) BeamColumnAnalysis.OnColumnFace(L, c, false, "Stub", Math.Min(a1, a2), Math.Max(a1, a2));
            if (welds)
            {
                if (!OnTube) Detailing.FilletWeld(L, "Stub flange to column weld", kff, tfs, c.ColFaceTf, bf);
                Detailing.FilletWeld(L, "Stub web to column weld", kfw, tws, c.ColFaceTf, hw);
                Detailing.FilletWeld(L, "Stub web to flange weld", kfw, tws, tfs, Ls);
            }
            L.Add(new Check(Severity.Info, "Stub welded to the column in the shop; the beam is bolted to the stub on site"));
            return L;
        }

        protected override void BuildExtra(Document doc, BeamColumnCtx c, BeamColumnCtx c0, ParamSet p, ConnectionRecord rec, FamilyInstance plate, List<string> notes)
        {
            double Ls = p.D("Ls"), tp = p.D("tp"), tfs = p.D("tfs"), tws = p.D("tws"), H = p.D("H"), B = p.D("B");
            int kff = p.I("kff"), kfw = p.I("kfw"); bool welds = p.B("welds");
            var N = -c.O; var Uv = c.Right; var Up = c.V;
            double webC = BeamColumnAnalysis.WebCenterRight(c), hL = HalfL(c), bf = hL + HalfR(c), hw = c.hb - 2 * tfs;
            double yPB = PlateBottom(c, p), xs = FlangeStart(p);
            // sloped beam: u along the beam; AtFace = u of a point x off the column face (horizontally) at the level y
            bool sl = Sloped.Is(c); double tan = Sloped.Tan(c), cos = Sloped.Cos(c), uS = StubEnd(c, p);
            double AtFace(double x, double y) => x / cos + y * tan;
            // start of a stub plate between two levels: at the face, or (sloped) far enough back for a cut along the face, whole length
            double Start(double x, double y0, double y1) => sl ? uS - Math.Ceiling(uS - Math.Min(AtFace(x, y0), AtFace(x, y1)) + Sloped.Spare) : x;
            var (diaTop, diaBot) = BuildColumnSide(doc, c, p, rec, notes);
            Element Add(Func<Element> make, string what)
            {
                try { var e = make(); rec.Parts.Add(e.Id); return e; }
                catch (Exception ex) { Log.Write("Stub " + what + ": " + ex); notes.Add(what + ": " + ex.Message); return null; }
            }

            // stub end plate: same size as the beam end plate, its outer face touches the beam end plate
            var fe = new LocalFrame { O = c.Pc + N * U.Ft(uS + tp) + Up * U.Ft(yPB) + Uv * U.Ft(webC - B / 2), U = Uv, V = Up, N = -N };
            var endPl = Add(() => Place.Plate(doc, c.Round || sl ? null : c.Column, fe, B, H, tp, fe.P(B / 2, H / 2, 0)).As(PartRole.End), "end plate");   // a round tube has no planar face
            // flanges (thickness into the stub from the beam flange outer faces) and the web
            // (on a tube the flanges start at the diaphragm edge, xs from the tube face)
            double ut = Start(xs, c.yTop, c.yTop - tfs), ub = Start(xs, c.yBot, c.yBot + tfs);
            var ft = new LocalFrame { O = c.Pc + N * U.Ft(ut) + Uv * U.Ft(-hL) + Up * U.Ft(c.yTop), U = N, V = Uv, N = -Up };
            var fb = new LocalFrame { O = c.Pc + N * U.Ft(ub) + Uv * U.Ft(-hL) + Up * U.Ft(c.yBot), U = N, V = Uv, N = Up };
            double x0 = WebStart(c, tws);   // 0, or behind the face plane on a round tube
            double uw = Start(x0, c.yTop - tfs, c.yBot + tfs);
            var fw = new LocalFrame { O = c.Pc + N * U.Ft(uw) + Uv * U.Ft(webC - tws / 2) + Up * U.Ft(c.yBot + tfs), U = N, V = Up, N = Uv };
            var top = Add(() => Place.Plate(doc, c.Beam, ft, uS - ut, bf, tfs, ft.P((uS - ut) / 2, bf / 2, 0)).As(PartRole.Haunch), "top flange");
            var bot = Add(() => Place.Plate(doc, c.Beam, fb, uS - ub, bf, tfs, fb.P((uS - ub) / 2, bf / 2, 0)).As(PartRole.Haunch), "bottom flange");
            var web = Add(() => Place.Plate(doc, c.Beam, fw, uS - uw, hw, tws, fw.P((uS - uw) / 2, hw / 2, 0)).As(PartRole.Haunch), "web");
            doc.Regenerate();
            // tube: web access holes at the flange butt welds; they also clear the diaphragms, which stand in from the stub flanges.
            // None at the bottom of a haunched stub: no diaphragm there, the web goes on down (TubeMulti)
            double hx = 0, hy = 0; bool holeBot = OnTube && c.Haunch <= 0;
            if (OnTube && web is FamilyInstance wi)
            {
                hx = (xs - x0) / cos + 20; hy = Math.Min(30, Math.Floor(hw / 3));
                foreach (var y in holeBot ? new[] { hw, 0 } : new[] { hw })
                    try
                    {
                        // sloped: the hole starts at the cut edge, d in from the corner of the rectangle; its line is run on to that corner's sides
                        double d = AtFace(x0, c.yBot + tfs + y) - uw, sg = y > 0 ? 1 : -1;
                        Place.Chamfer(doc, wi, fw.P(0, y, tws / 2), N, d + hx, (d + hx) * hy / (hx + sg * hy * tan));
                    }
                    catch (Exception ex) { Log.Write("Stub web access hole: " + ex.Message); notes.Add("web access hole: " + ex.Message); }
            }
            if (sl)
                foreach (var (e, x, what) in new[] { (top, xs, "Stub top flange"), (bot, xs, "Stub bottom flange"), (web, x0, "Stub web") })
                    if (e != null) Sloped.CutAtFace(doc, c, e, x, what);
            if (!welds) return;

            void Weld(Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double len, int leg)
            {
                if (host == null || len < 10) return;
                try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, len, leg, false).Id); }
                catch (Exception ex) { Log.Write("Stub weld: " + ex.Message); notes.Add(ex.Message); }
            }
            // stub to the column flange (shop): flanges outside full width, inside each side of the web; web both sides
            // x: along the beam from the column face at the level y
            XYZ At(double u, double y, double x = 0) => c.Pc + Uv * U.Ft(u) + Up * U.Ft(y) + N * U.Ft(x + y * tan);
            var Nc = sl ? c.N : N; var Uc = sl ? c.Up : Up;   // column face and axis
            double wl = webC - tws / 2, wr = webC + tws / 2;
            // welded section, no root radius: welds in the same corner stop short of each other by the larger leg (no overlap)
            double rr = Math.Max(kff, kfw);
            if (OnTube)
            {
                // sloped: levels at the diaphragm edge
                var cd = c.Plumb(xs); double tfv = tfs / cos;
                // flanges butt welded to the diaphragm edges over the root gap
                double pr = p.D("pr"), root = xs - pr;
                TubeDiaphragm.FlangeToDiaphragm(doc, cd, diaTop, cd.yTop, cd.V, pr, -hL, bf - hL, root, tfv, false, rec, notes);
                if (c.Haunch <= 0) TubeDiaphragm.FlangeToDiaphragm(doc, cd, diaBot, cd.yBot, -cd.V, pr, -hL, bf - hL, root, tfv, false, rec, notes); // haunched (TubeMulti): the haunch flange is welded instead
            }
            else
            {
                // a weld on the side a sloped flange leans toward is lifted by leg·tan (as in PlateWelds)
                void FlangeWeld(double u, double y, int s, double len) =>
                    Weld(c.Column, At(u, y) + Uc * U.Ft(s * Math.Max(0, s * tan * kff)), Uv, Nc, Uc * s, len, kff);
                FlangeWeld(-hL, c.yTop, 1, bf);
                FlangeWeld(-hL, c.yBot, -1, bf);
                FlangeWeld(-hL, c.yTop - tfs, -1, wl - rr + hL); FlangeWeld(wr + rr, c.yTop - tfs, -1, bf - hL - wr - rr);
                FlangeWeld(-hL, c.yBot + tfs, 1, wl - rr + hL); FlangeWeld(wr + rr, c.yBot + tfs, 1, bf - hL - wr - rr);
            }
            double w0 = holeBot ? Math.Max(rr, hy + 1) : rr, w1 = OnTube ? Math.Max(rr, hy + 1) : rr;   // from the bottom / top edge of the web
            double lean = kfw * Math.Abs(tan), lw = (hw - w0 - w1) / cos - 2 * lean; var liftW = Uc * U.Ft(lean);
            if (c.Round)
            {
                // round tube: no flat column face, the web welds are hosted on the web faces at its end (as the P1 fin plate)
                Weld(web, At(wl, c.yBot + tfs + w0, x0 / cos) + liftW, Uc, -Uv, Nc, lw, kfw);
                Weld(web, At(wr, c.yBot + tfs + w0, x0 / cos) + liftW, Uc, Uv, Nc, lw, kfw);
            }
            else
            {
                Weld(c.Column, At(wl, c.yBot + tfs + w0) + liftW, Uc, Nc, -Uv, lw, kfw);
                Weld(c.Column, At(wr, c.yBot + tfs + w0) + liftW, Uc, Nc, Uv, lw, kfw);
            }
            // web to flanges along the stub, both sides
            foreach (var (u, n) in new[] { (wl, -Uv), (wr, Uv) })
            {
                double rs = sl ? rr * (1 + Math.Abs(Sloped.Sin(c))) / cos : rr, xt = OnTube ? x0 / cos + hx + 1 : rs, xb = OnTube ? (holeBot ? x0 / cos + hx : xs) + 1 : rs;   // clear of the access holes and the root gap
                Weld(web, At(u, c.yTop - tfs, xt), N, n, -Up, uS - (c.yTop - tfs) * tan - rr - xt, kfw);
                Weld(web, At(u, c.yBot + tfs, xb), N, n, Up, uS - (c.yBot + tfs) * tan - rr - xb, kfw);
            }
            // stub to its end plate: the same welds as the beam to its end plate
            if (endPl != null)
                PlateWelds(doc, c.WithSection(tfs, tws, rr), p, endPl, fe, B, yPB, 0, 0, rec, notes, true);
        }
    }

    /// <summary>S3: R6 on a square/rectangular tube column. Through diaphragms centred on the stub flanges (6 mm thicker); the stub flanges are butt welded to the diaphragm edges, the stub web to the tube wall;
    /// the beam is spliced to the stub on site with two extended end plates (R1/R6 code). No column stiffeners.</summary>
    public class StubSpliceTube : StubSplice
    {
        /// <summary>C3: round tube column (StubSpliceRound).</summary>
        protected virtual bool RoundCol => false;
        public override string Kind => "BeamColumn.TubeStubSplice";
        public override string Title => "Beam stub on square tube, end plate splice";
        public override string Description => "Rigid. Stub welded to through diaphragms of the tube in the shop; beam bolted to it on site with two end plates.";
        public override Sketch Preview => Sketch.SquareTubeBeam(186)
            .Rect(110, 77, 60, 66, Sketch.Plate, true).Rect(116, 70, 54, 7, Sketch.Plate, true).Rect(116, 143, 54, 7, Sketch.Plate, true)
            .Rect(34, 68, 80, 11, Sketch.Plate, true).Rect(34, 141, 80, 11, Sketch.Plate, true).Solid(114, 70, 3.5, 7, Sketch.Ink).Solid(114, 143, 3.5, 7, Sketch.Ink)   // stub flanges butted to the diaphragm edges
            .Solid(170, 40, 8, 140, Sketch.Plate).Solid(178, 40, 8, 140, Sketch.Plate).Line(178, 40, 178, 180, Sketch.Ink, 1)
            .BoltH(186, 170, 55).BoltH(186, 170, 92).BoltH(186, 170, 128).BoltH(186, 170, 165)
            .Weld(170, 70, -6, -6).Weld(170, 150, -6, 6).Weld(186, 70, 6, -6).Weld(186, 150, 6, 6);

        public override object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            if (RoundCol) BeamColumnAnalysis.RequireRound(c, Title, MaxSlope);
            else BeamColumnAnalysis.Require(c, false, MaxSlope, 0.5, false, Title, null, true);
            BuiltUp.Gate(Kind, c);
            if (true) c.SameLevel = TubeMulti.Neighbours(doc, c).Select(x => x.beam.Id).ToList(); // the diaphragms would clash: warned in the checks
            return c;
        }

        protected override bool OnTube => true;
        protected override bool ColumnStiffening => false;
        protected override double FlangeStart(ParamSet p) => p.D("pr") + p.D("root", TubeDiaphragm.Root);
        public override IList<(string name, Sketch sketch)> DimViews => DimSketches.StubSplice(true, RoundCol);

        public override ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var p = base.Defaults(doc, ctx);
            double td = Thick(p.D("tfs") + TubeDiaphragm.ExtraT);
            double pr = TubeDiaphragm.DefaultProjection(c);
            p.Set("Ls", p.D("Ls") + pr - 25);   // the splice moves out with the diaphragm edge
            p.Set("pr", pr); p.Set("root", TubeDiaphragm.Root); p["td"] = U.F(td); p.Set("kfd", Detailing.DefaultLeg(td, c.ColFaceTf));
            p.Set("stiff", false); p["webRf"] = ColumnWeb.None;
            TubeTop.Default(doc, c, p);
            Evaluate(ctx, p);
            return p;
        }

        public override List<FieldDef> Fields(Document doc, object ctx)
        {
            var drop = new HashSet<string> { "stiff", "tst", "webRf", "trf" };
            var L = base.Fields(doc, ctx).Where(f => !drop.Contains(f.Key)).ToList();
            var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
            int i = L.FindIndex(f => f.Key == "info_stub") + 1;
            L.InsertRange(i, new[]
            {
                new FieldDef("Diaphragms", "td", "Diaphragm thickness", FieldKind.Choice) { Options = th, Sym = "td" },
                new FieldDef("Diaphragms", "pr", "Diaphragm projection beyond the tube") { Sym = "a" },
                new FieldDef("Diaphragms", "root", "Gap stub flange to diaphragm (weld root)") { Sym = "g" },
                new FieldDef("Diaphragms", "info_dia", "Diaphragm t × length × width", FieldKind.Info),
            });
            TubeTop.Field(doc, (BeamColumnCtx)ctx, L, "Diaphragms");
            int w = L.FindIndex(f => f.Key == "kfw") + 1;
            L.Insert(w, new FieldDef("Welds", "kfd", "Weld leg, diaphragms to tube") { Sym = "kfd" });
            var ls = L.FirstOrDefault(f => f.Key == "Ls"); if (ls != null) ls.Label = "Stub length from the tube face";
            return L;
        }

        public override List<Check> Evaluate(object ctx, ParamSet p)
        {
            var L = base.Evaluate(ctx, p);
            if (!p.ContainsKey("pr")) return L; // first pass from the base defaults
            var c = (BeamColumnCtx)ctx;
            double pr = p.D("pr"), root = p.D("root", TubeDiaphragm.Root), td = p.D("td"), tfs = p.D("tfs"), tws = p.D("tws"), Ls = p.D("Ls"), kfd = p.D("kfd"), kfw = p.D("kfw");
            bool welds = p.B("welds");
            p["info_dia"] = TubeDiaphragm.ThroughInfo(c, td, pr);
            TubeDiaphragm.ThroughChecks(L, c, td, pr, tfs, welds, kfd);
            if (c.Node == null) { var v = c.Plumb(FlangeStart(p)); TubeTop.Evaluate(L, v, p, v.yTop - TubeDiaphragm.InnerDepth(td, tfs * v.PlumbK)); }
            TubeDiaphragm.RootChecks(L, root, welds);
            p[Ook.Steel.Core.Families.WeldButtFamily.SizesKey] = Ook.Steel.Core.Families.WeldButtFamily.Size(root, tfs / Sloped.Cos(c));
            L.Add(Check.Rule(Ls - Shorter(c) - (pr + root) / Sloped.Cos(c) >= 100 - 1e-6, Severity.Error, $"Stub flange beyond the diaphragm: Ls − a − g = {U.F(Ls - Shorter(c) - (pr + root) / Sloped.Cos(c))} ≥ 100"));
            double webC = BeamColumnAnalysis.WebCenterRight(c), s = c.Right.DotProduct(c.ColA) >= 0 ? 1 : -1;
            double wa = c.BeamLineOnColA + s * webC;
            if (c.Round)
            {
                BeamColumnAnalysis.OnTube(L, c, "Stub web" + (welds ? " + welds" : ""), webC - tws / 2 - (welds ? kfw : 0), webC + tws / 2 + (welds ? kfw : 0), 30);
                double bev = WebBevel(c, tws);
                if (bev > 0.5) L.Add(Check.Rule(bev <= 3 + 1e-6, Severity.Warning, $"Stub web end on the tube: gap {U.F(bev)} at one face ≤ 3 (beam line off the tube centre: shape the web end)"));
            }
            else BeamColumnAnalysis.OnColumnFace(L, c, false, "Stub web" + (welds ? " + welds" : ""), wa - tws / 2 - (welds ? kfw : 0), wa + tws / 2 + (welds ? kfw : 0));
            return L;
        }

        protected override (Element top, Element bot) BuildColumnSide(Document doc, BeamColumnCtx c, ParamSet p, ConnectionRecord rec, List<string> notes)
        {
            if (c.Node != null) return (c.Node.Top, c.Node.Bot); // several beams (S3m/C3m): shared diaphragms made by TubeMulti
            double pr = p.D("pr"), td = p.D("td"), tfs = p.D("tfs"), tws = p.D("tws");
            bool welds = p.B("welds"); int kfd = p.I("kfd");
            // the stub web meets the tube between the diaphragms: the tube welds on the beam side stop short of it (no overlap
            // with the web welds)
            double webC = BeamColumnAnalysis.WebCenterRight(c), rr = Math.Max(Math.Max(p.D("kff"), p.D("kfw")), kfd) + 1;
            var gaps = new List<(double, double)> { (webC - tws / 2 - rr, webC + tws / 2 + rr) };
            c = c.Plumb(FlangeStart(p)); tfs *= c.PlumbK;   // sloped stub: levels where its flanges meet the diaphragm edges
            double yTop = c.yTop - TubeDiaphragm.InnerDepth(td, tfs); TubeTop.Fit(doc, c, p, yTop, rec);
            var top = TubeDiaphragm.Through(doc, c, yTop, c.V, td, pr, welds, kfd, gaps, rec, notes, p.B(TubeTop.Key));
            var bot = TubeDiaphragm.Through(doc, c, c.yBot + TubeDiaphragm.InnerDepth(td, tfs), -c.V, td, pr, welds, kfd, gaps, rec, notes);
            return (top, bot);
        }

        public override void Restore(Document doc, ConnectionRecord rec)
        {
            BeamColumnAnalysis.UncutColumn(doc, rec);
            base.Restore(doc, rec);
            TubeTop.Restore(doc, rec);
        }
    }

    /// <summary>C3: R6/S3 on a round tube column: stub on square-fronted through diaphragms (octagonal at the back), welds all
    /// round the tube, the stub web welded to the tube between them; beam spliced to the stub with two end plates.</summary>
    public class StubSpliceRound : StubSpliceTube
    {
        protected override bool RoundCol => true;
        public override string Kind => "BeamColumn.RoundStubSplice";
        public override string Title => "Beam stub on round tube, end plate splice";
        public override string Description => "Rigid. Stub welded to through diaphragms of the round tube in the shop; beam bolted to it on site with two end plates.";
        public override Sketch Preview => Sketch.RoundTubeBeam(186)
            .Rect(110, 77, 60, 66, Sketch.Plate, true).Rect(116, 70, 54, 7, Sketch.Plate, true).Rect(116, 143, 54, 7, Sketch.Plate, true)
            .Rect(34, 68, 80, 11, Sketch.Plate, true).Rect(34, 141, 80, 11, Sketch.Plate, true).Solid(114, 70, 3.5, 7, Sketch.Ink).Solid(114, 143, 3.5, 7, Sketch.Ink)   // stub flanges butted to the diaphragm edges
            .Solid(170, 40, 8, 140, Sketch.Plate).Solid(178, 40, 8, 140, Sketch.Plate).Line(178, 40, 178, 180, Sketch.Ink, 1)
            .BoltH(186, 170, 55).BoltH(186, 170, 92).BoltH(186, 170, 128).BoltH(186, 170, 165)
            .Weld(170, 70, -6, -6).Weld(170, 150, -6, 6).Weld(186, 70, 6, -6).Weld(186, 150, 6, 6);
    }
}
