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
    /// <summary>R5: haunched extended end plate (portal frame eaves). As R1, plus a welded haunch under the beam: a triangular web
    /// plate in the beam web plane and an inclined flange plate; the end plate runs down to the haunch flange, with bolt rows
    /// down to it. Column stiffeners at the top flange and at the haunch flange. Sloped rafters (≤ 30°) are cut parallel to
    /// the column face. Haunch flange to the end plate: butt weld that fills the wedge at its square end; to the beam flange: weld at the end of the haunch.
    /// All haunch parts stand on the end plate, not on the beam: they cannot slide along it when the beam end changes.</summary>
    public class HaunchedEndPlate : ExtendedEndPlate
    {
        public HaunchedEndPlate() { }
        /// <summary>T6: the end plate is flush at the beam top (no bolt row above it).</summary>
        protected HaunchedEndPlate(bool flushTop) : base(flushTop) { }
        public override string Kind => "BeamColumn.HaunchedEndPlate";
        public override string Title => "Haunched end plate to column flange";
        public override string Description => "Rigid (eaves). Extended end plate with a welded haunch under the beam, bolted to the column flange; column stiffeners at the top flange and the haunch flange. Sloped rafters allowed.";
        public override Sketch Preview => Sketch.ColumnBeam(122).Tri(120, 150, 120, 200, 215, 150, Sketch.Plate)
            .Solid(110, 40, 10, 170, Sketch.Plate).Rect(110, 40, 10, 170, Sketch.Plate)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 197, 101, 197, Sketch.Plate, 4)
            .Weld(120, 70, 6, -6).Weld(120, 200, 6, 6)
            .BoltH(120, 101, 55).BoltH(120, 101, 92).BoltH(120, 101, 128).BoltH(120, 101, 165).BoltH(120, 101, 188);

        /// <summary>Haunch geometry at the end plate (mm, vertical, relative to the beam location line): C = haunch flange
        /// at the end plate, tanA = slope of the haunch flange (from C up to the beam flange), tanS = beam rise away from the column.</summary>
        static (double zC, double tanA, double tanS) Geo(BeamColumnCtx c0, BeamColumnCtx c, ParamSet p)
        {
            double tanS = c.PlumbCut ? Math.Tan(c0.SlopeDeg * Math.PI / 180) * Math.Sign((-c0.O).DotProduct(c0.Up)) : 0;
            double hH = p.D("hH"), Lh = Math.Max(1, p.D("Lh"));
            return (c.yBot - hH, (hH + Lh * tanS) / Lh, tanS);
        }

        public override IList<(string name, Sketch sketch)> DimViews => DimSketches.WithSeat(DimSketches.ExtendedEndPlate(false, true));

        protected override string HeightRule => "h + mx + ex + hH + exH";

        protected override double PlateBottom(BeamColumnCtx c, ParamSet p) => c.yBot - p.D("hH") - p.D("exH");

        protected override List<double> BoltRows(BeamColumnCtx c, ParamSet p)
        {
            var rows = Rows(c, p);
            double r4 = c.yBot - p.D("mx"), rH = c.yBot - p.D("hH") + p.D("mxH");
            int midH = Math.Max(0, p.I("midH"));
            for (int i = 1; i <= midH; i++) rows.Add(Whole(c, r4 - (r4 - rH) * i / (midH + 1)));
            rows.Add(rH);
            return rows;
        }

        protected override double UnderFlangeGap(BeamColumnCtx c, ParamSet p) => p.D("twH") / 2 + (p.B("welds") ? p.D("kfw") : 0);
        protected override bool BottomFlangeStiffener => false;
        internal override List<ColumnPlate> ColumnPlates(BeamColumnCtx ctx, ParamSet p)
        {
            var l = base.ColumnPlates(ctx, p);
            if (!p.B("stiff") || !p.ContainsKey("hH")) return l;
            var c = ctx.Plumb(p.D("tp")); var (zC, _, _) = Geo(ctx, c, p); double tf = p.D("tfH");
            l.AddRange(RibPlan.Of(new List<ColumnPlate> { Between.Plate(c, zC - tf, tf, -c.V, p.D("tst"), p.B("welds") ? p.D("kfw") : 0) }, p));
            return l;
        }
        protected override BeamColumnCtx ForColumnWeb(BeamColumnCtx c, ParamSet p) =>
            p.ContainsKey("hH") ? c.WithBottom(c.yBot - p.D("hH") - p.D("tfH"), p.D("tfH")) : c;

        public override ParamSet Defaults(Document doc, object ctx)
        {
            var p = base.Defaults(doc, ctx);
            var c0 = (BeamColumnCtx)ctx; var c = c0.Plumb(p.D("tp"));
            int d = BeamColumnAnalysis.BoltD(p);
            double hH = Math.Round(c.hb / 10) * 10, tanB = Sloped.Tan(c0);
            // a beam near the column base: the haunch and the end plate end above the column end
            hH = Math.Min(hH, Math.Max(100, Math.Floor((c.yBot - 20 - 10 - ColumnEnd(c0)) / 10) * 10));
            double Lh = U.Ceil5(hH / Math.Max(0.5, 0.2 - tanB)); // twice the depth; shorter under a beam that falls steeply, so that the haunch flange still rises
            p.Set("hH", hH); p.Set("Lh", Lh);
            p["twH"] = U.F(Thick(c.tw)); p["tfH"] = U.F(Thick(c.tfBot)); p.Set("exH", 20);
            var (zC, tanA, _) = Geo(c0, c, p);
            var dm = BeamColumnAnalysis.Dims(c, d);
            // the haunch flange rises beside the bolt: room for the socket over the nut and the bolt tail
            double mxH = U.Ceil5(Math.Max(p.D("mx"), Erection.WrenchRadius(dm.e * Math.Sqrt(3) / 2) + 1 + (dm.m + dm.h + 6 + Erection.WrenchDepth(d)) * Math.Max(0, tanA)));
            p.Set("mxH", mxH);
            double span = (c.yBot - p.D("mx")) - (zC + mxH);
            double pmax = Math.Min(14 * Math.Min(p.D("tp"), c.ColFaceTf), 200); // EN 1993-1-8 Table 3.3 (outer rows)
            p.Set("midH", span > pmax ? (int)Math.Ceiling(span / pmax) - 1 : 0);
            Evaluate(ctx, p);
            return p;
        }

        public override List<FieldDef> Fields(Document doc, object ctx)
        {
            var L = base.Fields(doc, ctx);
            var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
            int i = L.FindIndex(f => f.Key == "info_W") + 1;
            L.InsertRange(i, new[]
            {
                new FieldDef("Haunch", "hH", "Haunch depth below the beam (at the end plate)") { Sym = "hH" },
                new FieldDef("Haunch", "Lh", "Haunch length (horizontal)") { Sym = "Lh" },
                new FieldDef("Haunch", "tfH", "Haunch flange thickness", FieldKind.Choice) { Options = th },
                new FieldDef("Haunch", "twH", "Haunch web thickness", FieldKind.Choice) { Options = th },
                new FieldDef("Haunch", "exH", "End plate below the haunch flange") { Sym = "exH" },
                new FieldDef("Haunch", "mxH", "Lowest bolt row above the haunch flange") { Sym = "mxH" },
                new FieldDef("Haunch", "midH", "Bolt rows in the haunch zone", FieldKind.Number, ""),
                new FieldDef("Haunch", "info_haunch", "Haunch flange", FieldKind.Info),
            });
            return L;
        }

        public override List<Check> Evaluate(object ctx, ParamSet p)
        {
            var L = base.Evaluate(ctx, p);
            if (!p.ContainsKey("hH")) return L; // first pass from the base defaults
            var c0 = (BeamColumnCtx)ctx; var c = c0.Plumb(p.D("tp"));
            int d = BeamColumnAnalysis.BoltD(p); double d0 = Detailing.D0(d);
            double hH = p.D("hH"), Lh = p.D("Lh"), tfH = p.D("tfH"), twH = p.D("twH"), mx = p.D("mx"), mxH = p.D("mxH"), tp = p.D("tp");
            int midH = p.I("midH"); bool welds = p.B("welds");
            var (zC, tanA, tanS) = Geo(c0, c, p);
            double angle = Math.Atan(tanA) * 180 / Math.PI, Lf = Math.Sqrt(Lh * Lh + Math.Pow(hH + Lh * tanS, 2));
            p["info_haunch"] = $"{U.F(tfH)} × {U.F(HalfL(c) + HalfR(c))} × {U.F(Lf)}";

            L.Add(Check.Rule(hH >= 2.5 * d0 + mx, Severity.Error, $"Haunch depth {U.F(hH)} leaves room for a bolt row: ≥ {U.F(2.5 * d0 + mx)}"));
            L.Add(Check.Rule(hH + Lh * tanS > 0.2 * hH, Severity.Error, "The haunch flange must rise from the end plate to the beam"));
            L.Add(Check.Rule(angle <= 45 + 1e-6, Severity.Warning, $"Haunch flange angle {U.F(angle)}° ≤ 45° (steeper haunches: check the flange force by calculation)"));
            L.Add(Check.Rule(angle >= 15 - 1e-6, Severity.Info, $"Haunch flange angle {U.F(angle)}° (usual 15–30°, haunch length about span / 10)"));
            L.Add(Check.Rule(tfH >= c.tfBot / (c.PlumbCut ? 1 / Math.Cos(c0.SlopeDeg * Math.PI / 180) : 1) - 1e-6, Severity.Warning, $"Haunch flange t = {U.F(tfH)} ≥ beam flange t"));
            L.Add(Check.Rule(twH >= c.tw - 1e-6, Severity.Warning, $"Haunch web t = {U.F(twH)} ≥ beam web t = {U.F(c.tw)}"));

            // bolt rows in the haunch zone
            double r4 = c.yBot - mx, rH = zC + mxH;
            L.Add(Check.Rule(r4 - rH >= 2.2 * d0 - 1e-6, Severity.Error, $"Lowest bolt row {U.F(r4 - rH)} below the beam flange row ≥ 2.2·d0 = {U.F(2.2 * d0)}").NormIf(r4 - rH >= 2 * d));
            L.Add(Check.Rule(midH >= 0, Severity.Error, "Bolt rows in the haunch zone ≥ 0"));
            if (midH > 0) Detailing.Pitch(L, "Haunch rows pitch", (r4 - rH) / (midH + 1), d, false, Math.Min(tp, c.ColFaceTf));
            else if (r4 - rH > 300) L.Add(new Check(Severity.Info, $"Bolt rows {U.F(r4 - rH)} apart in the haunch zone: add rows"));
            var dm = BeamColumnAnalysis.Dims(c, d);
            double need = dm.e / 2 + 2 + (dm.m + dm.h + 8) * Math.Max(0, tanA);
            L.Add(Check.Rule(mxH >= need - 1e-6, Severity.Error, $"Nuts of the lowest row clear the haunch flange: {U.F(mxH)} ≥ {U.F(need)}"));
            L.Add(Check.Rule(p.D("exH") >= 10 - 1e-6, Severity.Warning, $"End plate below the haunch flange {U.F(p.D("exH"))} ≥ 10"));
            double above = zC - tfH - ColumnEnd(c0);
            L.Add(Check.Rule(above >= (welds ? p.D("kfw") : 0), Severity.Warning, $"Haunch flange above the column end: {U.F(above)} ≥ {U.F(welds ? p.D("kfw") : 0)} (smaller haunch depth)"));
            if (welds)
                Detailing.FilletWeld(L, "Haunch web weld", p.D("kfw"), twH, Math.Min(Math.Min(tp, tfH), c.tfBot), hH);
            if (welds)
            {
                var (g, t) = Seam(tanA, tfH);
                if (g >= 1) p[Core.Families.WeldButtFamily.SizesKey] = Core.Families.WeldButtFamily.Size(g, t, true);
                L.Add(new Check(Severity.Info, "Haunch flange to the end plate and to the beam flange: full penetration welds, check them by calculation"));
            }
            return L;
        }

        /// <summary>The wedge between the end plate and the square end of the haunch flange: its largest width and its height on the plate, mm.</summary>
        static (double g, double t) Seam(double tanA, double tf) { double a = Math.Atan(Math.Max(0, tanA)); return (tf * Math.Sin(a), tf * Math.Cos(a)); }

        /// <summary>Haunch web to haunch flange (Pavel 2026-12-25): fillet welds on both sides of the web along the slope from C, the deep end, to B under the
        /// beam. along: the beam underside from C toward B; from: clear length at C, mm. At B it ends where the weld under the beam would run into it.</summary>
        internal static void WebToFlange(Document doc, Element web, XYZ C, XYZ B, XYZ along, XYZ uv, double half, double from, int leg, bool site, ConnectionRecord rec, List<string> notes)
        {
            var d = (B - C).Normalize(); var n = uv.CrossProduct(d).Normalize(); if (n.DotProduct(along) > 0) n = -n;     // into the web: away from the flange, back toward the column
            double cos = d.DotProduct(along.Normalize()), sin = Math.Sqrt(Math.Max(1e-6, 1 - cos * cos)), len = U.Mm((B - C).GetLength()) - from - leg * (1 + cos) / sin - 1;
            if (len < 10) return;
            foreach (int s in new[] { -1, 1 })
                try { rec.Parts.Add(Place.Weld(doc, web, C + d * U.Ft(from) + uv * U.Ft(s * half), d, uv * s, n, len, leg, site).Id); }
                catch (Exception ex) { Log.Write("Haunch web to flange weld: " + ex.Message); notes.Add(ex.Message); }
        }

        /// <summary>The far end of the haunch flange to the beam flange: a fillet beside the end of the flange. That end is square to the flange (slope: its direction, up
        /// to the beam) and leans over B, so the weld starts farther out, where the tip of its leg meets the end (v134; before it ran into the flange).</summary>
        internal static void FlangeToBeam(Document doc, Element beam, XYZ start, XYZ dir, XYZ down, XYZ away, XYZ slope, double tf, double width, int leg, bool site, ConnectionRecord rec)
        {
            double sin = Math.Abs(slope.DotProduct(down)), cos = Math.Max(0.1, Math.Abs(slope.DotProduct(away)));
            rec.Parts.Add(Place.Weld(doc, beam, start + away * U.Ft(Math.Min(leg * sin / cos, tf * sin)), dir, down, away, width, leg, site).Id);
        }

        protected override void BuildExtra(Document doc, BeamColumnCtx c, BeamColumnCtx c0, ParamSet p, ConnectionRecord rec, FamilyInstance plate, List<string> notes)
        {
            double tp = p.D("tp"), hH = p.D("hH"), Lh = p.D("Lh"), tfH = p.D("tfH"), twH = p.D("twH"), tst = p.D("tst");
            bool welds = p.B("welds"), site = p.S("weldType") == "Site";
            int kff = p.I("kff"), kfw = p.I("kfw");
            var (zC, tanA, tanS) = Geo(c0, c, p);
            var Nx = -c.O; var Up = c.V; var Uv = c.Right;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            var Ub = (Nx + Up * tanS).Normalize();                    // along the beam underside, away from the column
            var Vd = -(Up - Ub * Up.DotProduct(Ub)).Normalize();        // down, square to the beam, in the web plane
            var A = c.Pc + Nx * U.Ft(tp) + Up * U.Ft(c.yBot) + Uv * U.Ft(webC);
            var B = A + Ub * U.Ft(Lh / Ub.DotProduct(Nx));
            var C = A - Up * U.Ft(hH);
            double Lb = U.Mm((B - A).GetLength()), uC = U.Mm((C - A).DotProduct(Ub)), vC = U.Mm((C - A).DotProduct(Vd));
            double umin = Math.Min(0, uC), Lr = Lb - umin;

            // haunch web: rectangle along the beam, cut to the triangle A-B-C
            var fw = new LocalFrame { O = A + Ub * U.Ft(umin) - Uv * U.Ft(twH / 2), U = Ub, V = Vd, N = Uv };
            var web = Place.Plate(doc, plate, fw, Lr, vC, twH, fw.P(Lr / 2, vC / 2, 0)).As(PartRole.Haunch); // carried by the side face of the end plate
            rec.Parts.Add(web.Id);
            Place.Chamfer(doc, web, fw.P(Lr, vC, twH / 2), Ub, Lb - uC, vC);                       // C-B hypotenuse
            if (uC < -0.5) Place.Chamfer(doc, web, fw.P(0, 0, twH / 2), Ub, -uC, vC);              // behind A-C (beam rises)
            else if (uC > 0.5) Place.Chamfer(doc, web, fw.P(0, vC, twH / 2), Ub, uC, vC);          // in front of A-C (beam falls)

            // haunch flange on the C-B line, outside the web
            var Uf = (B - C).Normalize();
            var Nf = Uv.CrossProduct(Uf).Normalize(); if (Nf.DotProduct(Up) > 0) Nf = -Nf;
            double Lf = U.Mm((B - C).GetLength()), bH = HalfL(c) + HalfR(c);
            var ff = new LocalFrame { O = C + Uv * U.Ft(-HalfL(c) - webC), U = Uf, V = Uv, N = Nf };
            var fl = Place.Plate(doc, web, ff, Lf, bH, tfH, ff.P(Lf / 2, bH / 2, 0)).As(PartRole.Haunch); // carried by the cut face of the haunch web
            rec.Parts.Add(fl.Id);

            if (welds)
            {
                foreach (var s in new[] { -1, 1 })
                {
                    var face = Uv * U.Ft(s * twH / 2);
                    // web to the end plate (vertical), clear of the haunch flange at the bottom and of the flange welds at the top
                    double z0 = zC + kfw * Math.Max(0, tanA) + 1, z1 = c.yBot - Math.Max(kff, kfw) - 0.5;
                    var st = c.Pc + Nx * U.Ft(tp) + Up * U.Ft(z0) + Uv * U.Ft(webC) + face;
                    Weld(plate, st, Up, Nx, Uv * s, z1 - z0, kfw);
                    // web to the beam bottom flange (along the beam)
                    // ends where the haunch flange comes within one leg of the beam flange (near B)
                    Weld(web, A + face, Ub, Uv * s, Vd, Lb - kfw * (Lb - uC) / Math.Max(1, vC) - 1, kfw);
                }
            }
            if (welds) WebToFlange(doc, web, C, B, Ub, Uv, twH / 2, kfw * (1 + Math.Sin(Math.Atan(tanA))) / Math.Cos(Math.Atan(tanA)) + 1, kfw, site, rec, notes);
            if (welds)
                try
                {
                    var side = Uv * U.Ft(-HalfL(c) - webC); var (g, t) = Seam(tanA, tfH);
                    var seam = g < 1 ? null : Place.WeldButt(doc, plate, C + side, Uv, Nx, -Up, bH, g, t, site, true); if (seam != null) rec.Parts.Add(seam.Id);
                    // at the far end, on the beam flange; the haunch flange is not wider than it
                    FlangeToBeam(doc, c.Beam, B + side, Uv, Vd, Ub, Uf, tfH, bH, kff, site, rec);
                }
                catch (Exception ex) { Log.Write("Haunch flange weld: " + ex.Message); notes.Add(ex.Message); }
            if (p.B("stiff"))
                Stiffeners(doc, c, tst, welds, kfw, site, rec, notes, 0, 0, plate, new[] { (zC - tfH, tfH, -Up) }, false, p); // carried by the end plate bottom face

            void Weld(Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double len, int leg)
            {
                if (len < 10) return;
                try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, len, leg, site).Id); }
                catch (Exception ex) { Log.Write("Haunch weld: " + ex.Message); notes.Add(ex.Message); }
            }
        }
    }
}
