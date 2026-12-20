using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;
using Sketch = Ook.Steel.Core.UI.Sketch;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Ж6: short welded stub (консоль) on the column flange, made of plates (two flanges and a web of the beam's size),
    /// shop welded to the column; the beam is spliced to the stub on site with two extended end plates bolted together.
    /// Everything about the end plates (bolts, rows, checks, column stiffeners) is Ж1; the bolts clamp the two end plates
    /// instead of an end plate and the column flange. Square horizontal beams only.</summary>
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
            BeamColumnAnalysis.Require(c, false, 0.5, 0.5, false, Title, null);
            return c;
        }

        public override IList<(string name, Sketch sketch)> DimViews => DimSketches.StubSplice();
        protected override bool BoltsToColumn => false;
        protected override double Grip(BeamColumnCtx c, ParamSet p) => 2 * p.D("tp");
        /// <summary>The beam end plate sits Ls + tp out from the column face (stub, then the stub end plate).</summary>
        protected override BeamColumnCtx AtPlate(BeamColumnCtx c, ParamSet p) => c.Shifted(p.D("Ls") + p.D("tp"));

        public override ParamSet Defaults(Document doc, object ctx)
        {
            var p = base.Defaults(doc, ctx);
            var c = (BeamColumnCtx)ctx;
            p["tfs"] = U.F(Thick(Math.Max(c.tfTop, c.tfBot))); p["tws"] = U.F(Thick(c.tw));
            p.Set("Ls", Math.Max(500, Math.Ceiling((p.D("boltL") + 30) / 50) * 50));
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
                new FieldDef("Stub", "info_stub", "Stub plates: 2 flanges + web (t × b × L)", FieldKind.Info),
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

            L.Add(Check.Rule(Ls >= boltL + 30 - 1e-6, Severity.Warning, $"Room to put the bolts in from the stub side: Ls {U.F(Ls)} ≥ bolt length + 30 = {U.F(boltL + 30)}"));
            L.Add(Check.Rule(Ls <= 1500 + 1e-6, Severity.Warning, $"Stub length {U.F(Ls)} ≤ 1500 (longer stubs: check transport of the column)"));
            L.Add(Check.Rule(tfs >= Math.Max(c.tfTop, c.tfBot) - 1e-6, Severity.Warning, $"Stub flange t = {U.F(tfs)} ≥ beam flange t = {U.F(Math.Max(c.tfTop, c.tfBot))}"));
            L.Add(Check.Rule(tws >= c.tw - 1e-6, Severity.Warning, $"Stub web t = {U.F(tws)} ≥ beam web t = {U.F(c.tw)}"));
            L.Add(Check.Rule(hw >= 50, Severity.Error, $"Stub web height {U.F(hw)} ≥ 50"));
            double sgn = c.Right.DotProduct(c.ColA);
            double a1 = c.BeamLineOnColA - sgn * HalfL(c), a2 = c.BeamLineOnColA + sgn * HalfR(c);
            BeamColumnAnalysis.OnColumnFace(L, c, false, "Stub", Math.Min(a1, a2), Math.Max(a1, a2));
            if (welds)
            {
                Detailing.FilletWeld(L, "Stub flange to column weld", kff, Math.Min(tfs, c.ColFaceTf), (bf - tws) / 2);
                Detailing.FilletWeld(L, "Stub web to column weld", kfw, Math.Min(tws, c.ColFaceTf), hw);
                Detailing.FilletWeld(L, "Stub web to flange weld", kfw, Math.Min(tws, tfs), Ls);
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
            double yPB = PlateBottom(c, p);
            Element Add(Func<Element> make, string what)
            {
                try { var e = make(); rec.Parts.Add(e.Id); return e; }
                catch (Exception ex) { Log.Write("Stub " + what + ": " + ex); notes.Add(what + ": " + ex.Message); return null; }
            }

            // stub end plate: same size as the beam end plate, its outer face touches the beam end plate
            var fe = new LocalFrame { O = c.Pc + N * U.Ft(Ls + tp) + Up * U.Ft(yPB) + Uv * U.Ft(webC - B / 2), U = Uv, V = Up, N = -N };
            var endPl = Add(() => Place.Plate(doc, c.Column, fe, B, H, tp, fe.P(B / 2, H / 2, 0)), "end plate");
            // flanges (thickness into the stub from the beam flange outer faces) and the web
            var ft = new LocalFrame { O = c.Pc + Uv * U.Ft(-hL) + Up * U.Ft(c.yTop), U = N, V = Uv, N = -Up };
            var fb = new LocalFrame { O = c.Pc + Uv * U.Ft(-hL) + Up * U.Ft(c.yBot), U = N, V = Uv, N = Up };
            var fw = new LocalFrame { O = c.Pc + Uv * U.Ft(webC - tws / 2) + Up * U.Ft(c.yBot + tfs), U = N, V = Up, N = Uv };
            var top = Add(() => Place.Plate(doc, c.Beam, ft, Ls, bf, tfs, ft.P(Ls / 2, bf / 2, 0)), "top flange");
            var bot = Add(() => Place.Plate(doc, c.Beam, fb, Ls, bf, tfs, fb.P(Ls / 2, bf / 2, 0)), "bottom flange");
            var web = Add(() => Place.Plate(doc, c.Beam, fw, Ls, hw, tws, fw.P(Ls / 2, hw / 2, 0)), "web");
            doc.Regenerate();
            if (!welds) return;

            void Weld(Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double len, int leg)
            {
                if (host == null || len < 10) return;
                try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, len, leg, false).Id); }
                catch (Exception ex) { Log.Write("Stub weld: " + ex.Message); notes.Add(ex.Message); }
            }
            // stub to the column flange (shop): flanges outside full width, inside each side of the web; web both sides
            XYZ At(double u, double y, double x = 0) => c.Pc + Uv * U.Ft(u) + Up * U.Ft(y) + N * U.Ft(x);
            double wl = webC - tws / 2, wr = webC + tws / 2;
            // welded section, no root radius: welds in the same corner stop short of each other by the larger leg (no overlap)
            double rr = Math.Max(kff, kfw);
            Weld(c.Column, At(-hL, c.yTop), Uv, N, Up, bf, kff);
            Weld(c.Column, At(-hL, c.yBot), Uv, N, -Up, bf, kff);
            Weld(c.Column, At(-hL, c.yTop - tfs), Uv, N, -Up, wl - rr + hL, kff);
            Weld(c.Column, At(wr + rr, c.yTop - tfs), Uv, N, -Up, bf - hL - wr - rr, kff);
            Weld(c.Column, At(-hL, c.yBot + tfs), Uv, N, Up, wl - rr + hL, kff);
            Weld(c.Column, At(wr + rr, c.yBot + tfs), Uv, N, Up, bf - hL - wr - rr, kff);
            Weld(c.Column, At(wl, c.yBot + tfs + rr), Up, N, -Uv, hw - 2 * rr, kfw);
            Weld(c.Column, At(wr, c.yBot + tfs + rr), Up, N, Uv, hw - 2 * rr, kfw);
            // web to flanges along the stub, both sides
            foreach (var (u, n) in new[] { (wl, -Uv), (wr, Uv) })
            {
                Weld(web, At(u, c.yTop - tfs, rr), N, n, -Up, Ls - 2 * rr, kfw);
                Weld(web, At(u, c.yBot + tfs, rr), N, n, Up, Ls - 2 * rr, kfw);
            }
            // stub to its end plate: the same welds as the beam to its end plate
            if (endPl != null)
                PlateWelds(doc, c.WithSection(tfs, tws, rr), p, endPl, fe, B, yPB, 0, 0, rec, notes, true);
        }
    }
}
