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
    /// <summary>P3: seated connection (опорный столик), pinned. Seat plate welded to the column with a stiffener under it
    /// in the plane of the beam web, 2 bolts through the beam bottom flange and the seat, a top restraint plate welded to the
    /// column and bolted to the top flange. All plates are rectangular (Pavel's plate family).</summary>
    public abstract class Seat : IConnectionType, IDimViews, IMemberViews
    {
        protected readonly bool Web;
        protected Seat(bool web) { Web = web; }
        /// <summary>Seat on the wall of a square/rectangular tube column (H3).</summary>
        protected virtual bool Tube => false;
        public abstract string Kind { get; }
        public abstract string Title { get; }
        public abstract string Description { get; }
        public abstract Sketch Preview { get; }
        public IList<(string, BuiltInCategory)> MemberPrompts => new List<(string, BuiltInCategory)>
        { ("Select the column", BuiltInCategory.OST_StructuralColumns), ("Select the beam", BuiltInCategory.OST_StructuralFraming) };

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members, true);
            if (Tube) BeamColumnAnalysis.Require(c, false, 0.5, 0.5, false, Title, null, true);
            else BeamColumnAnalysis.Require(c, Web, Web || c.Round ? 0.5 : Sloped.Max, 0.5, true, "Seat to column flange", "Seat to column web");
            BuiltUp.Gate(Kind, c);
            return c;
        }

        public bool ChannelBeams => true;
        public Sketch PreviewFor(object ctx) => ctx is BeamColumnCtx c && c.Channel ? ChannelSketches.Seat(ChannelSketches.ColOf(Web, c.Box, c.Round)) : Preview;
        public IList<(string name, Sketch sketch)> DimViewsFor(object ctx) => ctx is BeamColumnCtx c && c.Channel ? DimSketches.Seat(Web, Tube, true, c.Round) : DimViews;

        /// <summary>Seat edges along Right (mm from the beam line). I-beam: centred on the web. Channel: the stiffener stays under the web and
        /// the seat runs from just behind it (room for its weld) toward the flange tips.</summary>
        static (double lo, double hi) Edges(BeamColumnCtx c, double bs, double tst, double kf)
        {
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            if (!c.Channel) return (webC - bs / 2, webC + bs / 2);
            double back = webC - c.Open * (tst / 2 + kf + 5), open = back + c.Open * bs;
            return (Math.Min(back, open), Math.Max(back, open));
        }
        /// <summary>Bolt lines along Right: both sides of the web, or one line in the flange of a channel (w1 from its back).</summary>
        static double[] Lines(BeamColumnCtx c, ParamSet p)
        {
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            return c.Channel ? new[] { c.FromBack(p.D("w1")) } : new[] { webC - p.D("g") / 2, webC + p.D("g") / 2 };
        }
        /// <summary>Channel: flange thickness under the bolt head at line r, at its thickest point (tapered flange: next to the web).</summary>
        static double TfHead(BeamColumnCtx c, bool top, double r, double head) => c.TfAt(top, r - c.Open * head);

        /// <summary>Beam end from the column face along the beam (mm), at the level of a flange's outer face: the end is cut parallel to the
        /// face, gap measured horizontally. Counted to the inner flange face where that one ends farther out (bolt end distance).</summary>
        static double End(BeamColumnCtx c, double gap, bool top) => gap / Sloped.Cos(c) + Math.Max(0, Sloped.Tan(c) * (top ? -c.tfTop : c.tfBot));

        static double Bf(BeamColumnCtx c) => 2 * Math.Min(U.Mm(c.Bm.Outer(c.Right)), U.Mm(c.Bm.Outer(-c.Right)));

        /// <summary>Default gauge across the beam flange: heads clear of the root radius, holes 2.4·d0 apart.</summary>
        static double Gauge(BeamColumnCtx c, int d) => Math.Max(U.Ceil5(2 * (c.tw / 2 + c.r + BeamColumnAnalysis.Dims(c, d).e / 2 + 2)), U.Ceil5(2.4 * Detailing.D0(d)));

        /// <summary>Default stiffener height: 0.4 of the beam depth within 1.2…1.5 of the seat projection.</summary>
        static double StiffH(BeamColumnCtx c, double a) => U.Ceil5(Math.Max(1.2 * a, Math.Min(1.5 * a, 0.4 * c.hb)));

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx; var p = new ParamSet();
            // channel: the bolt line in the flange must leave the edge distance and room for the head beside the root radius
            // I-beam: the gauge must clear the root radius and leave the edge distance (narrow flanges take smaller bolts)
            int d = c.Channel ? BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes, x => U.Mm(c.Bm.B) - c.tw - c.RootR >= BeamColumnAnalysis.Dims(c, x).e / 2 + 1.2 * Detailing.D0(x) ? double.MaxValue : 0)
                : BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes, x => Bf(c) >= Gauge(c, x) + 2 * Detailing.Cut * Detailing.D0(x) ? double.MaxValue : 0);
            double d0 = d + BeamColumnAnalysis.HoleClearance(d);
            var dims = BeamColumnAnalysis.Dims(c, d);
            double e = U.Ceil5(2 * d0), gap = 10;
            double g = Gauge(c, d);
            double gB = Sloped.Is(c) ? Math.Ceiling(End(c, gap, false)) : gap;
            double a = Math.Max(120, gB + e + e);
            p["bolt"] = "M" + d; p.Set("g", g); p.Set("eb", e); p.Set("gap", gap);
            p["ts"] = "20"; p.Set("a", a); p.Set("bs", Math.Max(Math.Round(Bf(c)), U.Ceil5(g + 2 * Detailing.Cut * d0)));
            p["tst"] = "12"; p.Set("hs", StiffH(c, a));
            p.Set("top", true); p["tt"] = "8"; p.Set("et", e);
            p.Set("welds", true); p.Set("kf", Detailing.DefaultLeg(Math.Min(8, c.ColFaceTf), Math.Max(12, c.ColFaceTf))); p["weldType"] = "Shop";
            if (c.Channel)
            {
                double b = U.Mm(c.Bm.B), lo = c.tw + c.RootR + dims.e / 2, hi = b - 1.2 * d0, tst = p.D("tst"), kf = p.D("kf"), pb = U.Ceil5(2.5 * d0);
                double w1 = 5 * Math.Round(0.55 * b / 5);               // usual gauge line of rolled channels
                if (w1 < lo) w1 = Math.Ceiling(lo); if (w1 > hi) w1 = Math.Floor(hi);
                p.Remove("g"); p.Set("w1", w1); p.Set("ns", 2); p.Set("pb", pb);
                a = Math.Max(120, gB + e + pb + e); p.Set("a", a); p.Set("hs", StiffH(c, a));
                p.Set("bs", Math.Ceiling(b - c.tw / 2 + tst / 2 + kf + 5)); // to the flange tips
            }
            Evaluate(ctx, p);
            return p;
        }

        public IList<(string name, Sketch sketch)> DimViews => DimSketches.Seat(Web, Tube);

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
            return new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(c), Sym = "d" },
                c.Channel ? new FieldDef("Bolts", "w1", "Bolt line from the channel back") { Sym = "w1" } : new FieldDef("Bolts", "g", "Gauge across the beam flange") { Sym = "p2" },
                c.Channel ? new FieldDef("Bolts", "ns", "Bolts in the bottom flange", FieldKind.Number, "") { Sym = "n" } : null,
                c.Channel ? new FieldDef("Bolts", "pb", "Pitch along the beam") { Sym = "p1" } : null,
                new FieldDef("Bolts", "eb", "Bolt to beam end") { Sym = "eb" },
                new FieldDef("Bolts", "info_boltL", "Bolt length (seat / top)", FieldKind.Info),
                new FieldDef("Seat", "gap", "Gap to column") { Sym = "g" },
                new FieldDef("Seat", "ts", "Seat thickness", FieldKind.Choice) { Options = th, Sym = "ts" },
                new FieldDef("Seat", "a", "Seat length from the column") { Sym = "a" },
                new FieldDef("Seat", "bs", "Seat width") { Sym = "bs" },
                new FieldDef("Seat", "tst", "Stiffener thickness", FieldKind.Choice) { Options = th, Sym = "tst" },
                new FieldDef("Seat", "hs", "Stiffener length") { Sym = "hs" },
                new FieldDef("Top restraint", "top", "Top plate on the top flange", FieldKind.Bool),
                new FieldDef("Top restraint", "tt", "Top plate thickness", FieldKind.Choice) { Options = th, Sym = "tt" },
                new FieldDef("Top restraint", "et", "Top plate end distance past the bolts") { Sym = "et" },
                new FieldDef("Top restraint", "info_plates", "Plates", FieldKind.Info),
                new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool),
                new FieldDef("Welds", "kf", "Weld leg") { Sym = "kf" },
                new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } },
            }.Where(f => f != null).ToList();
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = (BeamColumnCtx)ctx; var L = new List<Check>();
            int d = BeamColumnAnalysis.BoltD(p);
            double g = p.D("g"), eb = p.D("eb"), gap = p.D("gap"), ts = p.D("ts"), a = p.D("a"), bs = p.D("bs"),
                   tst = p.D("tst"), hs = p.D("hs"), tt = p.D("tt"), et = p.D("et"), kf = p.D("kf");
            bool top = p.B("top"), welds = p.B("welds");
            var dims = BeamColumnAnalysis.Dims(c, d);
            double nut = dims.e / 2;
            var lines = Lines(c, p); var (rLo, rHi) = Edges(c, bs, tst, kf);
            double w1 = p.D("w1"), pb = p.D("pb"); int ns = c.Channel ? Math.Max(1, p.I("ns")) : 1;
            double gripS = ts + (c.Channel ? TfHead(c, false, lines[0], nut) : BuiltUp.BeamT(c, false, g / 2, dims.e + 2)), gripT = tt + (c.Channel ? TfHead(c, true, lines[0], nut) : BuiltUp.BeamT(c, true, g / 2, dims.e + 2));
            BuiltUp.BeamNote(L, c);
            bool taper = c.Taper > 0.01; double wash = taper ? BuiltUp.Wash : BuiltUp.BeamWash(c); // tapered channel flange: about 7 mm of the bolt for the taper washer (not modelled)
            double LS = BeamColumnAnalysis.BoltLength(c, d, gripS + wash);
            double LT = BeamColumnAnalysis.BoltLength(c, d, gripT + wash);
            Sloped.Note(L, c); p.Set("sloped", Sloped.Is(c));
            if (Sloped.Is(c)) L.Add(new Check(Severity.Info, $"Sloped beam {U.F(c.SlopeDeg)}°: beam end cut parallel to the column face, seat, stiffener and top plate along the beam"));
            double gB = End(c, gap, false), gT = End(c, gap, true);
            double at = gT + eb + et, bt = bs;
            double bf = c.Channel ? U.Mm(c.Bm.B) : Bf(c);
            p["info_members"] = $"{BeamColumnAnalysis.Members(c)}\nbeam h={U.F(c.hb)}, b={U.F(bf)}, tw={U.F(c.tw)}"
                + (c.Box ? $"\ntube section {U.F(c.ColDepthN)}×{U.F(c.ColFaceB)}×{U.F(c.ColFaceTf)}" : "");
            p["info_boltL"] = U.F(LS) + (top ? " / " + U.F(LT) : "");
            p["info_plates"] = $"seat {U.F(ts)}×{U.F(a)}×{U.F(bs)}, stiffener {U.F(tst)}×{U.F(hs)}×{U.F(a)}" + (top ? $", top {U.F(tt)}×{U.F(at)}×{U.F(bt)}" : "");
            p.Set("gripS", Math.Round(gripS, 2)); p.Set("gripT", Math.Round(gripT, 2)); p.Set("LS", LS); p.Set("LT", LT); p.Set("at", at); p.Set("bt", bt);

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            if (!c.Channel) Detailing.Pitch(L, "Gauge p2", g, d, true, Math.Min(ts, c.tfBot));
            else
            {
                L.Add(Check.Rule(p.I("ns") >= 1, Severity.Error, $"At least 1 bolt in the bottom flange (now {p.I("ns")})"));
                L.Add(Check.Rule(ns >= 2, Severity.Warning, $"Bolts in the bottom flange: {ns} ≥ 2"));
                if (ns >= 2) Detailing.Pitch(L, "p1", pb, d, false, Math.Min(ts, c.tfBot));
                if (taper) L.Add(new Check(Severity.Warning, $"Tapered channel flange ({U.F(100 * c.Taper)} %): put square taper washers (DIN 434) under the bolt heads inside the channel; they are not modelled"));
                BeamColumnAnalysis.ChannelNote(L, c);
            }
            double eFl = c.Channel ? bf - w1 : (bf - g) / 2;
            Detailing.EdgeMin(L, "Bolt to beam flange edge", eFl, d, Detailing.Rolled);
            Detailing.ClearOfRoot(L, "Beam web", c.Channel ? w1 - c.tw - c.RootR : g / 2 - c.tw / 2 - c.r, d, nut);
            Detailing.EdgeMin(L, "Bolt to beam end", eb, d);
            double eSeat = a - gB - eb - (ns - 1) * pb;
            Detailing.EdgeMin(L, "Bolt to seat edge", eSeat, d);
            L.Add(Check.Rule(a - gB >= 60, Severity.Warning, $"Bearing length of the beam on the seat {U.F(a - gB)} ≥ 60"));
            if (c.Channel)
            {
                double eOpen = c.Open > 0 ? rHi - lines[0] : lines[0] - rLo, tip = c.FromBack(bf), over = c.Open > 0 ? rHi - tip : tip - rLo;
                Detailing.EdgeMin(L, "Bolt to seat side edge", eOpen, d);
                L.Add(Check.Rule(Math.Abs(over) <= 2 * kf + 1e-6, Severity.Warning, $"Seat edge from the channel flange tips {U.F(Math.Abs(over))} ≤ 2·kf"));
            }
            else L.Add(Check.Width(bf + 2 * kf - bs, bs <= U.Ceil5(g + 2 * Detailing.Cut * Detailing.D0(d)) + 1e-6, $"Seat width {U.F(bs)} ≤ beam flange {U.F(bf)} + 2·kf"));
            if (!c.Channel) Detailing.EdgeMin(L, "Bolt to seat side edge", (bs - g) / 2, d);
            L.Add(Check.Rule(hs >= a - 1e-6, Severity.Warning, $"Stiffener length {U.F(hs)} ≥ seat length {U.F(a)} (1.0…1.5×)"));
            L.Add(Check.Rule(tst >= Math.Min(0.8 * ts, 10) - 1e-6, Severity.Warning, $"Stiffener thickness {U.F(tst)} ≥ min(0.8·ts; 10) = {U.F(Math.Min(0.8 * ts, 10))}"));
            double nutStiff = Math.Abs(lines[0] - BeamColumnAnalysis.WebCenterRight(c)) - tst / 2 - (welds ? kf : 0);
            L.Add(Check.Rule(nutStiff >= nut + 2, Severity.Warning, $"Seat nuts clear the stiffener{(welds ? " welds" : "")}: {U.F(nutStiff)} ≥ {U.F(nut + 2)}"));
            if (top)
            {
                Detailing.EdgeMin(L, "Top plate end distance", et, d);
                L.Add(new Check(Severity.Info, "The top plate only restrains the beam laterally/torsionally; its bolts are in slotted holes in practice (not modelled)"));
            }

            // seat on the column
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            double sgn = c.Right.DotProduct(c.ColA);
            double a1 = c.BeamLineOnColA + sgn * rLo, a2 = c.BeamLineOnColA + sgn * rHi;
            double m = welds ? kf : 0;
            if (c.Round)
            {
                BeamColumnAnalysis.OnTube(L, c, "Seat", rLo, rHi);
                L.Add(new Check(Severity.Info, $"Seat on a tube (wall {U.F(c.ColFaceTf)}): check the tube wall for local bending; add a collar/ring plate if needed"));
            }
            else BeamColumnAnalysis.OnColumnFace(L, c, Web, m > 0 ? "Seat + welds" : "Seat", Math.Min(a1, a2) - m, Math.Max(a1, a2) + m);
            if (c.Box) BeamColumnAnalysis.TubeWall(L, c, "Stiffener", tst);
            if (Web) BeamColumnAnalysis.BeamBetweenColumnFlanges(L, c, gap);

            if (welds)
            {
                Detailing.FilletWeld(L, c.Channel ? "Seat weld beside the stiffener" : "Seat weld each side of the stiffener", kf, Math.Min(ts, tst), c.ColFaceTf, Math.Max(rHi - webC, webC - rLo) - tst / 2 - kf);
                if (top) Detailing.FilletWeld(L, "Top plate weld", kf, tt, c.ColFaceTf, bt);
                L.Add(Check.Rule(kf < gap, Severity.Warning, $"Weld leg {U.F(kf)} < gap {U.F(gap)} (top plate weld must not hit the beam end)"));
            }
            return L;
        }

        public void Prepare(Document doc, ParamSet p) => Sloped.Prepare(doc, p);

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var c = (BeamColumnCtx)ctx;
            Evaluate(c, p);
            int d = BeamColumnAnalysis.BoltD(p);
            double g = p.D("g"), eb = p.D("eb"), gap = p.D("gap"), ts = p.D("ts"), a = p.D("a"), bs = p.D("bs"),
                   tst = p.D("tst"), hs = p.D("hs"), tt = p.D("tt"), at = p.D("at"), bt = p.D("bt");
            bool sl = Sloped.Is(c); double tan = Sloped.Tan(c), sin = Sloped.Sin(c), cos = Sloped.Cos(c), gB = End(c, gap, false), gT = End(c, gap, true);
            if (sl) BeamColumnAnalysis.TrimBeamPlumb(doc, c, gap, rec);
            else BeamColumnAnalysis.TrimBeam(doc, c, gap, rec);

            var R = c.Right; var Vv = c.V; var Out = -c.O;          // Out: from the column face along the beam
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            var lines = Lines(c, p); var (rLo, rHi) = Edges(c, bs, tst, p.D("kf")); int ns = c.Channel ? Math.Max(1, p.I("ns")) : 1; double pb = p.D("pb");
            // x along the beam from the column face at the level y, y from the beam line square to the beam, r along Right
            XYZ P(double x, double y, double r) => c.Pc + Out * U.Ft(x + y * tan) + Vv * U.Ft(y) + R * U.Ft(r);

            // round column: plates start behind the tangent plane (deepest tube point across their width + 1) and are coped by the tube
            double xS = -(c.Round ? BeamColumnAnalysis.TubeDepthAcross(c, rLo, rHi) + 1 : 0);
            double xSt = -(c.Round ? BeamColumnAnalysis.TubeDepthAcross(c, webC - tst / 2, webC + tst / 2) + 1 : 0);
            // seat: hosted on the underside of the beam bottom flange, thickness downwards
            // sloped beam: the plates start inside the column (corner of the thickness) and their ends are cut along the face
            if (sl) xS = a - Math.Ceiling(a + Math.Max(0, ts * tan) + Sloped.Spare);
            var fs = new LocalFrame { O = P(xS, c.yBot, rLo), U = Out, V = R, N = -Vv };
            var seat = Place.Plate(doc, c.Beam, fs, a - xS, bs, ts, P(gap + (a - gap) / 2, c.yBot, webC), 0);
            rec.Parts.Add(seat.Id);
            // stiffener under the seat, centred on the web plane: hosted on the web face (+Right side), shifted back by tw/2 + tst/2
            double ySt = c.yBot - ts - hs;
            double wSt = a - xSt;
            if (sl)
            {
                // rectangle along the beam from its corner inside the column to the seat edge, then cut along the face
                double u0 = Math.Min(ySt * tan, (ySt + hs) * tan) + Sloped.Sliver * Math.Abs(tan);
                xSt = u0 - ySt * tan; wSt = Math.Floor(a + c.yBot * tan - u0 + 0.01);
            }
            double wTop = wSt; if (tan < 0) wSt = Math.Floor(wSt - hs * tan);   // the outer edge is upright too (Pavel 2026-12-25): under a falling beam the lower corner lies farther out
            var fst = new LocalFrame { O = P(xSt, ySt, webC + c.tw / 2), U = Out, V = Vv, N = R };
            var stiff = Place.Plate(doc, c.Beam, fst, wSt, hs, tst, P(gap + (a - gap) / 2, (c.yTop + c.yBot) / 2, webC + c.tw / 2), -(c.tw + tst) / 2).As(PartRole.Rib);
            rec.Parts.Add(stiff.Id);
            doc.Regenerate();
            if (sl) { Sloped.CutAtFace(doc, c, seat, 0, "Seat"); Sloped.PlumbEdge(doc, stiff, fst.P(0, tan > 0 ? hs : 0, -(c.tw + tst) / 2 + tst / 2), Out, hs, tan); Sloped.PlumbEdge(doc, stiff, fst.P(wSt, tan > 0 ? 0 : hs, -(c.tw + tst) / 2 + tst / 2), -Out, hs, tan); }
            // the outer lower corner carries nothing: cut off, the edges by the column and under the seat stay
            if (!sl) RibCorner.Free(doc, stiff, fst.P(wSt, 0, -(c.tw + tst) / 2 + tst / 2), -Out, a, hs);
            else
            {
                double hv = hs / cos, ax = U.Mm(GeoUtil.Extents(stiff, c.Pc, c.N, c.Right, c.Up).Item2[0]);   // plumb edges: their length, and how far out the outer one stands
                XYZ q1 = P(ax / cos, c.yBot - ts, webC) - c.Up * U.Ft(RibCorner.Land(hv)), q2 = P(RibCorner.Land(ax) / cos, ySt, webC), along = (q1 - q2).Normalize(), off = along.CrossProduct(R).Normalize(); if (off.DotProduct(c.N) < 0) off = -off;
                if (!Place.CutByPlane(doc, stiff, (q1 + q2) / 2, off, along, false)) Flow.Warnings.Add("Seat stiffener: Revit did not cut its lower outer corner, cut it by hand.");
            }
            if (c.Round) { BeamColumnAnalysis.CopeToColumn(doc, c, seat, "Seat"); BeamColumnAnalysis.CopeToColumn(doc, c, stiff, "Seat stiffener"); }

            foreach (var r in lines) for (int i = 0; i < ns; i++)
                rec.Parts.Add(Place.Bolt(doc, seat, P(gB + eb + i * pb + ts * tan, c.yBot - ts, r), -Vv, Out, d, p.D("gripS"), p.D("LS")).Id);

            FamilyInstance topPl = null;
            if (p.B("top"))
            {
                if (sl) xS = at - Math.Ceiling(at + Math.Max(0, -tt * tan) + Sloped.Spare);
                var ft = new LocalFrame { O = P(xS, c.yTop, rLo), U = Out, V = R, N = Vv };
                topPl = Place.Plate(doc, c.Beam, ft, at - xS, bt, tt, P(gap + (at - gap) / 2, c.yTop, webC), 0);
                rec.Parts.Add(topPl.Id);
                doc.Regenerate();
                if (sl) Sloped.CutAtFace(doc, c, topPl, 0, "Top plate");
                if (c.Round) BeamColumnAnalysis.CopeToColumn(doc, c, topPl, "Top plate");
                foreach (var r in lines)
                    rec.Parts.Add(Place.Bolt(doc, topPl, P(gT + eb - tt * tan, c.yTop + tt, r), Vv, Out, d, p.D("gripT"), p.D("LT")).Id);
            }

            if (p.B("welds"))
            {
                int kf = p.I("kf"); bool site = p.S("weldType") == "Site";
                var nF = c.N; var Up = c.Up; if (!sl) { nF = -c.O; Up = Vv; }
                double dn = Math.Max(0, -kf * tan), up = Math.Max(0, kf * tan);   // welds on the column: clear of plates that lean toward them
                void W(Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double len)
                {
                    try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, len, kf, site).Id); }
                    catch (Exception ex) { Log.Write("Weld: " + ex); Flow.Warnings.Add("A weld was not created: " + ex.Message); }
                }
                // seat welds beside the stiffener (channel: only toward the flange tips, there is no room behind the web)
                double segL = webC - tst / 2 - kf - rLo, segR = rHi - webC - tst / 2 - kf, segMin = c.Channel ? 30 : 0;
                if (c.Round)
                {
                    double sA = R.DotProduct(c.ColA); double Acol(double r) => c.BeamLineOnColA + sA * r;
                    // seat to tube, under the seat, both sides of the stiffener
                    if (segL >= segMin) BeamColumnAnalysis.TubeWeld(doc, c, seat, P(0, c.yBot - ts, 0), -Vv, Acol(rLo), Acol(webC - tst / 2 - kf), kf, site, rec);
                    if (segR >= segMin) BeamColumnAnalysis.TubeWeld(doc, c, seat, P(0, c.yBot - ts, 0), -Vv, Acol(webC + tst / 2 + kf), Acol(rHi), kf, site, rec);
                    foreach (var sd in new[] { -1, 1 })
                    {
                        double rf = webC + sd * tst / 2;   // stiffener face
                        double x0 = -Math.Min(BeamColumnAnalysis.TubeDepth(c, Acol(rf)), BeamColumnAnalysis.TubeDepth(c, Acol(rf + sd * kf)));
                        // stiffener to tube (hosted on the stiffener face, leg along the tube), stiffener to seat
                        W(stiff, P(x0, ySt, rf), Vv, R * sd, Out, hs);
                        double xs = -BeamColumnAnalysis.TubeDepth(c, Acol(rf)) + kf;
                        W(seat, P(xs, c.yBot - ts, rf), Out, -Vv, R * sd, a - xs);
                    }
                    if (topPl != null) BeamColumnAnalysis.TubeWeld(doc, c, topPl, P(0, c.yTop + tt, 0), Vv, Acol(rLo), Acol(rHi), kf, site, rec);
                    return seat;
                }
                // seat to column, under the seat, both sides of the stiffener (stops kf short of the stiffener welds)
                if (segL >= segMin) W(c.Column, P(0, c.yBot - ts, rLo) - Up * U.Ft(dn), R, nF, -Up, segL);
                if (segR >= segMin) W(c.Column, P(0, c.yBot - ts, webC + tst / 2 + kf) - Up * U.Ft(dn), R, nF, -Up, segR);
                // stiffener to column, both sides
                double lc = hs / cos - up - dn; // stops short of the seat, or of the lower stiffener edge, whichever leans over it
                W(c.Column, P(0, ySt, webC - tst / 2) + Up * U.Ft(up), Up, nF, -R, lc);
                W(c.Column, P(0, ySt, webC + tst / 2) + Up * U.Ft(up), Up, nF, R, lc);
                // stiffener to seat underside, both sides (start kf from the column)
                double xw = sl ? (kf + kf * Math.Max(0, -sin)) / cos : kf, lw = sl ? U.Mm((fst.P(tan < 0 ? wSt + hs * tan : wTop, 0, 0) - P(xw, c.yBot - ts, 0)).DotProduct(Out)) : a - kf;
                W(seat, P(xw, c.yBot - ts, webC - tst / 2), Out, -Vv, -R, lw);
                W(seat, P(xw, c.yBot - ts, webC + tst / 2), Out, -Vv, R, lw);
                // top plate to column, on top
                if (topPl != null) W(c.Column, P(0, c.yTop + tt, rLo) + Up * U.Ft(up), R, nF, Up, bt);
            }
            return seat;
        }

        public void Restore(Document doc, ConnectionRecord rec) => BeamColumnAnalysis.RestoreBeam(doc, rec);
    }

    public class SeatToFlange : Seat
    {
        public SeatToFlange() : base(false) { }
        public override string Kind => "BeamColumn.Seat";
        public override string Title => "Seat to column flange";
        public override string Description => "Pinned. Stiffened seat welded to the column flange, beam bolted to it; top restraint plate.";
        public override Sketch Preview => Sketch.ColumnBeam(120).Rect(110, 150, 45, 9, Sketch.Plate, true).Rect(110, 159, 30, 40, Sketch.Plate, true)
            .Rect(110, 62, 30, 8, Sketch.Plate, true).BoltV(140, 159, 143).BoltV(128, 62, 77);
    }

    /// <summary>H3: stiffened seat welded to the wall of a square/rectangular tube column (pinned).</summary>
    public class SeatToTube : Seat
    {
        public SeatToTube() : base(false) { }
        protected override bool Tube => true;
        public override string Kind => "BeamColumn.SeatTube";
        public override string Title => "Seat to square tube";
        public override string Description => "Pinned. Stiffened seat welded to the tube wall, beam bolted to it; top restraint plate. Local bending of the tube wall to be checked.";
        public override Sketch Preview => Sketch.SquareTubeBeam(120).Rect(110, 150, 45, 9, Sketch.Plate, true).Rect(110, 159, 30, 40, Sketch.Plate, true)
            .Rect(110, 62, 30, 8, Sketch.Plate, true).BoltV(140, 159, 143).BoltV(128, 62, 77)
            .Weld(110, 159, 6, 6).Weld(110, 62, 6, -6).Solid(110, 159, 3, 40, Sketch.Ink);
    }

    public class SeatToWeb : Seat
    {
        public SeatToWeb() : base(true) { }
        public override string Kind => "BeamColumn.SeatWeb";
        public override string Title => "Seat to column web";
        public override string Description => "Pinned. Stiffened seat welded to the column web between the flanges, beam bolted to it; top restraint plate.";
        public override Sketch Preview => Sketch.ColumnWebBeam(87).Rect(77, 150, 45, 9, Sketch.Plate, true).Rect(77, 159, 30, 40, Sketch.Plate, true)
            .Rect(77, 62, 30, 8, Sketch.Plate, true).BoltV(107, 159, 143).BoltV(95, 62, 77);
    }
}
