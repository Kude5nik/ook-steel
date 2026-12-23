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
    public abstract class EndPlate : IConnectionType, IDimViews, IMemberViews
    {
        protected readonly bool Web;
        /// <summary>P7: full depth end plate (SCI P358): plate as deep as the beam, welded to the web and both flanges,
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
            var c = BeamColumnAnalysis.Analyze(doc, members, true);
            BeamColumnAnalysis.Require(c, Web, MaxSlope, 0.5, false, Full ? "Full depth end plate to column flange" : "Short end plate to column flange",
                Full ? "Full depth end plate to column web" : "Short end plate to column web");
            return c;
        }

        /// <summary>Largest beam slope (degrees); D2 (common bolts): horizontal beams only.</summary>
        public double MaxSlope { get; set; } = Sloped.Max;
        public bool ChannelBeams => true;
        public Sketch PreviewFor(object ctx) => ctx is BeamColumnCtx c && c.Channel ? ChannelSketches.End(ChannelSketches.ColOf(Web, false, false), Full) : Preview;
        public IList<(string name, Sketch sketch)> DimViewsFor(object ctx) => ctx is BeamColumnCtx c && c.Channel ? DimSketches.EndPlate(Web, Full, true) : DimViews;

        /// <summary>Plate centre along Right (mm from the beam line). I-beam: the web. Channel: the column axis, so that the bolts stand on both
        /// sides of the column web (the beam web is off that axis); to a column web only as far as the nuts stay clear of the beam web.</summary>
        double Centre(BeamColumnCtx c, double g, double kf, double nut)
        {
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            if (!c.Channel) return webC;
            double axis = Web ? (c.ColFlangeInLo + c.ColFlangeInHi) / 2 : ColWebC(c);
            double off = (axis - c.BeamLineOnColA) * Math.Sign(c.Right.DotProduct(c.ColA)) - webC;
            if (Web) { double lim = Math.Max(0, g / 2 - (c.tw / 2 + kf + nut + 2)); off = Math.Max(-lim, Math.Min(lim, off)); }
            else if (Math.Abs(off) > U.Mm(c.Bm.B) / 2 + 5) off = 0; // beam far off the column axis: plate on the beam
            return webC + off;
        }
        /// <summary>Flange edge farthest from the plate centre (mm): the half width a full depth plate must have.</summary>
        static double Reach(BeamColumnCtx c, double ctr) => Math.Max(U.Mm(c.Bm.Outer(c.Right)) - ctr, U.Mm(c.Bm.Outer(-c.Right)) + ctr);
        /// <summary>Beam flange thickness beside the bolts between the flanges (tapered channel flanges: at the side of the nut next to the web).</summary>
        static double TfBolts(BeamColumnCtx c, double ctr, double g, double nut)
        {
            double r = ctr + c.Open * (g / 2 - nut);
            return c.Channel ? Math.Max(c.TfAt(true, r), c.TfAt(false, r)) : Math.Max(c.tfTop, c.tfBot);
        }

        double Overhang(ParamSet p) => Full ? Math.Max(0, p.D("ov")) : 0;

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
            double tp = BeamColumnAnalysis.Thicknesses.Where(t => t <= 0.5 * d + 1e-9).DefaultIfEmpty(6).Max();
            double e1 = Detailing.DefaultEdge(d), pitch = Detailing.DefaultPitch(d, Math.Min(tp, c.ColFaceTf)), e2 = U.Ceil5(1.5 * d0);
            double kf = Full ? Detailing.DefaultLeg(Math.Min(tp, c.tw), Math.Max(tp, Math.Max(c.tfTop, c.tfBot))) : Detailing.DefaultLeg(tp, c.tw); // P7: the same leg on the flanges
            // gauge: nut clear of the web weld on the plate side, head clear of the column web and root radius
            double half = Math.Max(c.tw / 2 + kf + dims.e / 2 + 2, Web ? 0 : ColWebZone(c) + dims.e / 2 + 2);
            double g = Math.Max(90, Math.Max(U.Ceil5(2 * half), U.Ceil5(2.4 * d0))); // SCI P358: gauge 90…140
            // channel: the beam web is off the plate centre, the nuts stay clear of it on both sides
            double ctr = Centre(c, g, kf, dims.e / 2), offC = Math.Abs(ctr - BeamColumnAnalysis.WebCenterRight(c));
            if (offC > 0) g = Math.Max(g, U.Ceil5(2 * (offC + c.tw / 2 + kf + dims.e / 2 + 2) - 0.01));
            double clear = c.hb - c.tfTop - c.tfBot - 2 * c.r;
            int nmax = (int)Math.Floor((clear - 2 * e1) / pitch) + 1;
            int ntarget = (int)Math.Ceiling((BeamColumnAnalysis.WebPlateDepth * c.hb - 2 * e1) / pitch - 1e-9) + 1;
            int n = Math.Max(2, Math.Min(nmax, ntarget));
            if (Full)
            {
                // rows between the flanges, nuts clear of the flange welds
                double free = c.hb - (c.Channel ? 2 * TfBolts(c, ctr, g, dims.e / 2) : c.tfTop + c.tfBot) - 2 * (Math.Max(kf, (dims.m + dims.h + 8) * Math.Abs(Sloped.Tan((BeamColumnCtx)ctx))) + dims.e / 2 + 2);
                n = Math.Max(2, (int)Math.Floor(free / pitch) + 1);
            }
            else
            {
                // shallow beam: tighten the rows until the plate fits between the flange roots
                while (2 * e1 + (n - 1) * pitch > clear)
                    if (pitch - 5 >= 2.5 * d0) pitch -= 5;
                    else if (e1 - 5 >= 1.5 * d0) e1 -= 5;
                    else break;
                // plate at least 0.6·h (torsional restraint, SCI P358) where a wider pitch gives it
                double pw = U.Ceil5((0.6 * c.hb - 2 * e1) / (n - 1));
                if (pw > pitch && pw <= Detailing.MaxPitch(d, Math.Min(tp, c.ColFaceTf)) && 2 * e1 + (n - 1) * pw <= clear) pitch = pw;
            }
            double H = 2 * e1 + (n - 1) * pitch;
            if (Full && c.Channel) e2 = Math.Max(e2, Math.Ceiling(Reach(c, ctr) - g / 2 - 1e-9));
            else if (Full) { double bfm = 2 * Math.Min(U.Mm(c.Bm.Outer(-c.Right)), U.Mm(c.Bm.Outer(c.Right))); e2 = Math.Max(e2, Math.Ceiling((bfm - g) / 2 - 1e-9)); } // flanges welded over their full width
            p["bolt"] = "M" + d; p.Set("rows", n); p.Set("p1", pitch); p.Set("e1", e1); p.Set("g", g); p.Set("e2", e2);
            p["tp"] = U.F(tp); p.Set("top", Math.Round((c.hb - H) / 2 * 2) / 2);
            p.Set("welds", true); p.Set("kf", kf); p["weldType"] = "Shop";
            if (Full) p.Set("ov", Math.Max(10, U.Ceil5(kf + 5))); // room for the outer flange welds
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
                Full ? new FieldDef("Plate", "ov", "Plate beyond the beam (top and bottom)") { Sym = "u" } : new FieldDef("Plate", "top", "Top below beam top") { Sym = "c" },
                Full ? FieldDef.Size("Plate", "info_H", "Plate height", "", null, "ov") : FieldDef.Size("Plate", "info_H", "Plate height", "", "top", "rows", "p1", "e1"),
                FieldDef.Size("Plate", "info_W", "Plate width", "", null, "e2", "g"),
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
            Sloped.Note(L, (BeamColumnCtx)ctx); p.Set("sloped", c.PlumbCut);
            int d = BeamColumnAnalysis.BoltD(p); double d0 = Detailing.D0(d);
            int n = p.I("rows"); double p1 = p.D("p1"), e1 = p.D("e1"), g = p.D("g"), e2 = p.D("e2"), tp = p.D("tp"), top = p.D("top"), kf = p.D("kf");
            double ov = Overhang(p); // P7: plate edge beyond the beam; connections made before v86 have none and stay as they are
            if (Full) { top = -ov; p.Set("top", top); p.Set("ov", ov); e1 = Math.Round((c.hb - (n - 1) * p1) / 2, 1); p.Set("e1", e1); }
            double H = Full ? Math.Ceiling(c.hb + 2 * ov - 0.01) : 2 * e1 + (n - 1) * p1, B = g + 2 * e2; // whole mm (full depth: under 1 mm below the beam)
            var dims = BeamColumnAnalysis.Dims(c, d);
            double nut = dims.e / 2, ctr = Centre(c, g, p.B("welds") ? kf : 0, nut);
            double grip = tp + c.ColFaceTf + p.D("gripAdd"); // D2: the bolts also clamp the end plate of the opposite beam
            double boltL = BeamColumnAnalysis.BoltLength(c, d, grip);
            p["info_members"] = $"{BeamColumnAnalysis.Members(c)}\nbeam h={U.F(c.hb)}, tw={U.F(c.tw)}";
            p["info_plate"] = $"{U.F(tp)} × {U.F(H)} × {U.F(B)}";
            p["info_H"] = U.F(H);
            p["info_W"] = U.F(B);
            p["info_boltL"] = U.F(boltL);
            p.Set("H", H); p.Set("B", B); p.Set("boltL", boltL); p.Set("grip", Math.Round(grip, 2));

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            L.Add(Check.Rule(n >= 1, Severity.Error, $"At least 1 bolt row, 2 bolts (now {n} rows)"));
            double tmin = Math.Min(tp, c.ColFaceTf);
            if (!Full) { Detailing.EdgeMin(L, "e1", e1, d); Detailing.EdgeMax(L, "e1", e1, d, tp); }
            else
            {
                // sloped beam: a flange turns toward the nuts beside it
                double kfl = Math.Max(p.B("welds") ? kf : 0, (dims.m + dims.h + 8) * Math.Abs(Sloped.Tan((BeamColumnCtx)ctx))), clr = e1 - TfBolts(c, ctr, g, nut) - kfl;
                L.Add(Check.Rule(clr - d0 / 2 >= 0, Severity.Error, $"Bolt holes clear the beam flanges{(p.B("welds") ? " and welds" : "")}: {U.F(clr - d0 / 2)} ≥ 0"));
                L.Add(Check.Rule(clr >= nut + 2, Severity.Warning, $"Nuts clear the beam flanges{(p.B("welds") ? " and welds" : "")} (spanner): {U.F(clr)} ≥ {U.F(nut + 2)}"));
            }
            Detailing.EdgeMin(L, "e2", e2, d); Detailing.EdgeMax(L, "e2", e2, d, tp);
            if (n >= 2) Detailing.Pitch(L, "p1", p1, d, false, tmin);
            Detailing.Pitch(L, "p2", g, d, true, tmin);
            Detailing.PinnedPlate(L, tp, d);

            // plate on the beam end, between the beam flanges
            double bfMin = Math.Min(U.Mm(c.Bm.Outer(c.Right)), U.Mm(c.Bm.Outer(-c.Right))) * 2;
            if (Full && c.Channel) L.Add(Check.Rule(B / 2 >= Reach(c, ctr) - 1e-6, Severity.Warning, $"Plate covers the channel flanges: half width {U.F(B / 2)} ≥ {U.F(Reach(c, ctr))}"));
            else if (Full) L.Add(Check.Rule(B >= bfMin - 1e-6, Severity.Warning, $"Plate width {U.F(B)} ≥ beam flange width {U.F(bfMin)} (flanges welded over their full width)"));
            else BeamColumnAnalysis.BetweenBeamFlanges(L, c, top, H);
            if (!Full && !c.Channel)
            {
                // on a narrow flange the bolts beside the web need a wider plate whatever its sizes: usual practice (SCI P358), no warning
                double least = Math.Max(2.4 * d0, c.tw + 2 * ((p.B("welds") ? kf : 0) + nut + 2)) + 2 * Detailing.Cut * d0;
                if (B > bfMin + 1e-6 && least > bfMin) L.Add(new Check(Severity.Info, $"Plate width {U.F(B)} > beam flange width {U.F(bfMin)}: normal for a beam with narrow flanges"));
                else L.Add(Check.Rule(B <= bfMin + 1e-6, Severity.Warning, $"Plate width {U.F(B)} ≤ beam flange width {U.F(bfMin)} (plate stays under the flanges)"));
            }
            double webC = BeamColumnAnalysis.WebCenterRight(c), webFree = g / 2 - Math.Abs(ctr - webC) - c.tw / 2 - (p.B("welds") ? kf : 0);
            if (c.Channel) L.Add(Check.Rule(webFree >= d0 / 2 - 1e-6, Severity.Error, $"Bolt holes clear the beam web{(p.B("welds") ? " weld" : "")}: {U.F(webFree)} ≥ {U.F(d0 / 2)}"));
            L.Add(Check.Rule(webFree >= nut + 2 - 1e-6, Severity.Warning, $"Nut clears the web{(p.B("welds") ? " weld" : "")}: {U.F(webFree)} ≥ {U.F(nut + 2)}"));
            BeamColumnAnalysis.ChannelNote(L, c);

            // plate on the column
            double sgn = c.Right.DotProduct(c.ColA);
            double pc = c.BeamLineOnColA + sgn * ctr;                  // plate centre along ColA
            double lo = pc - B / 2, hi = pc + B / 2;
            BeamColumnAnalysis.OnColumnFace(L, c, Web, "Plate", lo, hi, true);
            if (!Web)
            {
                double wc = ColWebC(c);
                double holeFree = Math.Min(Math.Abs(pc - g / 2 - wc), Math.Abs(pc + g / 2 - wc)) - ColWebZone(c);
                Detailing.ClearOfRoot(L, "Column web", holeFree, d, nut);
                double edgeCol = Math.Min(pc - g / 2 - c.ColAMin, c.ColAMax - (pc + g / 2));
                Detailing.EdgeMin(L, "Column flange edge distance", edgeCol, d, Detailing.Rolled);
            }
            else
            {
                BeamColumnAnalysis.BeamBetweenColumnFlanges(L, c, tp);
                double headRoom = Math.Min(pc - g / 2 - c.ColFlangeInLo, c.ColFlangeInHi - (pc + g / 2)) - c.ColR;
                L.Add(Check.Rule(headRoom >= nut, Severity.Warning, $"Bolt heads on the far side clear the column root radii: {U.F(headRoom)} ≥ {U.F(nut)}"));
            }

            if (p.B("welds"))
            {
                Detailing.FilletWeld(L, "Plate-to-beam web weld", kf, tp, c.tw, Full ? c.hb - c.tfTop - c.tfBot - 2 * c.r : H);
                if (Full) L.Add(Check.Rule(ov >= kf + 3 - 1e-6, Severity.Warning, $"Plate beyond the beam {U.F(ov)} ≥ kf + 3 = {U.F(kf + 3)} (room for the outer flange welds)"));
                if (Full) Detailing.FilletWeld(L, "Plate-to-beam flange weld", kf, tp, Math.Min(c.tfTop, c.tfBot), c.Channel ? U.Mm(c.Bm.B) - c.tw - c.r : bfMin);
                L.Add(new Check(Severity.Info, Full ? "Full depth plate welded to the web and flanges (SCI P358); still a nominally pinned joint: keep the plate thin (tp ≤ 0.5·d)"
                    : "Plate is welded to the beam web only (SCI P358)"));
            }
            return L;
        }

        public void Prepare(Document doc, ParamSet p) => Sloped.Prepare(doc, p);

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            Evaluate(ctx, p);
            var c = ((BeamColumnCtx)ctx).Plumb(p.D("tp"));
            int d = BeamColumnAnalysis.BoltD(p); int n = p.I("rows");
            double p1 = p.D("p1"), e1 = p.D("e1"), g = p.D("g"), e2 = p.D("e2"), tp = p.D("tp"), top = p.D("top"), H = p.D("H"), B = p.D("B");
            double hT = H - Overhang(p); // beam top on the plate (P2: the plate top)

            // beam end bears on the plate
            if (c.PlumbCut) BeamColumnAnalysis.TrimBeamPlumb(doc, (BeamColumnCtx)ctx, tp, rec);
            else BeamColumnAnalysis.TrimBeam(doc, c, tp, rec);

            var N = -c.O;                                  // plate thickness from the column face toward the beam
            var Uv = c.Right;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            double ctr = Centre(c, g, p.B("welds") ? p.D("kf") : 0, BeamColumnAnalysis.Dims(c, d).e / 2), uw = B / 2 + webC - ctr; // beam web on the plate
            double yPlateBot = c.yTop - top - H;
            var f = new LocalFrame { O = c.Pc + c.V * U.Ft(yPlateBot) + Uv * U.Ft(ctr - B / 2), U = Uv, V = c.V, N = N };
            Log.Write($"End plate frame O={Log.P(f.O)} U={f.U} V={f.V} N={f.N}");

            var plate = Place.Plate(doc, c.Column, f, B, H, tp, f.P(B / 2, H / 2, 0)).As(PartRole.End);
            rec.Parts.Add(plate.Id);
            doc.Regenerate();

            for (int i = 0; i < n && !p.B("noBolts"); i++) // D2: the opposite plate shares the bolts of the first one
                foreach (var s in new[] { -1, 1 })
                {
                    var pt = f.P(B / 2 + s * g / 2, hT - e1 - i * p1, tp);
                    rec.Parts.Add(Place.Bolt(doc, plate, pt, N, c.V, d, p.D("grip"), p.D("boltL")).Id);
                }

            if (p.B("welds"))
            {
                int kf = p.I("kf"); bool site = p.S("weldType") == "Site";
                try
                {
                    double vB = hT - c.hb; // beam bottom on the plate
                    double rr = c.Channel ? Math.Max(c.r, kf + 1) : c.r; // section without root radii: the welds stop short of each other in the corner
                    double w0 = Full ? vB + c.tfBot + rr : 0, wl = Full ? c.hb - c.tfTop - c.tfBot - 2 * rr : H;
                    // the flat back of a channel runs to the outer edges, its weld stays between the flange levels like the inner one
                    rec.Parts.Add(Place.Weld(doc, plate, f.P(uw - c.tw / 2, w0, tp), c.V, N, -Uv, wl, kf, site).Id);
                    rec.Parts.Add(Place.Weld(doc, plate, f.P(uw + c.tw / 2, w0, tp), c.V, N, Uv, wl, kf, site).Id);
                    if (Full)
                    {
                        // sloped beam: a flange weld on the side the flange turns toward is lifted by kf·tanθ (as in R1/R2)
                        var c0 = (BeamColumnCtx)ctx;
                        double tanS = c.PlumbCut ? Math.Tan(c0.SlopeDeg * Math.PI / 180) * Math.Sign((-c0.O).DotProduct(c0.Up)) : 0;
                        Element FW(XYZ start, XYZ side, double len, XYZ dir = null)
                        {
                            double sUp = side.DotProduct(c.V);
                            if (Math.Abs(sUp) > 0.9 && sUp * tanS > 0) start += side * U.Ft(kf * Math.Abs(tanS));
                            return Place.Weld(doc, plate, start, dir ?? Uv, N, side, len, kf, site);
                        }
                        double uL = B / 2 - (U.Mm(c.Bm.Outer(-c.Right)) + ctr), uR = B / 2 + (U.Mm(c.Bm.Outer(c.Right)) - ctr);
                        // flanges: outer faces full width, inner faces from the tips to the root radius
                        rec.Parts.Add(FW(f.P(uL, hT, tp), c.V, uR - uL).Id);
                        rec.Parts.Add(FW(f.P(uL, vB, tp), -c.V, uR - uL).Id);
                        if (c.Channel)
                        {
                            // one inner face per flange, from the tip to the root radius, along the taper
                            double tipU = c.Open > 0 ? uR : uL, inU = uw + c.Open * (c.tw / 2 + Math.Max(c.RootR, kf + 1));
                            if (c.Taper > 0.01) tipU -= c.Open * 0.5 * c.RootR; // rounded toe
                            foreach (var tTop in new[] { true, false })
                            {
                                double At(double u) { double t = c.TfAt(tTop, u - B / 2 + ctr); return tTop ? hT - t : vB + t; }
                                XYZ a = f.P(tipU, At(tipU), tp), dv = f.P(inU, At(inU), tp) - a, dir = dv.Normalize();
                                var sd = N.CrossProduct(dir); if (sd.DotProduct(c.V) * (tTop ? -1 : 1) < 0) sd = -sd; // leg on the plate, toward the other flange
                                rec.Parts.Add(FW(a, sd, U.Mm(dv.GetLength()), dir).Id);
                            }
                            return plate;
                        }
                        double wL = B / 2 - c.tw / 2 - c.r, wR = B / 2 + c.tw / 2 + c.r;
                        foreach (var (v, sd) in new[] { (hT - c.tfTop, -1.0), (vB + c.tfBot, 1.0) })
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

    /// <summary>P7w: full depth end plate to the column web, between the column flanges (pinned).</summary>
    public class EndPlateFullDepthToWeb : EndPlate
    {
        public EndPlateFullDepthToWeb() : base(true, true) { }
        public override string Kind => "BeamColumn.EndPlateFullWeb";
        public override string Title => "Full depth end plate to column web";
        public override string Description => "Pinned. Plate over the full beam depth, welded to the web and flanges, bolted to the column web between the flanges.";
        public override Sketch Preview => Sketch.ColumnWebBeam(85)
            .Solid(77, 63, 8, 94, Sketch.Plate).Rect(77, 63, 8, 94, Sketch.Plate).Solid(85, 77, 3, 66, Sketch.Ink)
            .Weld(85, 70, 5, -5).Weld(85, 150, 5, 5)
            .BoltH(85, 73, 92, 3.5).BoltH(85, 73, 110, 3.5).BoltH(85, 73, 128, 3.5);
    }

    /// <summary>P7: full depth end plate to the column flange (pinned).</summary>
    public class EndPlateFullDepth : EndPlate
    {
        public EndPlateFullDepth() : base(false, true) { }
        public override string Kind => "BeamColumn.EndPlateFull";
        public override string Title => "Full depth end plate to column flange";
        public override string Description => "Pinned. Plate over the full beam depth, welded to the web and flanges, bolted between the flanges to the column flange.";
        public override Sketch Preview => Sketch.ColumnBeam(118)
            .Solid(110, 63, 8, 94, Sketch.Plate).Rect(110, 63, 8, 94, Sketch.Plate).Solid(118, 77, 3, 66, Sketch.Ink)
            .Weld(118, 70, 5, -5).Weld(118, 150, 5, 5)
            .BoltH(118, 101, 92, 3.5).BoltH(118, 101, 110, 3.5).BoltH(118, 101, 128, 3.5);
    }
}
