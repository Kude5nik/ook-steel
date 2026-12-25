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
    /// <summary>R1: extended end plate (rigid). Full-depth plate extended above and below the beam, welded all round the beam
    /// (flanges and web), bolted to the column flange with 2 bolts per row: one row outside and one inside each beam flange,
    /// optional middle rows. Column web stiffeners opposite the beam flanges (both sides of the column web).
    /// No strength calculation: proportions follow common practice (SCI P398 / EN 1993-1-8 detailing rules).</summary>
    public class ExtendedEndPlate : IConnectionType, IDimViews, IMemberViews
    {
        /// <summary>R2 flush end plate: plate only slightly deeper than the beam, bolt rows only between the flanges.</summary>
        protected readonly bool Flush;
        public ExtendedEndPlate() : this(false) { }
        protected ExtendedEndPlate(bool flush) { Flush = flush; }
        public virtual string Kind => "BeamColumn.ExtendedEndPlate";
        public virtual string Title => "Extended end plate to column flange";
        public virtual string Description => "Rigid. Plate extended above and below the beam, welded to the beam, bolted to the column flange; column stiffeners.";
        public virtual Sketch Preview => Sketch.ColumnBeam(122).Solid(110, 40, 10, 140, Sketch.Plate).Rect(110, 40, 10, 140, Sketch.Plate)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Weld(120, 70, 6, -6).Weld(120, 150, 6, 6)
            .BoltH(120, 101, 55).BoltH(120, 101, 92).BoltH(120, 101, 128).BoltH(120, 101, 165);
        public IList<(string, BuiltInCategory)> MemberPrompts => new List<(string, BuiltInCategory)>
        { ("Select the column", BuiltInCategory.OST_StructuralColumns), ("Select the beam", BuiltInCategory.OST_StructuralFraming) };

        public virtual object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            BeamColumnAnalysis.Require(c, false, MaxSlope, 0.5, false, Title, null);
            BuiltUp.Gate(Kind, c);
            return c;
        }

        /// <summary>Largest beam slope (degrees).</summary>
        public double MaxSlope { get; set; } = Sloped.Max;
        /// <summary>The beam as it meets the end plate atMm from the column face: seen in the plumb cut, or (R6) as it is, the plate square to it.</summary>
        protected virtual BeamColumnCtx View(BeamColumnCtx c, double atMm) => c.Plumb(atMm);
        /// <summary>Sloped beam: how far a flange leans toward a nut beside it (over the height of nut, washer and bolt end), mm.</summary>
        static double Lean(BeamColumnCtx c, double e, double m, double h) => c.PlumbCut ? (m + h + 8) * Math.Sqrt(c.PlumbK * c.PlumbK - 1) : 0;

        protected static double ColWebZone(BeamColumnCtx c) => U.Mm(c.Col.Tw) / 2 + c.ColR;
        protected static double Thick(double min) => BeamColumnAnalysis.Thicknesses.Where(t => t >= min - 1e-9).DefaultIfEmpty(BeamColumnAnalysis.Thicknesses.Last()).First();
        protected static double HalfL(BeamColumnCtx c) => U.Mm(c.Bm.Outer(-c.Right)); // beam flange edge left of the location line
        protected static double HalfR(BeamColumnCtx c) => U.Mm(c.Bm.Outer(c.Right));

        /// <summary>Weld run inside a beam flange, from the tip to the root radius (mm).</summary>
        protected static double InnerRun(BeamColumnCtx c) => Math.Min(HalfL(c) - c.tw / 2, HalfR(c) - c.tw / 2) - c.r;
        /// <summary>Default leg kept within 1.2·t of the beam part and short enough for the run (length ≥ 6a), not under 5.</summary>
        protected static double FitLeg(double kf, double t, double run)
        {
            kf = Math.Min(kf, Math.Floor(1.2 * t + 1e-9));
            while (kf > 5 && 6 * 0.7 * kf > run) kf--;
            return Math.Max(5, kf);
        }

        /// <summary>Lower end of the column, mm from the beam line at the column face (up is positive).</summary>
        protected static double ColumnEnd(BeamColumnCtx c) => -ColumnTop.Height(c, -c.Up, c.ColAxisPt) - U.Mm((c.Pc - c.ColAxisPt).DotProduct(c.Up));

        /// <summary>The tick "Bolt row below the beam" (Pavel 2026-12-23): R1 and D1 can have the plate extended at the top only.</summary>
        protected virtual bool CanDropLower => !Flush && GetType() == typeof(ExtendedEndPlate);
        /// <summary>Connections built before the tick existed have the row.</summary>
        static bool Lower(ParamSet p) => !p.ContainsKey("below") || p.B("below");

        /// <summary>The tick "Bearing seat" (Pavel 2026-12-22): the end plate stands on a plate welded to the column, as in P6.</summary>
        bool CanSeat => BoltsToColumn && ColumnStiffening;

        public virtual ParamSet Defaults(Document doc, object ctx)
        {
            var c = View((BeamColumnCtx)ctx, 20); var p = new ParamSet();
            int d = Math.Max(20, BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes));
            if (c.BoltSizes.Count > 0 && !c.BoltSizes.Contains(d)) d = c.BoltSizes.OrderBy(x => Math.Abs(x - d)).First();
            double d0 = Detailing.D0(d);
            var dims = BeamColumnAnalysis.Dims(c, d);
            double tp = Thick(d);
            double kff = FitLeg(Detailing.DefaultLeg(tp, Math.Min(c.tfTop, c.tfBot)), Math.Min(c.tfTop, c.tfBot), InnerRun(c));
            double kfw = Detailing.DefaultLeg(tp, c.tw);
            double mx = U.Ceil5(Math.Max(kff + 1.5 * d, Math.Max(kff, Lean(c, dims.e, dims.m, dims.h)) + dims.e / 2 + 2) + BuiltUp.BeamMore(c, 0, 0) / 2);
            double ex = U.Ceil5(1.5 * d0);
            double half = Math.Max(c.tw / 2 + Math.Max(kfw, c.r) + dims.e / 2 + 2, (c.Box || c.Round ? 0 : ColWebZone(c)) + dims.e / 2 + 2);
            double g = Math.Max(90, Math.Max(U.Ceil5(2 * half), U.Ceil5(2.4 * d0)));
            double bf = HalfL(c) + HalfR(c), colW = c.ColAMax - c.ColAMin;
            double room = Math.Max(colW, bf);   // never wider than the column face (or the beam flange on a narrower column)
            double B = Math.Max(bf, Math.Min(Math.Max(U.Ceil5(bf + 2 * (kff + 5)), g + 2 * U.Ceil5(1.5 * d0)), room)); // flange fillet welds wrap round the flange tips on the plate
            g = Math.Max(g, U.Ceil5(B - 2 * Detailing.MaxEdge(d, tp))); // wide plate: edge distance within the upper limit
            double e2 = Math.Floor((B - g) / 2);
            double span = (c.yTop - c.tfTop - mx) - (c.yBot + c.tfBot + mx);
            int mid = span > 300 ? (int)Math.Ceiling(span / Math.Min(250, Detailing.MaxPitch(d, Math.Min(tp, OtherT(c, tp))))) - 1 : 0;
            if (BoltsToColumn && !(c.Box || c.Round) && c.Near != null && c.Near.Plates.Count > 0) (mx, mid) = ClearRows(c, d, mx, mid, dims.e / 2, Math.Min(tp, OtherT(c, tp)));
            if (Flush) ex = U.Ceil5(kff); // plate just deep enough for the outer flange welds
            p["bolt"] = "M" + d; p.Set("g", g); p.Set("mx", mx); p.Set("ex", ex); p.Set("e2", e2); p.Set("mid", mid);
            if (CanDropLower) p.Set("below", true);
            if (CanCapTop(c))
            {
                var c0 = (BeamColumnCtx)ctx; var t = CapCtx.Of(c0); double tc = Thick(Math.Max(12, Math.Max(c.tfTop, c.tfBot))), top = Between.Z(c0, c0.Pc) + c0.yTop;
                bool beside = c.Near != null && c.Near.Plates.Any(r => r.Cap && Math.Abs(r.At(c0) + r.T / 2 - top) < 30);   // the plate of the beam at the other flange
                p["capST"] = U.F(tc); p.Set("capSK", Detailing.DefaultLeg(tc, Math.Min(t.Tf, t.WebT)));
                p.Set("capS", beside || c.Near?.Capped != true && c.Near?.NoCap == null && c.Near?.NoStiff != true && c.Near?.NoCapS != true && Capped.AtColumnTop(doc, t));
                p.Set("capOwn", !beside); p.Set("capI", beside ? c.Near.Plates.Any(r => r.Cap && r.Leans) : FlushCap.Inclined(doc, c0));
            }
            p["tp"] = U.F(tp);
            if (GetType() == typeof(ExtendedEndPlate) && InclinedRib.Suits(doc, (BeamColumnCtx)ctx)) p.Set("stI", true);
            p.Set("stiff", c.Near?.NoStiff != true); p.Set("stiffBy", c.Near?.StiffBy == true); if (c.Near?.Ribs != null) p[RibPlan.Key] = c.Near.Ribs; p["tst"] = U.F(Thick(Math.Max(c.tfTop, c.tfBot)));
            p.Set("welds", true); p.Set("kff", kff); p.Set("kfw", kfw); p["weldType"] = "Shop";
            p.Set("mx", Math.Max(p.D("mx"), U.Ceil5(SocketMx((BeamColumnCtx)ctx, p, p.B("capS") && p.B("capOwn") && p.B("capI") ? p.D("capST") : 0))));
            p["webRf"] = "None"; p["trf"] = U.F(Thick(U.Mm(c.Col?.Tw ?? 0)));
            if (CanSeat)
            {
                double ts = Thick(tp + 15), ks = Detailing.DefaultLeg(ts, c.ColFaceTf);
                p.Set("seat", false); p["seT"] = U.F(ts); p.Set("seK", ks); p.Set("seH", Math.Ceiling(Math.Max(120, 0.4 * c.hb) / 10) * 10);
                p.Set("seB", Math.Floor(Math.Min(B, colW - 2 * (ks + 3))));
            }
            Evaluate(ctx, p);
            return p;
        }

        public virtual List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
            var L = new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(c), Sym = "d" },
                new FieldDef("Bolts", "g", "Gauge (horizontal)") { Sym = "p2" },
                new FieldDef("Bolts", "mx", "Bolt row to beam flange face") { Sym = "mx" },
                Flush ? new FieldDef("Plate", "ex", "Plate beyond the beam flanges") { Sym = "ex" } : new FieldDef("Bolts", "ex", "Plate edge beyond the outer rows") { Sym = "ex" },
                new FieldDef("Bolts", "e2", "Bolt to plate edge (horizontal)") { Sym = "e2" },
                new FieldDef("Bolts", "mid", "Middle bolt rows", FieldKind.Number, ""),
                new FieldDef("Bolts", "info_boltL", "Bolt length", FieldKind.Info),
                new FieldDef("Plate", "tp", "End plate thickness", FieldKind.Choice) { Options = th, Sym = "tp" },
                FieldDef.Size("Plate", "info_H", "Plate height", "", null, "ex", "mx"),
                FieldDef.Size("Plate", "info_W", "Plate width", "", null, "e2", "g"),
                CanCapTop(c) ? new FieldDef("Column top", "capS", "Cap plate instead of the top stiffener, flush with the beam", FieldKind.Bool) : null,
                CanCapTop(c) ? new FieldDef("Column top", "capST", "Cap plate thickness", FieldKind.Choice) { Options = th, Needs = new[] { "capS" } } : null,
                CanCapTop(c) && c.Near?.Plates.Any(r => r.Cap) != true && FlushCap.Inclined(doc, c) ? new FieldDef("Column top", "capI", FlushCap.InclinedName, FieldKind.Bool) { Needs = new[] { "capS" } } : null,
                CanCapTop(c) ? new FieldDef("Column top", "capSK", "Weld leg, column to cap plate") { Needs = new[] { "capS", "welds" } } : null,
                new FieldDef("Column", "stiff", "Column stiffeners opposite the beam flanges", FieldKind.Bool),
                new FieldDef("Column", "tst", "Stiffener thickness", FieldKind.Choice) { Options = th, Sym = "ts" },
                new FieldDef("Column", "webRf", "Column web reinforcement", FieldKind.Choice) { Options = ColumnWeb.Options },
                new FieldDef("Column", "trf", "Reinforcement thickness", FieldKind.Choice) { Options = th },
                new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool),
                new FieldDef("Welds", "kff", "Weld leg, beam flanges") { Sym = "kf1" },
                new FieldDef("Welds", "kfw", "Weld leg, beam web and stiffeners") { Sym = "kf2" },
                new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } },
            };
            L.RemoveAll(f => f == null);
            if (CanDropLower) L.Insert(L.FindIndex(f => f.Key == "mid") + 1, new FieldDef("Bolts", "below", "Bolt row below the beam (plate extended at the bottom)", FieldKind.Bool));
            if (CanSeat)
            {
                L.InsertRange(L.FindIndex(f => f.Group == "Welds"), new[]
                {
                    new FieldDef("Bearing seat", "seat", "Bearing seat under the end plate", FieldKind.Bool),
                    new FieldDef("Bearing seat", "seT", "Seat thickness (projection from the column)", FieldKind.Choice) { Options = th, Sym = "ts" },
                    new FieldDef("Bearing seat", "seB", "Seat width") { Sym = "bs" },
                    new FieldDef("Bearing seat", "seH", "Seat height") { Sym = "hs" },
                });
                L.Insert(L.FindIndex(f => f.Key == "weldType"), new FieldDef("Welds", "seK", "Weld leg, seat to column") { Sym = "kfs" });
            }
            return L;
        }

        public virtual IList<(string name, Sketch sketch)> DimViews => WithCap(0);
        IList<(string name, Sketch sketch)> WithCap(double rise, int? far = null)
        {
            var L = DimSketches.WithSeat(DimSketches.ExtendedEndPlate(Flush, false));
            return GetType() == typeof(ExtendedEndPlate) ? L.Concat(new[] { CapSketches.DimsTop(rise, true, far) }).ToList() : L;
        }
        public bool ChannelBeams => false;
        public Sketch PreviewFor(object ctx) => Preview;
        public IList<(string name, Sketch sketch)> DimViewsFor(object ctx) => GetType() == typeof(ExtendedEndPlate) ? WithCap(Capped.Rise(ctx), Capped.Far(ctx)) : DimViews;

        /// <summary>How the plate height follows from the other sizes (shown in the window).</summary>
        protected virtual string HeightRule => Flush ? "h + 2·ex" : "h + 2·(mx + ex)";

        // ---- hooks for subtypes built on this one (R5 haunch) ----
        /// <summary>Bottom edge of the end plate, relative to the beam location line (mm).</summary>
        protected virtual double PlateBottom(BeamColumnCtx c, ParamSet p) => c.yBot - (Lower(p) ? p.D("ext") : U.Ceil5(Math.Max(5, p.D("kff"))));
        /// <summary>All bolt rows (mm, top to bottom; NaN = none).</summary>
        protected virtual List<double> BoltRows(BeamColumnCtx c, ParamSet p) => Rows(c, p);
        /// <summary>Half width of a gap around the web centre in the weld under the bottom flange (a haunch web there).</summary>
        protected virtual double UnderFlangeGap(BeamColumnCtx c, ParamSet p) => 0;
        /// <summary>Column stiffener opposite the beam bottom flange (R5 has it at the haunch flange instead).</summary>
        protected virtual bool BottomFlangeStiffener => true;
        /// <summary>Column stiffener opposite the beam top flange (T6: the cap plate takes its place).</summary>
        protected virtual bool TopFlangeStiffener => true;
        /// <summary>Element that carries the end plate (null: a reference plane).</summary>
        protected virtual Element PlateHost(BeamColumnCtx c) => c.Round ? null : c.Column;   // round tube (stub end): no flat face
        /// <summary>Cuts the end of a sloped beam parallel to the column face, tp from it.</summary>
        protected virtual void CutPlumb(Document doc, BeamColumnCtx c0, double tp, ConnectionRecord rec) => BeamColumnAnalysis.TrimBeamPlumb(doc, c0, tp, rec);
        /// <summary>The same where the column ends at the beam top: coping by the column would leave the top flange uncut.</summary>
        protected static void CutPlumbFree(Document doc, BeamColumnCtx c0, double tp, ConnectionRecord rec)
        {
            BeamColumnAnalysis.TrimBeam(doc, c0, -(c0.hb * Math.Tan(c0.SlopeDeg * Math.PI / 180) + 20), rec);
            if (!Place.CutByPlane(doc, c0.Beam, c0.Pc + c0.N * U.Ft(tp), -c0.N, c0.Up, false))
                throw new OokException("Revit could not cut the end of the sloped beam parallel to the column face.");
        }
        /// <summary>The beam as the column web sees it (compression flange level), for web reinforcement.</summary>
        protected virtual BeamColumnCtx ForColumnWeb(BeamColumnCtx c, ParamSet p) => c;
        /// <summary>Extra parts after the end plate, bolts and welds (inside the same transaction).</summary>
        protected virtual void BuildExtra(Document doc, BeamColumnCtx c, BeamColumnCtx c0, ParamSet p, ConnectionRecord rec, FamilyInstance plate, List<string> notes) { }
        /// <summary>false: the end plate is bolted to another plate, not to the column (R6 stub splice); column-side bolt checks are skipped.</summary>
        protected virtual bool BoltsToColumn => true;
        /// <summary>The tick "Cap plate instead of the top stiffener" (Pavel 2026-12-24), column that ends at the beam top: the plate is flush with the beam top,
        /// so there is no bolt row above the beam and the end plate runs on below it. R1 and D1.
        /// capOwn: this side builds the plate; capLow: the beam lies lower and keeps its stiffener; capJoin: a little lower, the plate serves as its stiffener too; capOff: so much lower that nothing changes (D1).</summary>
        bool CanCapTop(BeamColumnCtx c) => GetType() == typeof(ExtendedEndPlate) && BoltsToColumn && c.Col != null && !c.Box && !c.Round;
        internal static bool TopFlush(ParamSet p) => p.B("capS") && !p.B("capOff");
        /// <summary>Clamped thickness of the bolts (mm).</summary>
        /// <summary>Thickness of the part the end plate is bolted to: the column flange, or the other plate of a splice.</summary>
        protected virtual double OtherT(BeamColumnCtx c, double tp) => c.ColFaceTf;
        protected virtual double Grip(BeamColumnCtx c, ParamSet p) => p.D("tp") + BuiltUp.ColFlangeAt(c, p.D("g") / 2, BeamColumnAnalysis.BoltD(p));
        /// <summary>Beam flanges that get a column stiffener (outer face, thickness, outward normal). D1: a flange at the level of a
        /// stiffener of the other beam has none of its own.</summary>
        IList<(double, double, XYZ)> StiffLevels(BeamColumnCtx c, ParamSet p)
        {
            var l = new List<(double, double, XYZ)>();
            if (!p.B("skipTop") && (!TopFlush(p) || p.B("capLow") && !p.B("capJoin"))) l.Add((c.yTop, c.tfTop, c.V));
            if (BottomFlangeStiffener && !p.B("skipBot")) l.Add((c.yBot, c.tfBot, -c.V));
            return l;
        }
        /// <summary>Inclined column stiffeners and cap plate: how much nearer to the bolts they are behind the column flange, at the bolt heads, than the beam flange is at the plate.</summary>
        double InnerLean(BeamColumnCtx c, double tp) => (tp + c.ColFaceTf + 15) * Math.Tan(c.SlopeDeg * Math.PI / 180);
        /// <summary>Sloped beam: least mx at which a socket goes over the nuts beside the beam flanges and over the heads beside the inclined column stiffeners and
        /// cap plate (tc, 0: none). 0 for a level beam: the other rules leave more.</summary>
        internal double SocketMx(BeamColumnCtx c0, ParamSet p, double tc)
        {
            if (c0.SlopeDeg < 0.5) return 0;
            var c = View(c0, p.D("tp")); int d = BeamColumnAnalysis.BoltD(p); var dm = BeamColumnAnalysis.Dims(c, d);
            double tan = Math.Tan(c0.SlopeDeg * Math.PI / 180), least = c.PlumbCut ? Erection.SocketRoom(d, dm, tan) : 0, head = Erection.SocketRoom(d, dm, tan, p.D("tp") + c0.ColFaceTf);
            if (!BoltsToColumn) return least;
            if (tc > 0 && c0.O.DotProduct(c0.Up) < 0) least = Math.Max(least, head + tc - c.tfTop);   // under a beam that rises from the column its cap plate comes down over the heads
            if (p.B("stI") && p.B("stiff")) least = Math.Max(least, head + (p.D("tst") - Math.Min(c.tfTop, c.tfBot)) / 2);
            return least;
        }
        /// <summary>The column stiffeners that Build makes, for the connections beside this one.</summary>
        internal virtual List<ColumnPlate> ColumnPlates(BeamColumnCtx ctx, ParamSet p)
        {
            var res = new List<ColumnPlate>(); if (!ColumnStiffening || !TopFlangeStiffener) return res;
            if (TopFlush(p) && p.B("capOwn")) res.Add(FlushCap.Plate(ctx, p, p.D("capST"), p.B("welds") ? p.D("capSK") : 0));
            if (!p.B("stiff")) return res;
            var c = AtColumn(View(ctx, p.D("tp")));
            if (p.B("stI")) { res.AddRange(StiffLevels(c, p).Select(l => InclinedRib.Plate(ctx, l.Item3.DotProduct(c.V) > 0, p.D("tst"), p.B("welds") ? p.D("kfw") : 0))); return RibPlan.Of(res, p); }
            res.AddRange(StiffLevels(c, p).Select(l => Between.Plate(c, l.Item1, l.Item2, l.Item3, p.D("tst"), p.B("welds") ? p.D("kfw") : 0)));
            return RibPlan.Of(res, p);
        }
        /// <summary>The beam as the end plate sees it (R6: the face moved out to the stub end).</summary>
        protected virtual BeamColumnCtx AtPlate(BeamColumnCtx c, ParamSet p) => c;
        /// <summary>The beam (or stub) at the column face, for the column stiffeners.</summary>
        protected virtual BeamColumnCtx AtColumn(BeamColumnCtx c) => c;
        /// <summary>false: no column stiffeners or web reinforcement (S3: through diaphragms of a tube column instead).</summary>
        protected virtual bool ColumnStiffening => true;

        /// <summary>Whole millimetres from the bottom flange, and with it from the lower plate edge, so that the plate is drilled to whole numbers. Flange
        /// thicknesses like 10.7 mm and sloped beams give fractions; the row moves away from its flange, less than 1 mm.</summary>
        protected static double Whole(BeamColumnCtx c, double y, int away = 0)
        {
            double r = y - c.yBot; return c.yBot + (away > 0 ? Math.Ceiling(r - 1e-6) : away < 0 ? Math.Floor(r + 1e-6) : Math.Round(r));
        }

        /// <summary>Beside column stiffeners of another connection: the nearest rows whose bolt heads clear them, first by one middle row more or less.</summary>
        (double mx, int mid) ClearRows(BeamColumnCtx c, int d, double mx, int mid, double nut, double tmin)
        {
            double inner = c.hb - c.tfTop - c.tfBot, least = 2.4 * Detailing.D0(d), most = mid > 0 ? Detailing.MaxPitch(d, tmin) : 300;
            foreach (var (add, n) in Enumerable.Range(0, 7).SelectMany(i => new[] { 0, -1, 1 }.Select(k => (add: 5 * i, n: mid + k))).Where(x => x.n >= 0).OrderBy(x => x.add + 12 * Math.Abs(x.n - mid)))
            {
                double x = mx + add, pitch = (inner - 2 * x) / (n + 1); if (pitch < least || pitch > most) continue;
                var p = new ParamSet(); p.Set("mx", x); p.Set("mid", n); p.Set("flush", Flush); var L = new List<Check>();
                Between.Bolts(L, c, Rows(c, p).Where(y => !double.IsNaN(y)), nut);
                if (L.All(k => k.Level < Severity.Warning)) return (x, n);
            }
            return (mx, mid);
        }

        /// <summary>Middle bolt rows of this beam. D1 with beams of different depth: the number typed is for the deeper one, the other gets about the same pitch.</summary>
        static int Mid(BeamColumnCtx c, ParamSet p)
        {
            int mid = Math.Max(0, p.I("mid")); if (mid == 0 || c.DeepH <= c.hb / c.PlumbK + 1) return mid;
            double off = c.tfTop + c.tfBot + 2 * p.D("mx"), pitch = (c.DeepH * c.PlumbK - off) / (mid + 1);
            return pitch <= 0 ? mid : Math.Max(0, Math.Min(mid, (int)Math.Round((c.hb - off) / pitch) - 1));
        }

        /// <summary>Bolt row heights relative to the beam location line (mm), top to bottom.</summary>
        protected static List<double> Rows(BeamColumnCtx c, ParamSet p)
        {
            double mx = p.D("mx"); int mid = Mid(c, p);
            double r2 = Whole(c, c.yTop - c.tfTop - mx, -1), r3 = Whole(c, c.yBot + c.tfBot + mx, 1);
            var rows = new List<double> { Whole(c, c.yTop + mx, 1), r2 };
            for (int i = 1; i <= mid; i++) rows.Add(Whole(c, r2 - (r2 - r3) * i / (mid + 1)));
            rows.Add(r3); rows.Add(c.yBot - mx);
            if (p.B("flush")) { rows.RemoveAt(rows.Count - 1); rows.RemoveAt(0); rows.Insert(0, double.NaN); rows.Add(double.NaN); }
            else if (!Lower(p)) rows[rows.Count - 1] = double.NaN;
            if (TopFlush(p)) rows[0] = double.NaN;
            return rows;
        }

        public virtual List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = View((BeamColumnCtx)ctx, p.D("tp")); var L = new List<Check>();
            if (c.PlumbCut) L.Add(new Check(Severity.Info, $"Sloped beam {U.F(((BeamColumnCtx)ctx).SlopeDeg)}°: beam end cut parallel to the column face; depths measured vertically in that cut"));
            Sloped.Note(L, (BeamColumnCtx)ctx); p.Set("sloped", Sloped.Is((BeamColumnCtx)ctx));
            int d = BeamColumnAnalysis.BoltD(p); double d0 = Detailing.D0(d);
            double g = p.D("g"), mx = p.D("mx"), ex = p.D("ex"), e2 = p.D("e2"), tp = p.D("tp"), tst = p.D("tst"), kff = p.D("kff"), kfw = p.D("kfw");
            int mid = p.I("mid") < 0 ? -1 : Mid(c, p); bool welds = p.B("welds"), stiff = p.B("stiff");
            p.Set("flush", Flush);
            double ext = Flush ? ex : mx + ex, B = g + 2 * e2;
            p.Set("ext", ext);
            double H = Math.Ceiling(c.yTop + (TopFlush(p) ? 0 : ext) - PlateBottom(c, p) - 0.01); // whole mm: the top edge takes the rounding
            var dims = BeamColumnAnalysis.Dims(c, d); double nut = dims.e / 2;
            double grip = Grip(c, p), boltL = BeamColumnAnalysis.BoltLength(c, d, grip + (BoltsToColumn ? BuiltUp.ColWash(c) : 0));
            p["info_members"] = $"{BeamColumnAnalysis.Members(c)}\nbeam h={U.F(c.hb)}, b={U.F(HalfL(c) + HalfR(c))}, tf={U.F(c.tfTop)}, tw={U.F(c.tw)}";
            p["info_plate"] = $"{U.F(tp)} × {U.F(H)} × {U.F(B)}";
            p["info_H"] = U.F(H);
            p["info_W"] = U.F(B);
            p["info_boltL"] = U.F(boltL);
            p.Set("H", H); p.Set("B", B); p.Set("ext", ext); p.Set("boltL", boltL); p.Set("grip", Math.Round(grip, 2));

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            L.Add(Check.Rule(mid >= 0, Severity.Error, "Middle bolt rows ≥ 0"));
            double tmin = Math.Min(tp, OtherT(c, tp));
            if (Flush) L.Add(Check.Rule(!welds || ex >= kff - 1e-6, Severity.Error, $"Plate beyond the beam flanges {U.F(ex)} ≥ flange weld leg {U.F(kff)}"));
            else { Detailing.EdgeMin(L, "Plate edge beyond the outer rows", ex, d); Detailing.EdgeMax(L, "Plate edge beyond the outer rows", ex, d, tp); }
            if (CanDropLower && !Lower(p)) L.Add(new Check(Severity.Info, "Plate extended at the top only: for a moment that always pulls the top flange. If it can turn round (wind, earthquake), keep the bolt row below the beam"));
            Detailing.EdgeMin(L, "e2", e2, d); Detailing.EdgeMax(L, "e2", e2, d, tp);
            Detailing.Pitch(L, "Gauge p2", g, d, true, tmin);
            var rows = Rows(c, p);
            if (mid > 0) Detailing.Pitch(L, "Middle rows pitch", rows[1] - rows[2], d, false, tmin);
            else if (rows[1] - rows[2] > 2.2 * d0)
                L.Add(Check.Rule(rows[1] - rows[2] <= 300, Severity.Warning, $"Inner rows {U.F(rows[1] - rows[2])} apart: add middle rows for a deep beam"));
            L.Add(Check.Rule(rows[1] - rows[2] >= 2.2 * d0 - 1e-6, Severity.Error, $"Inner bolt rows fit between the beam flanges: {U.F(rows[1] - rows[2])} ≥ 2.2·d0 = {U.F(2.2 * d0)}").NormIf(rows[1] - rows[2] >= 2 * d));
            L.Add(Check.Rule(tp >= 0.8 * d - 1e-9, Severity.Warning, $"End plate t = {U.F(tp)} ≥ 0.8·d = {U.F(0.8 * d)} (thin plates need a calculation)"));

            // bolts next to the beam flanges and web
            double kfFl = (welds ? kff : 0) + BuiltUp.BeamMore(c, g / 2, nut), kfWb = welds ? kfw : 0;
            L.Add(Check.Rule(mx - d0 / 2 >= kfFl - 1e-6, Severity.Error, $"Holes clear the beam flange{(welds ? " weld" : "")}: {U.F(mx - d0 / 2)} ≥ {U.F(kfFl)}"));
            L.Add(Check.Rule(mx >= kfFl + nut + 2 - 1e-6, Severity.Warning, $"Nut clears the beam flange{(welds ? " weld" : "")} (spanner): {U.F(mx)} ≥ {U.F(kfFl + nut + 2)}"));
            double lean = Lean(c, dims.e, dims.m, dims.h);
            if (lean > 0) lean += BuiltUp.BeamMore(c, g / 2, nut);
            if (lean > kfFl) L.Add(Check.Rule(mx >= lean + nut + 2 - 1e-6, Severity.Warning, $"Nuts clear the sloped beam flange: {U.F(mx)} ≥ {U.F(lean + nut + 2)}"));
            double inner = g / 2 - c.tw / 2 - Math.Max(kfWb, c.r);
            L.Add(Check.Rule(inner >= nut + 2 - 1e-6, Severity.Warning, $"Inner nuts clear the beam web{(welds ? " weld" : "")} and root radius: {U.F(inner)} ≥ {U.F(nut + 2)}"));
            double bfMin = 2 * Math.Min(HalfL(c), HalfR(c));
            L.Add(Check.Width(B - bfMin, false, $"Plate width {U.F(B)} ≥ beam flange width {U.F(bfMin)} (flange welded over its full width)"));

            // column side
            if (BoltsToColumn)
            {
                double webC = BeamColumnAnalysis.WebCenterRight(c), sgn = c.Right.DotProduct(c.ColA);
                double pc = c.BeamLineOnColA + sgn * webC;
                BeamColumnAnalysis.OnColumnFace(L, c, false, "Plate", pc - B / 2, pc + B / 2, true);
                double wc = U.Mm(c.Col.WebCenter);
                Detailing.ClearOfRoot(L, "Column web", Math.Min(Math.Abs(pc - g / 2 - wc), Math.Abs(pc + g / 2 - wc)) - ColWebZone(c), d, nut);
                Detailing.EdgeMin(L, "Column flange edge distance", Math.Min(pc - g / 2 - c.ColAMin, c.ColAMax - (pc + g / 2)), d, Detailing.Rolled);
            }

            if (CanSeat && p.B("seat"))
            {
                double ts = p.D("seT"), bs = p.D("seB"), hs = p.D("seH"), ks = p.D("seK"), m = welds ? ks : 0;
                double webC = BeamColumnAnalysis.WebCenterRight(c), pc = c.BeamLineOnColA + c.Right.DotProduct(c.ColA) * webC;
                L.Add(Check.Rule(ts >= tp + 10 - 1e-6, ts < tp ? Severity.Error : Severity.Warning, $"Seat projects beyond the end plate: t seat {U.F(ts)} ≥ t plate + 10 = {U.F(tp + 10)}"));
                L.Add(Check.Rule(hs >= 100 - 1e-6, Severity.Warning, $"Seat height {U.F(hs)} ≥ 100 (weld length)"));
                L.Add(Check.Rule(bs >= g + d - 1e-6, Severity.Warning, $"Seat width {U.F(bs)} ≥ p2 + d = {U.F(g + d)} (even bearing under the end plate)"));
                BeamColumnAnalysis.OnColumnFace(L, c, false, welds ? "Seat + welds" : "Seat", pc - bs / 2 - m, pc + bs / 2 + m);
                double above = PlateBottom(c, p) - hs - m - ColumnEnd((BeamColumnCtx)ctx);
                L.Add(Check.Rule(above >= -1e-6, Severity.Error, $"Seat above the column end: free {U.F(above)} ≥ 0"));
                if (welds) Detailing.FilletWeld(L, "Seat to column weld", ks, ts, c.ColFaceTf, hs);
                L.Add(new Check(Severity.Info, "The seat takes the shear, the bolts take the moment: lower edge of the end plate planed and tight on the seat; seat welds by calculation"));
            }

            if (BoltsToColumn && !(c.Box || c.Round)) Between.Bolts(L, c, BoltRows(c, p).Where(y => !double.IsNaN(y)), nut);
            if (ColumnStiffening) { var own = ColumnPlates((BeamColumnCtx)ctx, p); Between.Stiffeners(L, c, own); RibPlan.Evaluate(L, c, p, own, BoltsToColumn ? BoltRows(c, p) : null, nut); }
            if (TopFlush(p))
            {
                double tc = p.D("capST"), kc = welds ? p.D("capSK") : 0;
                if (p.B("capOwn")) FlushCap.Evaluate(L, (BeamColumnCtx)ctx, p, tc, p.D("capSK"));
                if (c.Near?.Capped == true && p.B("capOwn")) L.Add(new Check(Severity.Error, "Another connection already has a cap plate on this column."));
                L.Add(Check.Rule(tc >= c.tfTop - 1e-6, Severity.Warning, $"Cap plate t = {U.F(tc)} ≥ beam flange t = {U.F(c.tfTop)} (it takes the flange force)"));
                double room = c.tfTop + mx - tc - kc - (p.B("capI") ? InnerLean((BeamColumnCtx)ctx, tp) : 0);
                if (!p.B("capLow")) L.Add(Check.Rule(room >= nut - 1e-6, Severity.Error, $"Top bolts inside the column clear the cap plate{(welds ? " weld" : "")}: {U.F(room)} ≥ {U.F(nut)} (increase mx)"));
                L.Add(new Check(Severity.Info, "End plate flush with the beam top: no bolt row above the beam, the outer weld of the top flange is a butt weld (not modelled); check the smaller lever arm by calculation"));
            }
            if (!ColumnStiffening) { }
            else if (stiff)
            {
                L.Add(Check.Rule(tst >= Math.Max(c.tfTop, c.tfBot) - 1e-6, Severity.Warning, $"Stiffener t = {U.F(tst)} ≥ beam flange t = {U.F(Math.Max(c.tfTop, c.tfBot))}"));
                double headGap = mx + Math.Min(c.tfTop, c.tfBot) / 2 - tst / 2 - (welds ? kfw : 0) - nut - (p.B("stI") ? InnerLean((BeamColumnCtx)ctx, tp) + tst / 2 * (1 / Math.Cos(((BeamColumnCtx)ctx).SlopeDeg * Math.PI / 180) - 1) : 0);
                if (BoltsToColumn) L.Add(Check.Rule(headGap >= 2, Severity.Warning, $"Bolt heads inside the column clear the stiffeners{(welds ? " and their welds" : "")}: {U.F(headGap)} ≥ 2"));
                double outst = U.Mm(Math.Min(c.Col.WMax - c.Col.Web2, c.Col.Web1 - c.Col.WMin));
                L.Add(Check.Rule(outst - c.ColR >= 30, Severity.Error, $"Column flange outstand {U.F(outst)} leaves room for a stiffener"));
            }
            else if (p.B("stiffBy")) L.Add(new Check(Severity.Info, "The flange plates of the beam on the other side of the column web work as column stiffeners"));
            else L.Add(new Check(Severity.Warning, "No column stiffeners: check the column web and flange by calculation (EN 1993-1-8 6.2.6)"));
            if (ColumnStiffening) ColumnWeb.Evaluate(L, ForColumnWeb(c, p), p, stiff);

            if (welds)
            {
                Detailing.FilletWeld(L, "Beam flange weld", kff, tp, Math.Min(c.tfTop, c.tfBot), bfMin);   // the outer run; the inner ones are its returns
                Detailing.FilletWeld(L, "Beam web weld", kfw, tp, c.tw, c.hb - c.tfTop - c.tfBot - 2 * c.r);
                if (stiff && ColumnStiffening) Detailing.FilletWeld(L, "Stiffener weld", kfw, tst, Math.Min(U.Mm(c.Col.Tw), c.ColFaceTf),
                    U.Mm(Math.Min(c.Col.WMax - c.Col.Web2, c.Col.Web1 - c.Col.WMin)) - c.ColR); // shortest run: along the flange, clear of the root radius
                L.Add(new Check(Severity.Info, "Flange welds of a rigid joint are usually full strength (often butt welds): fillet welds are modelled; check by calculation"));
            }
            BuiltUp.Note(L, (BeamColumnCtx)ctx);
            return L;
        }

        public virtual void Prepare(Document doc, ParamSet p) { Sloped.Prepare(doc, p); if (p.B("capS") && p.B("capI")) CutterFamily.Ensure(doc); }

        public virtual Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            Evaluate(ctx, p);
            var c = View((BeamColumnCtx)ctx, p.D("tp"));
            int d = BeamColumnAnalysis.BoltD(p);
            double g = p.D("g"), tp = p.D("tp"), tst = p.D("tst"), H = p.D("H"), B = p.D("B"), ext = p.D("ext");
            bool welds = p.B("welds"), site = p.S("weldType") == "Site";
            int kff = p.I("kff"), kfw = p.I("kfw");

            var cp = AtPlate(c, p);
            // the column is cut first: a sloped cut may change the references of its faces
            if (TopFlush(p) && p.B("capOwn")) FlushCap.FitColumn(doc, (BeamColumnCtx)ctx, p, p.D("capST"), rec);
            if (c.PlumbCut && TopFlush(p)) CutPlumbFree(doc, (BeamColumnCtx)ctx, tp, rec);
            else if (c.PlumbCut) CutPlumb(doc, (BeamColumnCtx)ctx, tp, rec);
            else BeamColumnAnalysis.TrimBeam(doc, cp, tp, rec);

            var N = -c.O; var Uv = c.Right; var Up = c.V;
            // sloped beam: the flange faces leave the plate at the slope; a flange weld on the side the flange turns toward is
            // lifted by kf·tanθ so it does not run into the flange (the other side keeps a small gap, filled in reality)
            var c0 = (BeamColumnCtx)ctx;
            double tanS = c.PlumbCut ? Math.Tan(c0.SlopeDeg * Math.PI / 180) * Math.Sign((-c0.O).DotProduct(c0.Up)) : 0;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            double yPB = TopFlush(p) ? c.yTop - H : PlateBottom(c, p);
            var f = new LocalFrame { O = cp.Pc + Up * U.Ft(yPB) + Uv * U.Ft(webC - B / 2), U = Uv, V = Up, N = N };
            var plate = Place.Plate(doc, TopFlush(p) && p.B("capI") ? null : PlateHost(c), f, B, H, tp, f.P(B / 2, H / 2, 0)).As(PartRole.End);
            rec.Parts.Add(plate.Id);
            doc.Regenerate();

            foreach (var y in BoltRows(c, p).Where(y => !double.IsNaN(y)))
                foreach (var s in new[] { -1, 1 })
                    rec.Parts.Add(Place.Bolt(doc, plate, f.P(B / 2 + s * g / 2, y - yPB, tp), N, Up, d, p.D("grip"), p.D("boltL")).Id);

            var notes = new List<string>();
            if (welds) PlateWelds(doc, c, p, plate, f, B, yPB, UnderFlangeGap(c, p), tanS, rec, notes);

            if (ColumnStiffening && p.B("stiff") && TopFlangeStiffener) { var cc = AtColumn(c); if (p.B("stI")) foreach (var l in StiffLevels(cc, p)) InclinedRib.Build(doc, c0, l.Item3.DotProduct(cc.V) > 0, tst, welds, kfw, site, rec, notes, p); else Stiffeners(doc, cc, tst, welds, kfw, site, rec, notes, 0, 0, c.PlumbCut ? plate : null, StiffLevels(cc, p), cc.PlumbCut && !c.PlumbCut, p); }
            if (TopFlush(p) && p.B("capOwn")) FlushCap.Build(doc, c0, p, p.D("capST"), p.I("capSK"), rec, notes);
            BuildExtra(doc, c, c0, p, rec, plate, notes);
            if (CanSeat && p.B("seat")) ShearSeat.Build(doc, c, f.P(B / 2, 0, 0), Uv, Up, N, p.D("seB"), p.D("seH"), p.D("seT"), welds, p.I("seK"), site, rec, notes);
            if (ColumnStiffening) ColumnWeb.Build(doc, ForColumnWeb(c, p), p, welds, kfw, site, rec, notes);
            if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
            return plate;
        }

        /// <summary>Fillet welds of the beam (or stub) section to an end plate: flanges outside and inside, web both sides.
        /// f: plate frame (U across, V up, N out of the plate toward the welded member); the welds sit on the face at z = tp.</summary>
        protected static void PlateWelds(Document doc, BeamColumnCtx c, ParamSet p, Element plate, LocalFrame f, double B, double yPB, double gap, double tanS, ConnectionRecord rec, List<string> notes, bool shop = false)
        {
            double tp = p.D("tp"); int kff = p.I("kff"), kfw = p.I("kfw"); bool site = !shop && p.S("weldType") == "Site";
            var N = f.N; var Uv = f.U; var Up = f.V;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            void Weld(Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double len, int leg)
            {
                if (len < 10) return;
                double sUp = side.DotProduct(Up);
                if (Math.Abs(sUp) > 0.9 && sUp * tanS > 0) start += side * U.Ft(leg * Math.Abs(tanS));
                try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, len, leg, site).Id); }
                catch (Exception ex) { Log.Write("Weld: " + ex.Message); notes.Add(ex.Message); }
            }
            // flange edges on the plate (u, along f.U), web at B/2
            double a1 = HalfL(c) + webC, a2 = HalfR(c) - webC;
            if (Uv.DotProduct(c.Right) < 0) { var t = a1; a1 = a2; a2 = t; }
            double uL = B / 2 - a1, uR = B / 2 + a2;
            double wL = B / 2 - c.tw / 2, wR = B / 2 + c.tw / 2;
            double vTop = c.yTop - yPB, vBot = c.yBot - yPB;

            // flanges: outside full width, inside from the tips to the root radius
            if (!TopFlush(p)) Weld(plate, f.P(uL, vTop, tp), Uv, N, Up, uR - uL, kff);   // plate flush with the beam top: butt weld, not modelled
            if (gap <= 0) Weld(plate, f.P(uL, vBot, tp), Uv, N, -Up, uR - uL, kff);
            else { Weld(plate, f.P(uL, vBot, tp), Uv, N, -Up, B / 2 - gap - uL, kff); Weld(plate, f.P(B / 2 + gap, vBot, tp), Uv, N, -Up, uR - B / 2 - gap, kff); }
            foreach (var top in new[] { true, false })
                foreach (var (u0, u1) in new[] { (uL, wL - c.r), (wR + c.r, uR) })
                {
                    if (u1 - u0 < 10) continue;
                    XYZ On(double u) { double t = BuiltUp.BeamT(c, top, u - B / 2); return f.P(u, top ? vTop - t : vBot + t, tp); }
                    var (dir, side, len) = BuiltUp.Along(On(u0), On(u1), top ? -Up : Up);   // tapered flanges: along the slope
                    Weld(plate, On(u0), dir, N, side, len, kff);
                }
            // web, both sides
            double w0 = vBot + c.tfBot + c.r, w1 = vTop - c.tfTop - c.r;
            Weld(plate, f.P(wL, w0, tp), Up, N, -Uv, w1 - w0, kfw);
            Weld(plate, f.P(wR, w0, tp), Up, N, Uv, w1 - w0, kfw);
        }

        /// <summary>Fits a web stiffener of an I-section to the root radii (r) by Revit coping; if Revit refuses, the plate starts r off
        /// the web (Wd: from the web outward, w: plate width). True: coped (or no radius), the plate reaches the web.</summary>
        internal static bool FitToRoot(Document doc, FamilyInstance st, FamilyInstance member, XYZ Wd, double w, double r, string what)
        {
            if (r <= 0.5) return false;
            try
            {
                st.get_Parameter(BuiltInParameter.STRUCTURAL_COPING_DISTANCE)?.Set(0.0);
                st.AddCoping(member); doc.Regenerate(); return true;
            }
            catch (Exception ex) { Log.Write("Stiffener coping: " + ex.Message); }
            // keep clear of the root radii: start r from the web
            ElementTransformUtils.MoveElement(doc, st.Id, Wd * U.Ft(r));
            var pw = ParamNames.Get(st, ParamNames.PlateWidth); var pl = ParamNames.Get(st, ParamNames.PlateLength);
            foreach (var prm in new[] { pw, pl }) if (prm != null && !prm.IsReadOnly && Math.Abs(U.Mm(prm.AsDouble()) - w) < 0.5) prm.Set(U.Ft(w - r));
            doc.Regenerate(); Place.Moved(st);
            string note = $"Stiffeners kept clear of the {what} root radius (no corner snipes)";
            if (!Flow.Warnings.Contains(note)) Flow.Warnings.Add(note);
            return false;
        }

        /// <summary>Column web stiffeners at the beam flange levels, both sides of the column web, between the column flanges.
        /// Hosted on the beam flange outer face plane (horizontal) with an offset so they are centred on the flange; cut to fit
        /// the column root radii by Revit coping (falls back to a plate kept clear of the radii).</summary>
        internal static void Stiffeners(Document doc, BeamColumnCtx c, double tst, bool welds, int kf, bool site, ConnectionRecord rec, List<string> notes, int onlySide = 0, double outMm = 0, Element host = null,
            IList<(double yFace, double tf, XYZ n)> levels = null, bool hostless = false, ParamSet plan = null)
        {
            var col = c.Col; var Up = c.V;
            // tapered column flanges: the plate is made for the flange tips and cut to the slope with the root radii
            double slope = BuiltUp.ColTaper(c), less = BuiltUp.ColTipLess(c);
            double dLo = U.Mm(col.DMin + col.TfMin) - less, dHi = U.Mm(col.DMax - col.TfMax) + less, len = dHi - dLo;
            double r = slope > 0 ? Math.Max(1, c.ColR) : c.ColR, rw = r + less;   // rw: where the flat web starts, from the plate end
            foreach (var (yFace, tf, n) in levels ?? new[] { (c.yTop, c.tfTop, Up), (c.yBot, c.tfBot, -Up) })
            {
                double yMid = yFace - Math.Sign(n.DotProduct(Up)) * tf / 2;
                foreach (var side in new[] { 1, -1 })
                {
                    if (onlySide != 0 && side != onlySide) continue;
                    // beside another connection it may stand off the beam flange, or not at all
                    if (!(RibPlan.Shift(plan, Math.Sign(n.DotProduct(Up)), side) is double shift)) continue;
                    double outM = outMm + shift * Math.Sign(n.DotProduct(Up));
                    var Wd = col.W * side;
                    double web = side > 0 ? U.Mm(col.Web2) : -U.Mm(col.Web1), tip = side > 0 ? U.Mm(col.WMax) : -U.Mm(col.WMin);
                    double w = tip - web;
                    var basePt = col.Origin + col.D * U.Ft(dLo) + Wd * U.Ft(web);
                    var hostPt = c.Pc + Up * U.Ft(yFace);
                    var o = basePt + Up * (hostPt - basePt).DotProduct(Up);
                    var fs = new LocalFrame { O = o, U = col.D, V = Wd, N = n };
                    // a neighbouring connection may have the stiffener here already: one for both (Pavel 2026-12-23)
                    double nOff = -(tf / 2 + tst / 2) + outM;
                    if (Neighbours.UseShared(doc, c.Column.Id, fs.P(len / 2, w / 2, 0) + n * U.Ft(nOff + tst / 2), fs.U, fs.V, n, len, w, tst, welds ? kf : 0)) continue;
                    FamilyInstance st;
                    try { st = Place.Plate(doc, hostless ? null : host ?? c.Beam, fs, len, w, tst, fs.P(len / 2, w / 2, 0), nOff).As(PartRole.Rib); }
                    catch (Exception ex) { Log.Write("Stiffener: " + ex); notes.Add("stiffener: " + ex.Message); continue; }
                    rec.Parts.Add(st.Id);
                    bool coped = FitToRoot(doc, st, (FamilyInstance)c.Column, Wd, w, r, "column");
                    if (!welds) continue;
                    // welds on the stiffener faces: to both column flanges and to the web
                    double c0 = coped || r < 0.5 ? r : 0; // corner taken by the root radius
                    var top = fs.O + n * U.Ft(-(tf / 2 + tst / 2) + outM + tst); var bot = fs.O + n * U.Ft(-(tf / 2 + tst / 2) + outM);
                    foreach (var (face, nn) in new[] { (top, n), (bot, -n) })
                    {
                        double ws = (coped || r < 0.5) ? r : r; // flange welds start beyond the root radius at the web
                        foreach (int e in new[] { 1, -1 })
                        {
                            XYZ On(double v) => face + Wd * U.Ft(v) + col.D * U.Ft(e > 0 ? slope * (w - v) : len - slope * (w - v));
                            var (dir, sd, run) = BuiltUp.Along(On(ws), On(w), col.D * e); Weld(st, On(ws), dir, nn, sd, run);
                        }
                        Weld(st, face + col.D * U.Ft(rw) + Wd * U.Ft(coped || r < 0.5 ? 0 : r), col.D, nn, Wd, len - 2 * rw);
                    }
                }
            }

            void Weld(Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double length)
            {
                if (length < 10) return;
                try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, length, kf, site).Id); }
                catch (Exception ex) { Log.Write("Stiffener weld: " + ex.Message); notes.Add(ex.Message); }
            }
        }

        public virtual void Restore(Document doc, ConnectionRecord rec) { BeamColumnAnalysis.RestoreBeam(doc, rec); ColumnTop.Restore(doc, rec); }
    }

    /// <summary>R2: flush end plate (rigid / semi-rigid). As R1, but the plate is only slightly deeper than the beam (room for the
    /// outer flange welds) and all bolt rows are between the beam flanges.</summary>
    public class FlushEndPlate : ExtendedEndPlate
    {
        public FlushEndPlate() : base(true) { }
        public override string Kind => "BeamColumn.FlushEndPlate";
        public override string Title => "Flush end plate to column flange";
        public override string Description => "Rigid. Plate about the beam depth, welded to the beam, bolted inside the beam flanges to the column flange; column stiffeners.";
        public override Sketch Preview => Sketch.ColumnBeam(122).Solid(110, 66, 10, 88, Sketch.Plate).Rect(110, 66, 10, 88, Sketch.Plate)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Weld(120, 70, 6, -6).Weld(120, 150, 6, 6)
            .BoltH(120, 101, 92).BoltH(120, 101, 128);
    }
}
