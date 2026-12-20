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
    public abstract class EndPlate : IConnectionType
    {
        protected readonly bool Web;
        protected EndPlate(bool web) { Web = web; }
        public abstract string Kind { get; }
        public abstract string Title { get; }
        public abstract string Description { get; }
        public abstract Sketch Preview { get; }
        public IList<(string, BuiltInCategory)> MemberPrompts => new List<(string, BuiltInCategory)>
        { ("Select the column", BuiltInCategory.OST_StructuralColumns), ("Select the beam", BuiltInCategory.OST_StructuralFraming) };

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            if (Web && c.ToFlange) throw new OokException("The beam frames into the column flange: use 'Short end plate to column flange'.");
            if (!Web && !c.ToFlange) throw new OokException("The beam frames into the column web: use 'Short end plate to column web'.");
            return c;
        }

        /// <summary>Distance from the bolt line to the column web face (flange connection) that must stay free: web half + root radius.</summary>
        static double ColWebZone(BeamColumnCtx c) => U.Mm(c.Col.Tw) / 2 + c.ColR;
        /// <summary>Column web centre along ColA (mm), flange connections only.</summary>
        static double ColWebC(BeamColumnCtx c) => U.Mm(c.Col.WebCenter);

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx; var p = new ParamSet();
            int d = BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes);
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
            int ntarget = (int)Math.Ceiling((0.6 * c.hb - 2 * e1) / pitch - 1e-9) + 1;
            int n = Math.Max(2, Math.Min(nmax, ntarget));
            double H = 2 * e1 + (n - 1) * pitch;
            p["bolt"] = "M" + d; p.Set("rows", n); p.Set("p1", pitch); p.Set("e1", e1); p.Set("g", g); p.Set("e2", e2);
            p["tp"] = U.F(tp); p.Set("top", Math.Round((c.hb - H) / 2 * 2) / 2);
            p.Set("welds", true); p.Set("kf", kf); p["weldType"] = "Shop";
            Evaluate(ctx, p);
            return p;
        }

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            return new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(c) },
                new FieldDef("Bolts", "rows", "Number of bolt rows", FieldKind.Number, ""),
                new FieldDef("Bolts", "p1", "Bolt pitch p1 (vertical)"),
                new FieldDef("Bolts", "e1", "Plate end distance e1 (top/bottom)"),
                new FieldDef("Bolts", "g", "Gauge p2 (between bolt lines)"),
                new FieldDef("Bolts", "e2", "Plate edge distance e2 (sides)"),
                new FieldDef("Bolts", "info_boltL", "Bolt length", FieldKind.Info),
                new FieldDef("Plate", "tp", "Plate thickness", FieldKind.Choice) { Options = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList() },
                new FieldDef("Plate", "top", "Plate top below beam top"),
                new FieldDef("Plate", "info_plate", "Plate t × height × width", FieldKind.Info),
                new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool),
                new FieldDef("Welds", "kf", "Weld leg (plate to beam web, both sides)"),
                new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } },
            };
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = (BeamColumnCtx)ctx; var L = new List<Check>();
            int d = BeamColumnAnalysis.BoltD(p); double d0 = Detailing.D0(d);
            int n = p.I("rows"); double p1 = p.D("p1"), e1 = p.D("e1"), g = p.D("g"), e2 = p.D("e2"), tp = p.D("tp"), top = p.D("top"), kf = p.D("kf");
            double H = 2 * e1 + (n - 1) * p1, B = g + 2 * e2;
            var dims = BeamColumnAnalysis.Dims(c, d);
            double nut = dims.e / 2;
            double grip = tp + c.ColFaceTf;
            double boltL = BeamColumnAnalysis.BoltLength(c, d, grip);
            p["info_members"] = $"{Ids.Value(c.Column.Id)} / {Ids.Value(c.Beam.Id)}\nbeam h={U.F(c.hb)}, tw={U.F(c.tw)}";
            p["info_plate"] = $"{U.F(tp)} × {U.F(H)} × {U.F(B)}";
            p["info_boltL"] = $"{U.F(boltL)} (grip {U.F(grip)})";
            p.Set("H", H); p.Set("B", B); p.Set("boltL", boltL); p.Set("grip", Math.Round(grip, 2));

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            L.Add(Check.Rule(n >= 1, Severity.Error, $"At least 1 bolt row, 2 bolts (now {n} rows)"));
            double tmin = Math.Min(tp, c.ColFaceTf);
            Detailing.EdgeMin(L, "e1", e1, d); Detailing.EdgeMax(L, "e1", e1, tp);
            Detailing.EdgeMin(L, "e2", e2, d); Detailing.EdgeMax(L, "e2", e2, tp);
            if (n >= 2) Detailing.Pitch(L, "p1", p1, d, false, tmin);
            Detailing.Pitch(L, "p2", g, d, true, tmin);
            Detailing.PinnedPlate(L, tp, d);

            // plate on the beam end, between the beam flanges
            BeamColumnAnalysis.BetweenBeamFlanges(L, c, top, H);
            double bfMin = Math.Min(U.Mm(c.Bm.Outer(c.Right)), U.Mm(c.Bm.Outer(-c.Right))) * 2;
            L.Add(Check.Rule(B <= bfMin + 1e-6, Severity.Warning, $"Plate width {U.F(B)} ≤ beam flange width {U.F(bfMin)} (plate stays under the flanges)"));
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
                Detailing.FilletWeld(L, "Plate-to-beam web weld", kf, Math.Min(tp, c.tw), H);
                L.Add(new Check(Severity.Info, "Plate is welded to the beam web only (SCI P358); minimum leg by DBN table is not checked yet"));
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
            int d = BeamColumnAnalysis.BoltD(p); int n = p.I("rows");
            double p1 = p.D("p1"), e1 = p.D("e1"), g = p.D("g"), e2 = p.D("e2"), tp = p.D("tp"), top = p.D("top"), H = p.D("H"), B = p.D("B");

            // beam end bears on the plate
            BeamColumnAnalysis.TrimBeam(doc, c, tp, rec);

            var N = -c.O;                                  // plate thickness from the column face toward the beam
            var Uv = c.Right;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            double yPlateBot = c.yTop - top - H;
            var f = new LocalFrame { O = c.Pc + c.V * U.Ft(yPlateBot) + Uv * U.Ft(webC - B / 2), U = Uv, V = c.V, N = N };
            Log.Write($"End plate frame O={Log.P(f.O)} U={f.U} V={f.V} N={f.N}");

            var plate = Place.Plate(doc, c.Column, f, B, H, tp, f.P(B / 2, H / 2, 0));
            rec.Parts.Add(plate.Id);
            doc.Regenerate();

            for (int i = 0; i < n; i++)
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
                    rec.Parts.Add(Place.Weld(doc, plate, f.P(B / 2 - c.tw / 2, 0, tp), c.V, N, -Uv, H, kf, site).Id);
                    rec.Parts.Add(Place.Weld(doc, plate, f.P(B / 2 + c.tw / 2, 0, tp), c.V, N, Uv, H, kf, site).Id);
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
            .Line(118, 90, 122, 86, Sketch.Ink, 3).Line(118, 130, 122, 134, Sketch.Ink, 3)
            .Dot(114, 96, 4, Sketch.Bolt).Dot(114, 110, 4, Sketch.Bolt).Dot(114, 124, 4, Sketch.Bolt);
    }

    public class EndPlateToWeb : EndPlate
    {
        public EndPlateToWeb() : base(true) { }
        public override string Kind => "BeamColumn.EndPlateWeb";
        public override string Title => "Short end plate to column web";
        public override string Description => "Pinned. Partial depth plate welded to the beam web, bolted to the column web between the flanges.";
        public override Sketch Preview => Sketch.ColumnWebBeam(85).Solid(77, 86, 8, 48, Sketch.Plate).Rect(77, 86, 8, 48, Sketch.Plate)
            .Dot(81, 96, 4, Sketch.Bolt).Dot(81, 110, 4, Sketch.Bolt).Dot(81, 124, 4, Sketch.Bolt);
    }
}
