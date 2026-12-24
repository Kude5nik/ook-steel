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
    /// <summary>Rules shared by every connection made of rolled angles (P4/P4w/H4 web cleats, P5/P5w/H5 seat and top angles).</summary>
    public static class AngleRules
    {
        /// <summary>Choice list of angle sizes (legs 50…200 mm).</summary>
        public static List<string> Options(bool equal, bool unequal) =>
            (equal ? AngleFamily.Equal : new List<AngleSize>()).Concat(unequal ? AngleFamily.Unequal : new List<AngleSize>())
            .Where(a => a.B >= 50 && a.A <= 200).Select(a => a.Name).ToList();

        public static AngleSize Size(ParamSet p, string key) => AngleFamily.Parse(p.S(key));

        /// <summary>Bolt in an angle leg: edge distance to the toe and room between the hole / nut and the root radius at the heel.
        /// w: bolt from the heel (outer face of the other leg), leg: leg length.</summary>
        public static void LegBolt(List<Check> L, string what, double leg, double w, AngleSize a, int d, double nut)
        {
            Detailing.EdgeMin(L, what + ": bolt to the angle toe", leg - w, d, Detailing.Rolled);
            Detailing.ClearOfRoot(L, what + " (angle root)", w - a.T - a.R, d, nut);
        }

        /// <summary>Two bolts at one level in the two legs of one angle: bolt X in leg X, wX from the heel, its nut (with washer and
        /// bolt end) on the inner side of leg X; bolt Y in leg Y, wY from the heel, its head on the inner side of leg Y. Both ends
        /// sit in the angle corner and must not meet: clear when either one stays out of the other's zone.</summary>
        public static void CornerBolts(List<Check> L, BeamColumnCtx c, string what, double wX, double wY, double t, int d, bool nutY = false)
        {
            var dims = BeamColumnAnalysis.Dims(c, d);
            bool iso = FamilyService.Iso.TryGetValue(d, out var s);
            double k = iso ? s.k : 0.65 * d, washerR = (iso ? s.d2 : 1.85 * d) / 2;
            double nutZone = t + dims.h + dims.m + 2 * Detailing.ThreadPitch(d), headZone = t + dims.h + k;
            if (nutY) headZone = nutZone;   // tapered column flange: the head is on the taper washer inside the column, the nut on the angle
            double room = Math.Max(wX - Math.Max(washerR, nutY ? dims.e / 2 : 0) - headZone, wY - Math.Max(washerR, dims.e / 2) - nutZone);
            L.Add(Check.Rule(room >= 0, Severity.Error, $"{what}: bolt ends in the angle corner clear each other {U.F(room)} ≥ 0"));
        }

        /// <summary>Loads the angle families the connection uses (one transaction, outside the connection transaction).</summary>
        public static void Prepare(Document doc, bool welds, params AngleSize[] sizes)
        {
            FamilyService.PrepareStandard(doc, welds);
            using (var t = new Transaction(doc, "Load Ook angle families"))
            {
                t.Start();
                foreach (var k in sizes.Where(a => a != null).Select(a => (a.Equal, a.En)).Distinct()) AngleFamily.Ensure(doc, k.Equal, k.En);
                t.Commit();
            }
        }

        /// <summary>Column bolts through a column flange (beam to flange connections): holes and nuts clear of the column web root
        /// radii, edge distance to the flange tips. pos: bolt positions along ColA (mm).</summary>
        public static void ColumnFlangeBolts(List<Check> L, BeamColumnCtx c, IEnumerable<double> pos, int d, double nut)
        {
            double wc = U.Mm(c.Col.WebCenter), zone = U.Mm(c.Col.Tw) / 2 + c.ColR;
            var ps = pos.ToList();
            Detailing.ClearOfRoot(L, "Column web", ps.Min(x => Math.Abs(x - wc)) - zone, d, nut);
            Detailing.EdgeMin(L, "Column flange edge distance", Math.Min(ps.Min() - c.ColAMin, c.ColAMax - ps.Max()), d, Detailing.Rolled);
        }

        /// <summary>Column bolts through the column web: nuts on the far side clear of the column root radii.</summary>
        public static void ColumnWebBolts(List<Check> L, BeamColumnCtx c, IEnumerable<double> pos, double nut)
        {
            var ps = pos.ToList();
            double headRoom = Math.Min(ps.Min() - c.ColFlangeInLo, c.ColFlangeInHi - ps.Max()) - c.ColR;
            L.Add(Check.Rule(headRoom >= nut, Severity.Warning, $"Nuts on the far side of the column web clear the column root radii: {U.F(headRoom)} ≥ {U.F(nut)}"));
        }

        /// <summary>Default angle for web cleats by bolt size (two sizes above SCI P358's 90×90 with M20, Pavel 2026-12-22; t ≤ 0.5·d).</summary>
        public static AngleSize CleatFor(int d) => AngleFamily.Parse(d <= 10 ? "L60x5" : d <= 12 ? "L80x6" : d <= 16 ? "L90x8" : d <= 20 ? "L120x10" : d <= 27 ? "L150x12" : "L150x15");
    }

    /// <summary>P4 / P4w / H4: double angle web cleats (SCI P358 ch. 4), pinned. Two equal angles, one each side of the beam web,
    /// bolted to the web (one vertical line, bolts in double shear through both angles) and bolted to the column flange or web
    /// (one bolt per angle in each row), or welded to the wall of a square tube along the toes only (with short returns at the top),
    /// so the angles can bend and the joint rotates.</summary>
    public abstract class AngleCleats : IConnectionType, IDimViews
    {
        protected readonly bool Web;
        protected virtual bool Tube => false;
        protected AngleCleats(bool web) { Web = web; }
        public abstract string Kind { get; }
        public abstract string Title { get; }
        public abstract string Description { get; }
        public abstract Sketch Preview { get; }
        public IList<(string, BuiltInCategory)> MemberPrompts => new List<(string, BuiltInCategory)>
        { ("Select the column", BuiltInCategory.OST_StructuralColumns), ("Select the beam", BuiltInCategory.OST_StructuralFraming) };

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            if (Tube) BeamColumnAnalysis.Require(c, false, 0.5, 0.5, false, Title, null, true);
            else BeamColumnAnalysis.Require(c, Web, 0.5, 0.5, false, "Double angle cleats to column flange", "Double angle cleats to column web");
            BuiltUp.Gate(Kind, c);
            return c;
        }

        public IList<(string name, Sketch sketch)> DimViews => DimSketches.AngleCleats(Web, Tube);

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx; var p = new ParamSet();
            int d = BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes, BeamColumnAnalysis.ClearWeb(c));
            var a = AngleRules.CleatFor(d);
            double e1 = Detailing.DefaultEdge(d), pitch = Detailing.DefaultPitch(d, Math.Min(a.T, c.tw));
            // a smaller angle when the pair is wider than the flat part of the column face
            double webC = BeamColumnAnalysis.WebCenterRight(c), pc = c.BeamLineOnColA + c.Right.DotProduct(c.ColA) * webC;
            bool Fits(AngleSize s)
            {
                double r = c.tw / 2 + s.A + (Tube ? Detailing.DefaultLeg(s.T, c.ColFaceTf) : 0); // toe welds on a tube
                return Math.Min(pc - r - c.ColAMin, c.ColAMax - (pc + r)) >= 0;
            }
            if (!Fits(a))
            {
                var smaller = AngleFamily.Equal.Where(s => s.A < a.A && s.A >= 50 && s.T <= Math.Min(a.T, 0.5 * d + 1e-9) && Fits(s)).OrderByDescending(s => s.A).ThenByDescending(s => s.T).FirstOrDefault();
                if (smaller != null) a = smaller;
            }
            double clear = BeamColumnAnalysis.ClearWeb(c);
            int nmax = (int)Math.Floor((clear - 2 * e1) / pitch) + 1;
            int ntarget = (int)Math.Ceiling((BeamColumnAnalysis.WebPlateDepth * c.hb - 2 * e1) / pitch - 1e-9) + 1;
            int n = Math.Max(2, Math.Min(nmax, ntarget));
            double H = 2 * e1 + (n - 1) * pitch;
            double w = AngleFamily.Gauge(a.A), wb = w;
            if (BuiltUp.ColWash(c) > 0)
            {
                // nuts of both bolts in the angle corner: the beam bolts go further from the heel, in a wider angle where they need it
                double Room(double x) { var L = new List<Check>(); AngleRules.CornerBolts(L, c, "", x, w, a.T, d, true); return L.Any(k => k.Level == Severity.Error) ? -1 : 1; }
                while (Room(wb) < 0 && wb < 200) wb += 5;
                if (a.A - wb < 1.2 * Detailing.D0(d)) a = AngleFamily.Equal.Where(s => s.A > a.A && s.T >= a.T && s.A - wb >= 1.2 * Detailing.D0(d) && Fits(s)).OrderBy(s => s.A).ThenBy(s => s.T).FirstOrDefault() ?? a;
                while (Room(wb) < 0 && wb < 200) wb += 5;   // the wider angle may be thicker
            }
            p["bolt"] = "M" + d; p["angle"] = a.Name; p.Set("rows", n); p.Set("p1", pitch); p.Set("e1", e1);
            p.Set("top", Math.Round((c.hb - H) / 2)); p.Set("gap", 10); p.Set("wb", wb); p.Set("wc", w);
            p.Set("welds", true); p.Set("kf", Detailing.DefaultLeg(a.T, c.ColFaceTf)); p["weldType"] = "Shop";
            Evaluate(ctx, p);
            return p;
        }

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var f = new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(c), Sym = "d" },
                new FieldDef("Bolts", "rows", "Number of bolt rows", FieldKind.Number, "") { Sym = "n" },
                new FieldDef("Bolts", "p1", "Pitch (vertical)") { Sym = "p1" },
                new FieldDef("Bolts", "e1", "Bolt to angle end (vertical)") { Sym = "e1" },
                new FieldDef("Bolts", "wb", "Beam bolts from the heel (leg on the beam web)") { Sym = "w1" },
                Tube ? null : new FieldDef("Bolts", "wc", "Column bolts from the heel (leg on the column)") { Sym = "w2" },
                new FieldDef("Bolts", "info_boltL", Tube ? "Bolt length" : "Bolt length (beam web / column)", FieldKind.Info),
                new FieldDef("Angles", "angle", "Angle (2 pcs)", FieldKind.Choice) { Options = AngleRules.Options(true, false), Sym = "L" },
                new FieldDef("Angles", "top", "Top below beam top") { Sym = "c" },
                new FieldDef("Angles", "gap", "Gap to column") { Sym = "g" },
                FieldDef.Size("Angles", "info_H", "Angle length", "", "top", "rows", "p1", "e1"),
            };
            if (Tube)
            {
                f.Add(new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool));
                f.Add(new FieldDef("Welds", "kf", "Weld leg (along the angle toes)") { Sym = "kf" });
                f.Add(new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } });
            }
            return f.Where(x => x != null).ToList();
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = (BeamColumnCtx)ctx; var L = new List<Check>();
            int d = BeamColumnAnalysis.BoltD(p);
            var a = AngleRules.Size(p, "angle");
            int n = p.I("rows"); double p1 = p.D("p1"), e1 = p.D("e1"), top = p.D("top"), gap = p.D("gap"), wb = p.D("wb"), wc = p.D("wc"), kf = p.D("kf");
            bool welds = Tube && p.B("welds");
            p["info_members"] = $"{BeamColumnAnalysis.Members(c)}\nbeam h={U.F(c.hb)}, tw={U.F(c.tw)}"
                + (c.Box ? $"\ntube section {U.F(c.ColDepthN)}×{U.F(c.ColFaceB)}×{U.F(c.ColFaceTf)}" : "");
            if (a == null) { L.Add(new Check(Severity.Error, "Unknown angle size: " + p.S("angle"))); return L; }
            double t = a.T, b = a.A;
            double H = 2 * e1 + (n - 1) * p1;
            var dims = BeamColumnAnalysis.Dims(c, d);
            double nut = dims.e / 2;
            double gripB = 2 * t + c.tw, gripC = t + BuiltUp.ColFlangeAt(c, c.tw / 2 + wc, d);
            double LB = BeamColumnAnalysis.BoltLength(c, d, gripB), LC = BeamColumnAnalysis.BoltLength(c, d, gripC + BuiltUp.ColWash(c));
            p["info_H"] = U.F(H);
            p["info_boltL"] = U.F(LB) + (Tube ? "" : " / " + U.F(LC));
            p.Set("H", H); p.Set("gripB", Math.Round(gripB, 2)); p.Set("gripC", Math.Round(gripC, 2)); p.Set("LB", LB); p.Set("LC", LC);

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            L.Add(Check.Rule(n >= 1, Severity.Error, $"Number of bolt rows {n} ≥ 1"));
            Detailing.EdgeMin(L, "e1", e1, d); Detailing.EdgeMax(L, "e1", e1, d, t);
            if (n >= 2) Detailing.Pitch(L, "p1", p1, d, false, Math.Min(t, c.tw));
            BeamColumnAnalysis.BetweenBeamFlanges(L, c, top, H);
            Between.Bolts(L, c, Between.FlangeRows(this, c, p), nut);
            Detailing.PinnedPlate(L, t, d);   // SCI P358: 8–10 mm cleats with M20 keep the joint pinned
            L.Add(Check.Rule(gap >= 10 - 1e-6, Severity.Warning, $"Gap beam end to column {U.F(gap)} ≥ 10 (SCI P358)"));
            // beam leg
            Detailing.EdgeMin(L, "Bolt to beam end", wb - gap, d);
            AngleRules.LegBolt(L, "Leg on the beam web", b, wb, a, d, nut);
            if (!Tube)
            {
                AngleRules.LegBolt(L, "Leg on the column", b, wc, a, d, nut);
                AngleRules.CornerBolts(L, c, "Beam and column bolts", wb, wc, t, d, BuiltUp.ColWash(c) > 0);
                Detailing.Pitch(L, "Column bolts cross centres", c.tw + 2 * wc, d, true, Math.Min(t, c.ColFaceTf), dbnMax: false);
            }

            // on the column
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            double sgn = c.Right.DotProduct(c.ColA);
            double pc = c.BeamLineOnColA + sgn * webC;
            double m = welds ? kf : 0;
            BeamColumnAnalysis.OnColumnFace(L, c, Web, m > 0 ? "Angles + welds" : "Angles", pc - c.tw / 2 - b - m, pc + c.tw / 2 + b + m, !Tube);
            var colBolts = new[] { pc - c.tw / 2 - wc, pc + c.tw / 2 + wc };
            if (Tube) BeamColumnAnalysis.TubeWall(L, c, "Angle leg", t);
            else if (Web) { BeamColumnAnalysis.BeamBetweenColumnFlanges(L, c, gap); AngleRules.ColumnWebBolts(L, c, colBolts, nut); }
            else AngleRules.ColumnFlangeBolts(L, c, colBolts, d, nut);

            if (welds)
            {
                Detailing.FilletWeld(L, "Angle toe weld", kf, t, c.ColFaceTf, H);
                L.Add(new Check(Severity.Info, "Angles welded along the toes only, with returns of 2·kf at the top; no weld along the top end or the heel, so the angles can bend (rotation of the pinned joint)"));
            }
            if (!Tube) L.Add(new Check(Severity.Info, "Bolts not preloaded, normal clearance holes (SCI P358)"));
            return L;
        }

        public void Prepare(Document doc, ParamSet p) => AngleRules.Prepare(doc, Tube && p.B("welds"), AngleRules.Size(p, "angle"));

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var c = (BeamColumnCtx)ctx;
            Evaluate(c, p);
            int d = BeamColumnAnalysis.BoltD(p); int n = p.I("rows");
            var a = AngleRules.Size(p, "angle") ?? throw new OokException("Unknown angle size: " + p.S("angle"));
            double p1 = p.D("p1"), e1 = p.D("e1"), top = p.D("top"), gap = p.D("gap"), wb = p.D("wb"), wc = p.D("wc"), H = p.D("H"), t = a.T;
            BeamColumnAnalysis.TrimBeam(doc, c, gap, rec);

            var R = c.Right; var Vv = c.V; var Out = -c.O;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            XYZ P(double x, double y, double r) => c.Pc + Out * U.Ft(x) + Vv * U.Ft(y) + R * U.Ft(r); // x from the column face, y from the beam line, r along Right
            double yA = c.yTop - top - H;
            var level = Place.LevelFor(doc, c.Beam, P(0, yA, 0));
            var ang = new Dictionary<int, FamilyInstance>();
            foreach (var s in new[] { 1, -1 })
            {
                // heel on the column face at the web face; leg A along the beam web, leg B along the column face, away from the web
                ang[s] = Place.Angle(doc, a, P(0, yA, webC + s * c.tw / 2), Vv, Out, R * s, H, level);
                rec.Parts.Add(ang[s].Id);
            }
            doc.Regenerate();
            for (int i = 0; i < n; i++)
            {
                double y = yA + H - e1 - i * p1;
                // web bolts: nut on the +Right angle, through both angles and the beam web
                rec.Parts.Add(Place.Bolt(doc, ang[1], P(wb, y, webC + c.tw / 2 + t), R, Vv, d, p.D("gripB"), p.D("LB")).Id);
                if (!Tube)
                    foreach (var s in new[] { 1, -1 })
                        // head on the angle, nut inside the column; on a tapered flange the head is inside, on the taper washer
                        rec.Parts.Add((BuiltUp.ColWash(c) > 0 ? Place.Bolt(doc, ang[s], P(t, y, webC + s * (c.tw / 2 + wc)), Out, Vv, d, p.D("gripC"), p.D("LC"))
                            : Place.Bolt(doc, c.Column, P(-c.ColFaceTf, y, webC + s * (c.tw / 2 + wc)), c.O, Vv, d, p.D("gripC"), p.D("LC"))).Id);
            }

            if (Tube && p.B("welds"))
            {
                int kf = p.I("kf"); bool site = p.S("weldType") == "Site";
                var nF = -c.O;
                foreach (var s in new[] { 1, -1 })
                {
                    double toe = webC + s * (c.tw / 2 + a.A);
                    try
                    {
                        rec.Parts.Add(Place.Weld(doc, c.Column, P(0, yA, toe), Vv, nF, R * s, H, kf, site).Id);
                        rec.Parts.Add(Place.Weld(doc, c.Column, P(0, yA + H, toe - s * 2 * kf), R * s, nF, Vv, 2 * kf, kf, site).Id); // return at the top
                    }
                    catch (Exception ex) { Log.Write("Angle weld: " + ex); Flow.Warnings.Add("A weld was not created: " + ex.Message); }
                }
            }
            return ang[1];
        }

        public void Restore(Document doc, ConnectionRecord rec) => BeamColumnAnalysis.RestoreBeam(doc, rec);
    }

    public class AngleCleatsToFlange : AngleCleats
    {
        public AngleCleatsToFlange() : base(false) { }
        public override string Kind => "BeamColumn.AngleCleats";
        public override string Title => "Double angle cleats to column flange";
        public override string Description => "Pinned. Two angles on the beam web, bolted to the beam web and to the column flange (SCI P358).";
        public override Sketch Preview => Sketch.ColumnBeam(120).Rect(110, 86, 50, 48, Sketch.Plate, true).Rect(110, 86, 8, 48, Sketch.Plate, true)
            .Dot(145, 96, 5, Sketch.Bolt).Dot(145, 110, 5, Sketch.Bolt).Dot(145, 124, 5, Sketch.Bolt)
            .BoltH(101, 118, 96).BoltH(101, 118, 110).BoltH(101, 118, 124);
    }

    public class AngleCleatsToWeb : AngleCleats
    {
        public AngleCleatsToWeb() : base(true) { }
        public override string Kind => "BeamColumn.AngleCleatsWeb";
        public override string Title => "Double angle cleats to column web";
        public override string Description => "Pinned. Two angles on the beam web, bolted to the beam web and to the column web between the flanges.";
        public override Sketch Preview => Sketch.ColumnWebBeam(87).Rect(77, 86, 50, 48, Sketch.Plate, true).Rect(77, 86, 8, 48, Sketch.Plate, true)
            .Dot(112, 96, 5, Sketch.Bolt).Dot(112, 110, 5, Sketch.Bolt).Dot(112, 124, 5, Sketch.Bolt)
            .BoltH(68, 85, 96).BoltH(68, 85, 110).BoltH(68, 85, 124);
    }

    /// <summary>H4: double angle cleats welded to the wall of a square/rectangular tube column, bolted to the beam web.</summary>
    public class AngleCleatsToTube : AngleCleats
    {
        public AngleCleatsToTube() : base(false) { }
        protected override bool Tube => true;
        public override string Kind => "BeamColumn.AngleCleatsTube";
        public override string Title => "Double angle cleats welded to square tube";
        public override string Description => "Pinned. Two angles welded to the tube wall along their toes, bolted to the beam web.";
        public override Sketch Preview => Sketch.SquareTubeBeam(120).Rect(110, 86, 50, 48, Sketch.Plate, true).Rect(110, 86, 8, 48, Sketch.Plate, true)
            .Dot(145, 96, 5, Sketch.Bolt).Dot(145, 110, 5, Sketch.Bolt).Dot(145, 124, 5, Sketch.Bolt).Solid(110, 86, 3, 48, Sketch.Ink);
    }
}
