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
    /// <summary>T4: two beams with bearing end plates (planed, projecting below the beam) side by side on the axis of an I-column. The
    /// ends are bolted together through a shim in the lower half of the beam; packing plates and bolts hold the bottom flanges on the cap
    /// plate; ribs on the column web under the cap plate take the reaction (KNUBA guide).</summary>
    public class CapBearing : CapNode
    {
        protected override bool Two => true;
        protected override bool TubeOk => false;
        protected override double MaxSlope => 0.5;
        public override string Kind => "BeamColumn.CapBearing";
        public override string Title => "Two beams with bearing end plates on a cap plate";
        public override string Description => "Pinned. Planed end plates bear on the cap plate at the column axis, bolted to each other through a shim; ribs on the column web under the plate. I-columns, horizontal beams.";
        protected override Sketch Draw(MemberKind col) => CapSketches.BearingRibs();
        protected override IList<(string, Sketch)> Dims(MemberKind col) => CapSketches.Dims(4, col);

        static double Br(CapCtx t) => Math.Round(2 * t.S.Max(s => Math.Max(s.FlHi - s.WebR, s.WebR - s.FlLo)));
        /// <summary>The bolts through the end plates pass over the heads of the flange bolts (same gauge line).</summary>
        static bool Meet(BeamColumnCtx c, int d, double a) { var m = BeamColumnAnalysis.Dims(c, d); return a < m.e / 2 + m.m + m.h + 8; }
        /// <summary>Lowest height of a bolt through the end plates above the beam underside, clear of the flange bolt heads.</summary>
        static double AboveHeads(BeamColumnCtx c, int d, double tf) { var m = BeamColumnAnalysis.Dims(c, d); return tf + (FamilyService.Iso.TryGetValue(d, out var i) ? i.k + i.h : 0.9 * d) + m.e / 2; }
        static double FlangeRow(CapCtx t, ParamSet p) => p.D("gs") / 2 + p.D("tr") + p.D("a");

        public override ParamSet Defaults(Document doc, object ctx)
        {
            var t = (CapCtx)ctx; var c = t.C; var p = new ParamSet();
            double tw = t.S.Max(s => s.C.tw), tf = t.S.Max(s => s.C.tfBot), r = t.S.Max(s => s.C.r), hb = t.S.Min(s => s.C.hb), off = t.S.Max(s => Math.Abs(s.WebR));
            double bf = t.S.Min(s => 2 * Math.Min(s.FlHi - s.WebR, s.WebR - s.FlLo)), clear = t.CD / 2 - t.Tf;
            double tr = CapParts.Thick(Math.Max(12, 1.5 * tw)), kr = Detailing.DefaultLeg(tr, tw), tc = CapParts.Thick(Math.Max(20, tr + 4)), kf = Detailing.DefaultLeg(tc, Math.Min(t.Tf, t.Tw));
            double gs = 6, ar = Math.Min(20, Math.Floor(1.5 * tr)); ar = BeamColumnAnalysis.Thicknesses.Last(x => x <= ar);
            double trc = CapParts.Thick(Math.Max(16, 2 * tr * 0.6)), krc = Detailing.DefaultLeg(trc, t.WebT);
            int d = 12;
            foreach (int x in new[] { 24, 20, 16, 12 }.Where(x => x <= BeamColumnAnalysis.DefaultBolt(hb, c.BoltSizes) && (c.BoltSizes.Count == 0 || c.BoltSizes.Contains(x))))
            {
                double e = BeamColumnAnalysis.Dims(c, x).e / 2, g1 = 2 * Math.Max(tw / 2 + r + e + 1, off + t.Tw / 2 + kf + e + 2); d = x;
                if (g1 + 2.4 * Detailing.D0(x) <= bf && 2 * (e + 2) + kf + Math.Max(kr, trc / 2 + krc - gs / 2 - tr) + gs / 2 + tr <= clear) break;
            }
            double d0 = Detailing.D0(d), nut = BeamColumnAnalysis.Dims(c, d).e / 2;
            p["bolt"] = "M" + d; p["tc"] = U.F(tc); p.Set("ox", Math.Max(15, kf + 5));
            double g = Math.Max(2.4 * d0, 2 * Math.Max(tw / 2 + Math.Max(r, kr) + nut + 2, off + t.Tw / 2 + kf + nut + 2));
            p.Set("g", Math.Max(U.Ceil5(g), Math.Min(U.Ceil5(0.55 * bf), Math.Floor((bf - 2 * 1.5 * d0) / 5) * 5)));
            p.Set("oy", Math.Max(p.D("ox"), U.Ceil5((Br(t) - t.CW) / 2 + off)));
            p["tr"] = U.F(tr); p["ar"] = U.F(ar); p.Set("gs", gs); p.Set("kr", kr);
            double x0 = Math.Max(kr, trc / 2 + krc - gs / 2 - tr) + nut + 2, x1 = clear - kf - nut - 2 - gs / 2 - tr;
            p.Set("a", Math.Round(x1 > x0 ? (x0 + x1) / 2 : x0));
            p.Set("bb", U.Ceil5(Math.Max(Math.Max(tf + kr + nut + 2, 1.5 * d0), Meet(c, d, p.D("a")) ? AboveHeads(c, d, tf) + 2 : 0))); p.Set("bp", Detailing.DefaultPitch(d)); p.Set("rows", 2);
            p["trc"] = U.F(trc); p.Set("hrc", Math.Ceiling(Math.Max(150, 0.6 * t.CD) / 10) * 10);
            p.Set("welds", true); p.Set("kf", kf); p.Set("krc", krc); p["weldType"] = "Shop";
            Evaluate(ctx, p);
            return p;
        }

        public override List<FieldDef> Fields(Document doc, object ctx)
        {
            var t = (CapCtx)ctx; var th = CapParts.ThicknessOptions;
            return new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Bearing end plates", "tr", "End plate thickness", FieldKind.Choice) { Options = th, Sym = "tr" },
                new FieldDef("Bearing end plates", "ar", "Projection below the beam = packing thickness", FieldKind.Choice) { Options = th, Sym = "ar" },
                new FieldDef("Bearing end plates", "gs", "Shim between the end plates") { Sym = "g" },
                new FieldDef("Bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(t.C), Sym = "d" },
                new FieldDef("Bolts", "g", "Gauge") { Sym = "p2" },
                new FieldDef("Bolts", "rows", "Bolt rows through the end plates", FieldKind.Number, ""),
                new FieldDef("Bolts", "bb", "Lowest row above the beam underside") { Sym = "c" },
                new FieldDef("Bolts", "bp", "Pitch of the bolt rows") { Sym = "p1" },
                new FieldDef("Bolts", "a", "Flange bolts to the end plate") { Sym = "a1" },
                new FieldDef("Bolts", "info_boltL", "Bolt length", FieldKind.Info),
                new FieldDef("Cap plate", "tc", "Cap plate thickness", FieldKind.Choice) { Options = th, Sym = "tc" },
                new FieldDef("Cap plate", "ox", "Beyond the column, along the beam") { Sym = "c1" },
                new FieldDef("Cap plate", "oy", "Beyond the column, across") { Sym = "c2" },
                new FieldDef("Cap plate", "info_cap", "Cap plate", FieldKind.Info),
                new FieldDef("Column", "trc", "Ribs under the cap plate, thickness", FieldKind.Choice) { Options = th, Sym = "ts" },
                new FieldDef("Column", "hrc", "Ribs under the cap plate, length") { Sym = "hr" },
                new FieldDef("Column", "info_col", "Column length", FieldKind.Info),
                new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool),
                new FieldDef("Welds", "kr", "Weld leg, end plate to beam") { Sym = "kf" },
                new FieldDef("Welds", "kf", "Weld leg, column to cap plate") { Sym = "kf1" },
                new FieldDef("Welds", "krc", "Weld leg, ribs") { Sym = "kf2" },
                new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } },
            };
        }

        static double RibWidth(CapCtx t) => Math.Floor((t.CW - t.Tw) / 2 - 5);

        public override List<Check> Evaluate(object ctx, ParamSet p)
        {
            var t = (CapCtx)ctx; var L = new List<Check>(); var c = t.C;
            int d = BeamColumnAnalysis.BoltD(p), n = Math.Max(1, p.I("rows")); double d0 = Detailing.D0(d); var dm = BeamColumnAnalysis.Dims(c, d); double nut = dm.e / 2;
            double tr = p.D("tr"), ar = p.D("ar"), gs = p.D("gs"), tc = p.D("tc"), g = p.D("g"), kr = p.D("kr"), kf = p.D("kf"), krc = p.D("krc"), trc = p.D("trc"), hrc = p.D("hrc"), ox = p.D("ox"), oy = p.D("oy"), bb = p.D("bb"), bp = p.D("bp"), a = p.D("a");
            bool welds = p.B("welds"); double w = welds ? 1 : 0, br = Br(t), off = t.S.Max(s => Math.Abs(s.WebR)), hb = t.S.Min(s => s.C.hb), row = FlangeRow(t, p);
            double tf = t.S.Max(s => s.C.tfBot), tw = t.S.Max(s => s.C.tw), r = t.S.Max(s => s.C.r);
            p.Set("sloped", false);
            double z = t.S.Min(s => s.Z0) - ar - tc;
            p["info_members"] = MembersInfo(t);
            p["info_boltL"] = $"{U.F(BeamColumnAnalysis.BoltLength(c, d, 2 * tr + gs))} / {U.F(BeamColumnAnalysis.BoltLength(c, d, tf + ar + tc))}";
            p["info_cap"] = $"{U.F(tc)} × {U.F(t.CD + 2 * ox)} × {U.F(t.CW + 2 * oy)}";
            p["info_col"] = $"{(z > t.Top ? "+" : "")}{U.F(Math.Round(z - t.Top, 1))} mm";
            BeamColumnAnalysis.BoltAvailable(L, c, d);
            CapParts.ColumnLength(L, t.C, z - t.Top);
            foreach (var s in t.S)
            {
                double ext = Math.Min(s.EndA, s.EndA - gs / 2 - tr);
                L.Add(Check.Rule(ext <= Pairs.ReachMm + 1e-6, Severity.Error, $"Beam lengthened by {U.F(Math.Max(0, ext))} ≤ {U.F(Pairs.ReachMm)}"));
            }
            double dz = Math.Abs(t.S[0].Z0 - t.S[1].Z0);
            L.Add(Check.Rule(dz <= 1 + 1e-6, Severity.Error, $"Beam undersides at one level, difference {U.F(dz)} ≤ 1"));
            double dw = Math.Abs(t.S[0].WebR - t.S[1].WebR);
            L.Add(Check.Rule(dw <= 2 + 1e-6, Severity.Error, $"Beam webs in one line, offset {U.F(dw)} ≤ 2"));
            if (off > 2) L.Add(new Check(Severity.Warning, $"Beam web {U.F(off)} mm off the column axis: the load is eccentric"));
            // bearing end plates
            L.Add(Check.Rule(ar <= 1.5 * tr + 1e-6, Severity.Warning, $"End plate projection below the beam {U.F(ar)} ≤ 1.5·t = {U.F(1.5 * tr)} (longer: check the end for buckling, DBN V.2.6-198)"));
            L.Add(Check.Rule(ar >= 10 - 1e-6, Severity.Warning, $"End plate projection below the beam {U.F(ar)} ≥ 10 (bearing clear of the bottom flange)"));
            L.Add(Check.Rule(tr >= tw - 1e-6, Severity.Warning, $"End plate t = {U.F(tr)} ≥ beam web tw = {U.F(tw)}"));
            L.Add(Check.Rule(gs >= 4 && gs <= 40, Severity.Error, $"Shim thickness {U.F(gs)} within 4…40"));
            L.Add(new Check(Severity.Info, "Bearing end of the end plates planed; bearing stress, ribs and their welds by calculation"));
            // bolts through the end plates
            double tmin = Math.Min(tr, tf);
            Detailing.Pitch(L, "Gauge p2", g, d, true, tmin);
            Detailing.EdgeMin(L, "End plate side edge", (br - g) / 2, d);
            Detailing.EdgeMin(L, "Beam flange edge distance", t.S.Min(s => MinEdge(s, g)), d, Detailing.Rolled);
            if (n > 1) Detailing.Pitch(L, "Row pitch p1", bp, d, false, tr);
            double kw = Math.Max(r, w * kr);
            L.Add(Check.Rule(g / 2 - tw / 2 - kw >= nut - 1e-6, Severity.Error, $"Nuts clear the beam web{(welds ? " weld" : "")} and root radius: {U.F(g / 2 - tw / 2 - kw)} ≥ {U.F(nut)}"));
            L.Add(Check.Rule(bb - tf - w * kr >= nut - 1e-6, Severity.Error, $"Lowest bolts clear the bottom flange{(welds ? " weld" : "")}: {U.F(bb - tf - w * kr)} ≥ {U.F(nut)}"));
            if (Meet(c, d, a)) L.Add(Check.Rule(bb >= AboveHeads(c, d, tf) - 1e-6, Severity.Error, $"Lowest bolts clear the heads of the flange bolts: {U.F(bb)} ≥ {U.F(AboveHeads(c, d, tf))}"));
            L.Add(Check.Rule(bb + (n - 1) * bp <= hb / 2 + 1e-6, Severity.Warning, $"Upper bolt row {U.F(bb + (n - 1) * bp)} ≤ h/2 = {U.F(hb / 2)} above the beam underside (bolts in the lower half: the ends can rotate)"));
            // flange bolts: head beside the end plate, nut between the rib and the column flange
            double under = t.CD / 2 - t.Tf - row;
            L.Add(Check.Rule(a >= w * kr + nut - 1e-6, Severity.Error, $"Flange bolts clear the end plate: {U.F(a)} ≥ {U.F(w * kr + nut)}"));
            L.Add(Check.Rule(under >= w * kf + nut - 1e-6, Severity.Error, $"Nuts under the cap plate clear the column flange: {U.F(under)} ≥ {U.F(w * kf + nut)}"));
            L.Add(Check.Rule(row - trc / 2 >= w * krc + nut - 1e-6, Severity.Error, $"Nuts under the cap plate clear the rib: {U.F(row - trc / 2)} ≥ {U.F(w * krc + nut)}"));
            L.Add(Check.Rule(g / 2 - off - t.Tw / 2 - w * kf >= nut - 1e-6, Severity.Error, $"Nuts under the cap plate clear the column web{(welds ? " weld" : "")}: {U.F(g / 2 - off - t.Tw / 2 - w * kf)} ≥ {U.F(nut)}"));
            // cap plate and ribs
            L.Add(Check.Rule(tc >= 20 - 1e-6, Severity.Warning, $"Cap plate t = {U.F(tc)} ≥ 20 (usual 20–30)"));
            L.Add(Check.Rule(Math.Min(ox, oy) >= w * kf + 3 - 1e-6, Severity.Error, $"Cap plate beyond the column {U.F(Math.Min(ox, oy))} ≥ weld leg + 3 = {U.F(w * kf + 3)}"));
            L.Add(Check.Rule(t.CW + 2 * oy - 2 * off >= br - 1e-6, Severity.Warning, $"Cap plate width {U.F(t.CW + 2 * oy - 2 * off)} ≥ end plate width {U.F(br)}"));
            double wr = RibWidth(t);
            L.Add(Check.Rule(wr >= 40, Severity.Error, $"Rib width {U.F(wr)} ≥ 40"));
            L.Add(Check.Rule(wr <= 14 * trc + 1e-6, Severity.Warning, $"Rib width {U.F(wr)} ≤ 14·t = {U.F(14 * trc)} (local buckling)"));
            L.Add(Check.Rule(hrc >= wr, Severity.Warning, $"Rib length {U.F(hrc)} ≥ its width {U.F(wr)}"));
            if (welds)
            {
                Detailing.FilletWeld(L, "End plate to beam web weld", kr, tr, tw, hb - 2 * tf - 2 * r);
                Detailing.FilletWeld(L, "Rib weld", krc, trc, t.WebT, Math.Min(wr - Math.Max(kf, krc) - 1, hrc));
                CapParts.ColumnWeld(L, t, kf, tc);
            }
            BuiltUp.Note(L, c, true); if (t.S.FirstOrDefault(s => s.C.FlTaper > 0) is CapSide sloping) BuiltUp.BeamNote(L, sloping.C);
            return L;
        }

        public override Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var t = (CapCtx)ctx; Evaluate(ctx, p);
            int d = BeamColumnAnalysis.BoltD(p), n = Math.Max(1, p.I("rows")), kr = p.I("kr"), kf = p.I("kf"), krc = p.I("krc");
            double tr = p.D("tr"), ar = p.D("ar"), gs = p.D("gs"), tc = p.D("tc"), g = p.D("g"), trc = p.D("trc"), hrc = p.D("hrc"), hw = t.CW / 2 + p.D("oy"), d0 = Detailing.D0(d), br = Br(t);
            bool welds = p.B("welds"), site = p.S("weldType") == "Site"; var notes = new List<string>();
            for (int j = 0; j < 2; j++) TrimEnd(doc, t, j, gs / 2 + tr, rec);
            var lv = t.Level(t.S.Min(s => s.Z0) - ar);              // top of the cap plate
            CapParts.FitColumn(doc, t, new[] { lv }, tc, rec);
            double web = t.S[0].WebR, hd = t.CD / 2;
            var cap = CapParts.Cap(doc, lv, -hd - p.D("ox"), hd + p.D("ox"), -hw, hw, tc, rec);

            Element End(CapSide s)
            {
                var c = s.C; double h = c.hb + ar;
                var f = new LocalFrame { O = s.B0 + s.A * U.Ft(gs / 2) + s.R * U.Ft(web - br / 2) - s.Vb * U.Ft(ar), U = s.R, V = s.Vb, N = s.A };
                var pl = Place.Plate(doc, null, f, br, h, tr, f.P(br / 2, h / 2, 0)).As(PartRole.Rib);
                rec.Parts.Add(pl.Id); doc.Regenerate();
                if (!welds) return pl;
                double q = Math.Max(c.r, kr + 1), y0 = ar + c.tfBot + q, y1 = h - c.tfTop - q, uc = br / 2 + s.WebR - web;
                CapParts.Weld(doc, pl, f.P(uc - c.tw / 2, y0, tr), f.V, f.N, -f.U, y1 - y0, kr, site, rec, notes);
                CapParts.Weld(doc, pl, f.P(uc + c.tw / 2, y0, tr), f.V, f.N, f.U, y1 - y0, kr, site, rec, notes);
                // flanges from inside (the packing plate and the bearing face keep the outside free)
                double lo = br / 2 + s.FlLo - web, hi = br / 2 + s.FlHi - web;
                foreach (var top in new[] { false, true })
                    foreach (var (u0, u1) in new[] { (lo, uc - c.tw / 2 - q), (uc + c.tw / 2 + q, hi) })
                    {
                        if (u1 - u0 < 10) continue;
                        XYZ On(double u) { double tf = BuiltUp.BeamT(c, top, u - uc); return f.P(u, top ? h - tf : ar + tf, tr); }
                        var (dir, sd, len) = BuiltUp.Along(On(u0), On(u1), top ? -f.V : f.V);
                        CapParts.Weld(doc, pl, On(u0), dir, f.N, sd, len, kr, site, rec, notes);
                    }
                return pl;
            }
            var e1 = End(t.S[0]); End(t.S[1]);

            // shim round the bolts, then the bolts through both end plates
            double b0 = p.D("bb"), bp = p.D("bp"), e = U.Ceil5(1.5 * d0), hs = (n - 1) * bp + 2 * e; var s1 = t.S[0];
            double y = Math.Max(b0 - e, -ar); hs -= y - (b0 - e); double ws = Math.Min(br, g + 2 * e);
            var fs = new LocalFrame { O = s1.B0 - s1.A * U.Ft(gs / 2) + s1.R * U.Ft(web - ws / 2) + s1.Vb * U.Ft(y), U = s1.R, V = s1.Vb, N = s1.A };
            var shim = Place.Plate(doc, null, fs, ws, hs, gs, fs.P(ws / 2, hs / 2, 0)); rec.Parts.Add(shim.Id); doc.Regenerate();
            double grip = 2 * tr + gs;
            for (int i = 0; i < n; i++)
                foreach (int q in new[] { -1, 1 })
                    rec.Parts.Add(Place.Bolt(doc, e1, s1.B0 + s1.A * U.Ft(gs / 2 + tr) + s1.R * U.Ft(web + q * g / 2) + s1.Vb * U.Ft(b0 + i * bp), s1.A, s1.Vb, d, grip, BeamColumnAnalysis.BoltLength(t.C, d, grip)).Id);

            // packing plates and flange bolts
            double row = FlangeRow(t, p);
            foreach (var s in t.S)
            {
                double bf = 2 * Math.Min(s.FlHi - s.WebR, s.WebR - s.FlLo), lp = Math.Min(3 * d0, 2 * (row - gs / 2 - tr - 1)), wp = Math.Min(bf, g + 3 * d0);
                CapParts.Cap(doc, s, row - lp / 2, row + lp / 2, s.WebR - wp / 2, s.WebR + wp / 2, ar, rec).As(PartRole.Cover);
                double gr = BuiltUp.BeamT(s.C, false, g / 2, BeamColumnAnalysis.Dims(s.C, d).e + 2) + ar + tc;
                foreach (int q in new[] { -1, 1 })
                    rec.Parts.Add(Place.Bolt(doc, cap, s.P(row, s.WebR + q * g / 2, -ar - tc), -s.Vb, s.A, d, gr, BeamColumnAnalysis.BoltLength(s.C, d, gr + BuiltUp.BeamWash(s.C))).Id);
            }

            // ribs on the column web under the end plates
            double wr = RibWidth(t);
            foreach (int q in new[] { -1, 1 })
            {
                var f = new LocalFrame { O = lv.P(-trc / 2, q * t.Tw / 2, -tc), U = lv.R * q, V = -t.Up, N = lv.A };
                var rib = Place.Plate(doc, null, f, wr, hrc, trc, f.P(wr / 2, hrc / 2, 0)).As(PartRole.Rib); rec.Parts.Add(rib.Id); doc.Regenerate();
                RibCorner.Free(doc, rib, f.P(wr, hrc, trc / 2), -f.U, wr, hrc);
                if (!welds) continue;
                double k = krc + 1;
                foreach (var (z, nn) in new[] { (0.0, -f.N), (trc, f.N) })
                {
                    CapParts.Weld(doc, rib, f.P(k, 0, z), f.U, nn, f.V, wr - k, krc, site, rec, notes);
                    CapParts.Weld(doc, rib, f.P(0, k, z), f.V, nn, f.U, hrc - k, krc, site, rec, notes);
                }
            }
            if (welds) CapParts.ColumnWelds(doc, t, lv, tc, cap, -1e6, 1e6, kf, site, rec, notes, rib: trc / 2 + krc + 1);
            if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
            return cap;
        }
    }
}
