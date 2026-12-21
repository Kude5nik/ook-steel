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
    /// <summary>P2: short (partial depth) end plate, pinned. Plate welded to the beam web only (both sides),
    /// bolted to the column with two vertical bolt lines. Beam end bears on the plate.</summary>
    public abstract class EndPlate : IConnectionType, IDimViews
    {
        protected readonly bool Web;
        /// <summary>П7: full depth end plate (SCI P358): plate as deep as the beam, welded to the web and both flanges,
        /// bolt rows only between the flanges.</summary>
        protected readonly bool Full;
        protected EndPlate(bool web, bool full = false) { Web = web; Full = full; }
        public abstract string Kind { get; }
        public abstract string Title { get; }
        public abstract string Description { get; }
        public abstract Sketch Preview { get; }
        public IList<(string, BuiltInCategory)> MemberPrompts => new List<(string, BuiltInCategory)>
        { ("Select the column", BuiltInCategory.OST_StructuralColumns), ("Select the beam", BuiltInCategory.OST_StructuralFraming) };

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            BeamColumnAnalysis.Require(c, Web, Web ? 0.5 : 15, 0.5, false, "Short end plate to column flange", Full ? null : "Short end plate to column web");
            return c;
        }

        /// <summary>Distance from the bolt line to the column web face (flange connection) that must stay free: web half + root radius.</summary>
        static double ColWebZone(BeamColumnCtx c) => U.Mm(c.Col.Tw) / 2 + c.ColR;
        /// <summary>Column web centre along ColA (mm), flange connections only.</summary>
        static double ColWebC(BeamColumnCtx c) => U.Mm(c.Col.WebCenter);

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = ((BeamColumnCtx)ctx).Plumb(10); var p = new ParamSet();
            int d = BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes, BeamColumnAnalysis.ClearWeb(c));
            double d0 = d + BeamColumnAnalysis.HoleClearance(d);
            var dims = BeamColumnAnalysis.Dims(c, d);
            double e1 = U.Ceil5(2 * d0), pitch = U.Ceil5(3 * d0), e2 = U.Ceil5(1.5 * d0);
            double tp = BeamColumnAnalysis.Thicknesses.Where(t => t <= 0.5 * d + 1e-9).DefaultIfEmpty(6).Max();
            double kf = Math.Max(5, Math.Ceiling(0.8 * Math.Min(tp, c.tw) - 1e-9));
            // gauge: nut clear of the web weld on the plate side, head clear of the column web and root radius
            double half = Math.Max(c.tw / 2 + kf + dims.e / 2 + 2, Web ? 0 : ColWebZone(c) + dims.e / 2 + 2);
            double g = Math.Max(90, Math.Max(U.Ceil5(2 * half), U.Ceil5(2.4 * d0))); // SCI P358: gauge 90…140
            double clear = c.hb - c.tfTop - c.tfBot - 2 * c.r;
            int nmax = (int)Math.Floor((clear - 2 * e1) / pitch) + 1;
            int ntarget = (int)Math.Ceiling((BeamColumnAnalysis.WebPlateDepth * c.hb - 2 * e1) / pitch - 1e-9) + 1;
            int n = Math.Max(2, Math.Min(nmax, ntarget));
            if (Full)
            {
                // rows between the flanges, nuts clear of the flange welds
                double free = c.hb - c.tfTop - c.tfBot - 2 * (kf + dims.e / 2 + 2);
                n = Math.Max(2, (int)Math.Floor(free / pitch) + 1);
            }
            double H = 2 * e1 + (n - 1) * pitch;
            if (Full) { double bfm = 2 * Math.Min(U.Mm(c.Bm.Outer(-c.Right)), U.Mm(c.Bm.Outer(c.Right))); e2 = Math.Max(e2, Math.Ceiling((bfm - g) / 2 - 1e-9)); } // flanges welded over their full width
            p["bolt"] = "M" + d; p.Set("rows", n); p.Set("p1", pitch); p.Set("e1", e1); p.Set("g", g); p.Set("e2", e2);
            p["tp"] = U.F(tp); p.Set("top", Math.Round((c.hb - H) / 2 * 2) / 2);
            p.Set("welds", true); p.Set("kf", kf); p["weldType"] = "Shop";
            if (Full) p.Set("top", 0);
            Evaluate(ctx, p);
            return p;
        }

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            return new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(c), Sym = "d" },
                new FieldDef("Bolts", "rows", "Number of bolt rows (2 bolts each)", FieldKind.Number, "") { Sym = "n" },
                new FieldDef("Bolts", "p1", "Pitch (vertical)") { Sym = "p1" },
                Full ? new FieldDef("Bolts", "e1", "Top row below the beam top (centred)", FieldKind.Info) : new FieldDef("Bolts", "e1", "Bolt to plate edge (vertical)") { Sym = "e1" },
                new FieldDef("Bolts", "g", "Gauge (horizontal)") { Sym = "p2" },
                new FieldDef("Bolts", "e2", "Bolt to plate edge (horizontal)") { Sym = "e2" },
                new FieldDef("Bolts", "info_boltL", "Bolt length", FieldKind.Info),
                new FieldDef("Plate", "tp", "Thickness", FieldKind.Choice) { Options = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList(), Sym = "tp" },
                Full ? null : new FieldDef("Plate", "top", "Top below beam top") { Sym = "c" },
                new FieldDef("Plate", "info_H", "Plate height", FieldKind.Info),
                new FieldDef("Plate", "info_W", "Plate width", FieldKind.Info),
                new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool),
                new FieldDef("Welds", "kf", Full ? "Weld leg (plate to beam web and flanges)" : "Weld leg (plate to beam web, both sides)") { Sym = "kf" },
                new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } },
            }.Where(f => f != null).ToList();
        }

        public IList<(string name, Sketch sketch)> DimViews => DimSketches.EndPlate(Web, Full);

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = ((BeamColumnCtx)ctx).Plumb(p.D("tp")); var L = new List<Check>();
            if (c.PlumbCut) L.Add(new Check(Severity.Info, $"Sloped beam {U.F(((BeamColumnCtx)ctx).SlopeDeg)}°: beam end cut parallel to the column face; depths measured vertically in that cut"));
            int d = BeamColumnAnalysis.BoltD(p); double d0 = Detailing.D0(d);
            int n = p.I("rows"); double p1 = p.D("p1"), e1 = p.D("e1"), g = p.D("g"), e2 = p.D("e2"), tp = p.D("tp"), top = p.D("top"), kf = p.D("kf");
            if (Full) { top = 0; p.Set("top", 0); e1 = Math.Round((c.hb - (n - 1) * p1) / 2, 1); p.Set("e1", e1); }
            double H = Full ? Math.Ceiling(c.hb - 0.01) : 2 * e1 + (n - 1) * p1, B = g + 2 * e2; // whole mm (full depth: under 1 mm below the beam)
            var dims = BeamColumnAnalysis.Dims(c, d);
            double nut = dims.e / 2;
            double grip = tp + c.ColFaceTf + p.D("gripAdd"); // Д2: the bolts also clamp the end plate of the opposite beam
            double boltL = BeamColumnAnalysis.BoltLength(c, d, grip);
            p["info_members"] = $"{Ids.Value(c.Column.Id)} / {Ids.Value(c.Beam.Id)}\nbeam h={U.F(c.hb)}, tw={U.F(c.tw)}";
            p["info_plate"] = $"{U.F(tp)} × {U.F(H)} × {U.F(B)}";
            p["info_H"] = Full ? $"{U.F(H)} = beam depth h" : $"{U.F(H)} = 2·e1 + (n − 1)·p1";
            p["info_W"] = $"{U.F(B)} = p2 + 2·e2";
            p["info_boltL"] = $"{U.F(boltL)} (grip {U.F(grip)})";
            p.Set("H", H); p.Set("B", B); p.Set("boltL", boltL); p.Set("grip", Math.Round(grip, 2));

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            L.Add(Check.Rule(n >= 1, Severity.Error, $"At least 1 bolt row, 2 bolts (now {n} rows)"));
            double tmin = Math.Min(tp, c.ColFaceTf);
            if (!Full) { Detailing.EdgeMin(L, "e1", e1, d); Detailing.EdgeMax(L, "e1", e1, tp); }
            else
            {
                double kfl = p.B("welds") ? kf : 0, clr = e1 - Math.Max(c.tfTop, c.tfBot) - kfl;
                L.Add(Check.Rule(clr - d0 / 2 >= 0, Severity.Error, $"Bolt holes clear the beam flanges{(p.B("welds") ? " and welds" : "")}: {U.F(clr - d0 / 2)} ≥ 0"));
                L.Add(Check.Rule(clr >= nut + 2, Severity.Warning, $"Nuts clear the beam flanges{(p.B("welds") ? " and welds" : "")} (spanner): {U.F(clr)} ≥ {U.F(nut + 2)}"));
            }
            Detailing.EdgeMin(L, "e2", e2, d); Detailing.EdgeMax(L, "e2", e2, tp);
            if (n >= 2) Detailing.Pitch(L, "p1", p1, d, false, tmin);
            Detailing.Pitch(L, "p2", g, d, true, tmin);
            Detailing.PinnedPlate(L, tp, d);

            // plate on the beam end, between the beam flanges
            double bfMin = Math.Min(U.Mm(c.Bm.Outer(c.Right)), U.Mm(c.Bm.Outer(-c.Right))) * 2;
            if (Full) L.Add(Check.Rule(B >= bfMin - 1e-6, Severity.Warning, $"Plate width {U.F(B)} ≥ beam flange width {U.F(bfMin)} (flanges welded over their full width)"));
            else BeamColumnAnalysis.BetweenBeamFlanges(L, c, top, H);
            if (!Full) L.Add(Check.Rule(B <= bfMin + 1e-6, Severity.Warning, $"Plate width {U.F(B)} ≤ beam flange width {U.F(bfMin)} (plate stays under the flanges)"));
            L.Add(Check.Rule(g / 2 - c.tw / 2 - (p.B("welds") ? kf : 0) >= nut + 2, Severity.Warning, $"Nut clears the web{(p.B("welds") ? " weld" : "")}: {U.F(g / 2 - c.tw / 2 - (p.B("welds") ? kf : 0))} ≥ {U.F(nut + 2)}"));

            // plate on the column
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            double sgn = c.Right.DotProduct(c.ColA);
            double pc = c.BeamLineOnColA + sgn * webC;                 // plate centre along ColA
            double lo = pc - B / 2, hi = pc + B / 2;
            BeamColumnAnalysis.OnColumnFace(L, c, Web, "Plate", lo, hi);
            if (!Web)
            {
                double wc = ColWebC(c);
                double holeFree = Math.Min(Math.Abs(pc - g / 2 - wc), Math.Abs(pc + g / 2 - wc)) - ColWebZone(c);
                Detailing.ClearOfRoot(L, "Column web", holeFree, d, nut);
                double edgeCol = Math.Min(pc - g / 2 - c.ColAMin, c.ColAMax - (pc + g / 2));
                Detailing.EdgeMin(L, "Column flange edge distance", edgeCol, d);
            }
            else
            {
                BeamColumnAnalysis.BeamBetweenColumnFlanges(L, c, tp);
                double headRoom = Math.Min(pc - g / 2 - c.ColFlangeInLo, c.ColFlangeInHi - (pc + g / 2)) - c.ColR;
                L.Add(Check.Rule(headRoom >= nut, Severity.Warning, $"Bolt heads on the far side clear the column root radii: {U.F(headRoom)} ≥ {U.F(nut)}"));
            }

            if (p.B("welds"))
            {
                Detailing.FilletWeld(L, "Plate-to-beam web weld", kf, Math.Min(tp, c.tw), Full ? c.hb - c.tfTop - c.tfBot - 2 * c.r : H);
                if (Full) Detailing.FilletWeld(L, "Plate-to-beam flange weld", kf, Math.Min(tp, Math.Min(c.tfTop, c.tfBot)), bfMin);
                L.Add(new Check(Severity.Info, Full ? "Full depth plate welded to the web and flanges (SCI P358); still a nominally pinned joint: keep the plate thin (tp ≤ 0.5·d)"
                    : "Plate is welded to the beam web only (SCI P358); minimum leg by DBN table is not checked yet"));
            }
            return L;
        }

        public void Prepare(Document doc, ParamSet p) => FamilyService.PrepareStandard(doc, p.B("welds"));

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            Evaluate(ctx, p);
            var c = ((BeamColumnCtx)ctx).Plumb(p.D("tp"));
            int d = BeamColumnAnalysis.BoltD(p); int n = p.I("rows");
            double p1 = p.D("p1"), e1 = p.D("e1"), g = p.D("g"), e2 = p.D("e2"), tp = p.D("tp"), top = p.D("top"), H = p.D("H"), B = p.D("B");

            // beam end bears on the plate
            if (c.PlumbCut) BeamColumnAnalysis.TrimBeamPlumb(doc, (BeamColumnCtx)ctx, tp, rec);
            else BeamColumnAnalysis.TrimBeam(doc, c, tp, rec);

            var N = -c.O;                                  // plate thickness from the column face toward the beam
            var Uv = c.Right;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            double yPlateBot = c.yTop - top - H;
            var f = new LocalFrame { O = c.Pc + c.V * U.Ft(yPlateBot) + Uv * U.Ft(webC - B / 2), U = Uv, V = c.V, N = N };
            Log.Write($"End plate frame O={Log.P(f.O)} U={f.U} V={f.V} N={f.N}");

            var plate = Place.Plate(doc, c.Column, f, B, H, tp, f.P(B / 2, H / 2, 0));
            rec.Parts.Add(plate.Id);
            doc.Regenerate();

            for (int i = 0; i < n && !p.B("noBolts"); i++) // Д2: the opposite plate shares the bolts of the first one
                foreach (var s in new[] { -1, 1 })
                {
                    var pt = f.P(B / 2 + s * g / 2, H - e1 - i * p1, tp);
                    rec.Parts.Add(Place.Bolt(doc, plate, pt, N, c.V, d, p.D("grip"), p.D("boltL")).Id);
                }

            if (p.B("welds"))
            {
                int kf = p.I("kf"); bool site = p.S("weldType") == "Site";
                try
                {
                    double vB = H - c.hb; // beam bottom on the plate (full depth: the plate is rounded up below it)
                    double w0 = Full ? vB + c.tfBot + c.r : 0, wl = Full ? c.hb - c.tfTop - c.tfBot - 2 * c.r : H;
                    rec.Parts.Add(Place.Weld(doc, plate, f.P(B / 2 - c.tw / 2, w0, tp), c.V, N, -Uv, wl, kf, site).Id);
                    rec.Parts.Add(Place.Weld(doc, plate, f.P(B / 2 + c.tw / 2, w0, tp), c.V, N, Uv, wl, kf, site).Id);
                    if (Full)
                    {
                        // sloped beam: a flange weld on the side the flange turns toward is lifted by kf·tanθ (as in Ж1/Ж2)
                        var c0 = (BeamColumnCtx)ctx;
                        double tanS = c.PlumbCut ? Math.Tan(c0.SlopeDeg * Math.PI / 180) * Math.Sign((-c0.O).DotProduct(c0.Up)) : 0;
                        Element FW(XYZ start, XYZ side, double len)
                        {
                            double sUp = side.DotProduct(c.V);
                            if (Math.Abs(sUp) > 0.9 && sUp * tanS > 0) start += side * U.Ft(kf * Math.Abs(tanS));
                            return Place.Weld(doc, plate, start, Uv, N, side, len, kf, site);
                        }
                        double uL = B / 2 - (U.Mm(c.Bm.Outer(-c.Right)) + webC), uR = B / 2 + (U.Mm(c.Bm.Outer(c.Right)) - webC);
                        // flanges: outer faces (on the plate edge) full width, inner faces from the tips to the root radius
                        rec.Parts.Add(FW(f.P(uL, H, tp), c.V, uR - uL).Id);
                        rec.Parts.Add(FW(f.P(uL, vB, tp), -c.V, uR - uL).Id);
                        double wL = B / 2 - c.tw / 2 - c.r, wR = B / 2 + c.tw / 2 + c.r;
                        foreach (var (v, sd) in new[] { (H - c.tfTop, -1.0), (vB + c.tfBot, 1.0) })
                        {
                            rec.Parts.Add(FW(f.P(uL, v, tp), c.V * sd, wL - uL).Id);
                            rec.Parts.Add(FW(f.P(wR, v, tp), c.V * sd, uR - wR).Id);
                        }
                    }
                }
                catch (Exception ex) { Log.Write("Welds: " + ex); Flow.Warnings.Add("Welds were not created: " + ex.Message); }
            }
            return plate;
        }

        public void Restore(Document doc, ConnectionRecord rec) => BeamColumnAnalysis.RestoreBeam(doc, rec);
    }

    public class EndPlateToFlange : EndPlate
    {
        public EndPlateToFlange() : base(false) { }
        public override string Kind => "BeamColumn.EndPlate";
        public override string Title => "Short end plate to column flange";
        public override string Description => "Pinned. Partial depth plate welded to the beam web, bolted to the column flange.";
        public override Sketch Preview => Sketch.ColumnBeam(118).Solid(110, 86, 8, 48, Sketch.Plate).Rect(110, 86, 8, 48, Sketch.Plate)
            .Solid(118, 86, 3, 48, Sketch.Ink)
            .BoltH(118, 101, 96, 3.5).BoltH(118, 101, 110, 3.5).BoltH(118, 101, 124, 3.5);
    }

    public class EndPlateToWeb : EndPlate
    {
        public EndPlateToWeb() : base(true) { }
        public override string Kind => "BeamColumn.EndPlateWeb";
        public override string Title => "Short end plate to column web";
        public override string Description => "Pinned. Partial depth plate welded to the beam web, bolted to the column web between the flanges.";
        public override Sketch Preview => Sketch.ColumnWebBeam(85).Solid(77, 86, 8, 48, Sketch.Plate).Rect(77, 86, 8, 48, Sketch.Plate)
            .BoltH(85, 73, 96, 3.5).BoltH(85, 73, 110, 3.5).BoltH(85, 73, 124, 3.5);
    }

    /// <summary>П7: full depth end plate to the column flange (pinned).</summary>
    public class EndPlateFullDepth : EndPlate
    {
        public EndPlateFullDepth() : base(false, true) { }
        public override string Kind => "BeamColumn.EndPlateFull";
        public override string Title => "Full depth end plate to column flange";
        public override string Description => "Pinned. Plate as deep as the beam, welded to the web and flanges, bolted between the flanges to the column flange.";
        public override Sketch Preview => Sketch.ColumnBeam(118)
            .Solid(110, 70, 8, 80, Sketch.Plate).Rect(110, 70, 8, 80, Sketch.Plate).Solid(118, 77, 3, 66, Sketch.Ink)
            .Weld(118, 70, 5, -5).Weld(118, 150, 5, 5)
            .BoltH(118, 101, 92, 3.5).BoltH(118, 101, 110, 3.5).BoltH(118, 101, 128, 3.5);
    }
}
