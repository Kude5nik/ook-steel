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
    /// <summary>T7 (ridge variant A, Pavel 2026-12-24): two beams joined by end plates over the column axis, bolted together (plumb; square to the beams when these lie in one line, Pavel 2026-12-25); the column ends
    /// below them under its cap plate(s), bolted to the bottom flanges as in T3. The end plates stay below the beam tops: purlins pass over them.</summary>
    public class CapRidge : CapBolted
    {
        protected override bool Two => true;
        protected override double MaxSlope => 30;
        public override bool ChannelBeams => false;
        public override string Kind => "BeamColumn.CapRidge";
        public override string Title => "Beams joined by end plates on a cap plate";
        public override string Description => "Rigid between the beams, pinned on the column. Plumb end plates bolted together over the column axis, bottom flanges bolted to the cap plate. The usual ridge over a middle column.";
        protected override Sketch Draw(MemberKind col) => CapSketches.Joined(col);
        protected override IList<(string, Sketch)> Dims(MemberKind col) => CapSketches.Dims(7, col);

        // ---- geometry of the plates: heights along the column axis above its axis point ----
        static double Web(CapCtx t) => t.S.Average(s => s.WebR);
        /// <summary>Lower edge: clear of the sloped cap plates; upper edge: not above the beam tops.</summary>
        static double Lo(CapCtx t, double tj) => t.S.Max(s => s.Z0 + Math.Max(0, s.M * tj));
        static double Hi(CapCtx t, double tj) => t.S.Min(s => s.Z0 + s.C.hb / s.K + Math.Min(0, s.M * tj));
        /// <summary>Inner faces of the beam flanges at the plate.</summary>
        static double FlangeLo(CapCtx t, double tj) => t.S.Max(s => s.Z0 + s.M * tj + (s.C.tfBot + BuiltUp.BeamMore(s.C, 0, 0) / 2) / s.K);   // tapered flanges: as thick as about at the bolts
        static double FlangeHi(CapCtx t, double tj) => t.S.Min(s => s.Z0 + s.M * tj + (s.C.hb - s.C.tfTop - BuiltUp.BeamMore(s.C, 0, 0) / 2) / s.K);
        static double Width(CapCtx t) => t.S.Min(s => 2 * Math.Min(s.FlHi - s.WebR, s.WebR - s.FlLo));
        static double Room(CapCtx t, ParamSet p, double nut) => (p.B("welds") ? p.D("kj") * (1 + t.S.Max(s => Math.Abs(s.M))) : 0) + nut + 2;

        static double Head(int d) => FamilyService.Iso.TryGetValue(d, out var i) ? i.k + i.h : 0.9 * d;
        /// <summary>Heights of the bolt rows above the lower edge of the plates: one row at the bottom, the others from the top down.</summary>
        static List<double> JointRows(CapCtx t, ParamSet p)
        {
            double tj = p.D("tj"), h = Hi(t, tj) - Lo(t, tj); int n = Math.Max(1, p.I("nt"));
            var l = new List<double> { p.D("bb") }; for (int i = n - 1; i >= 0; i--) l.Add(h - p.D("bt") - i * p.D("bp"));
            return l;
        }
        /// <summary>Lowest row that clears the bottom flange and the heads of the bolts to the cap plate, x from the column axis.</summary>
        static double Lowest(CapCtx t, ParamSet p, (double e, double m, double h) dm, double x)
        {
            double tj = p.D("tj"), y = FlangeLo(t, tj) + Room(t, p, dm.e / 2) - Lo(t, tj);
            if (x - tj < dm.e / 2 + dm.m + dm.h + 8)
                y = Math.Max(y, t.S.Max(s => s.Z0 + Math.Max(s.M * tj, s.M * (x + dm.e / 2)) + s.C.tfBot / s.K) + Head(BeamColumnAnalysis.BoltD(p)) + dm.e / 2 + 2 - Lo(t, tj));
            return y;
        }

        /// <summary>Lowest row above the plate bottom, upper row below the plate top: a socket fits over nut and head beside the flanges, which lean toward the bolts.</summary>
        static double SocketLow(CapCtx t, int d, (double e, double m, double h) dm, double tj) => FlangeLo(t, tj) - Lo(t, tj) + Erection.SocketRoom(d, dm, t.S.Max(s => s.M));
        static double SocketHigh(CapCtx t, int d, (double e, double m, double h) dm, double tj) => Hi(t, tj) - FlangeHi(t, tj) + Erection.SocketRoom(d, dm, t.S.Max(s => -s.M));

        protected override double EndPlateT(ParamSet p) => p.D("tj");
        protected override double EndPlateWeld(ParamSet p) => p.B("welds") ? p.D("kj") : 0;

        protected override void JointDefaults(CapCtx t, ParamSet p)
        {
            var c = t.C; int d = BeamColumnAnalysis.BoltD(p); double d0 = Detailing.D0(d); var dm = BeamColumnAnalysis.Dims(c, d);
            double tw = t.S.Max(s => s.C.tw), r = t.S.Max(s => s.C.r), bf = Width(t);
            double tj = CapParts.Thick(Math.Max(16, d)); p["tj"] = U.F(tj); p.Set("kj", Detailing.DefaultLeg(tj, tw));
            double g0 = Math.Max(2.4 * d0, 2 * (tw / 2 + Math.Max(r, p.D("kj")) + dm.e / 2 + 2));
            p.Set("gj", Math.Max(U.Ceil5(g0), Math.Min(U.Ceil5(0.55 * bf), Math.Floor((bf - 3 * d0) / 5) * 5)));
            p.Set("bj", Math.Max(U.Ceil5(bf), U.Ceil5(p.D("gj") + 3 * d0)));
        }
        protected override void JointRowDefaults(CapCtx t, ParamSet p)
        {
            double x = Inner(t, p); t = t.AlongLine();
            var c = t.C; int d = BeamColumnAnalysis.BoltD(p); double d0 = Detailing.D0(d), tj = p.D("tj"); var dm = BeamColumnAnalysis.Dims(c, d);
            double h = Hi(t, tj) - Lo(t, tj), edge = 1.5 * d0;
            p.Set("bb", U.Ceil5(Math.Max(edge, Lowest(t, p, dm, x)))); p.Set("bt", U.Ceil5(Math.Max(edge, Hi(t, tj) - FlangeHi(t, tj) + Room(t, p, dm.e / 2))));
            p.Set("bp", Detailing.DefaultPitch(d));
            double low = Math.Max(p.D("bb"), SocketLow(t, d, dm, tj)), up = Math.Max(p.D("bt"), SocketHigh(t, d, dm, tj));
            if (h - low - up >= 2.2 * d0) { p.Set("bb", U.Ceil5(low)); p.Set("bt", U.Ceil5(up)); }   // a shallow steep beam has no room for it: a warning says so
            double free = h - p.D("bb") - p.D("bt"); p.Set("nt", free >= 2.6 * p.D("bp") ? 2 : 1);
        }
        protected override void JointFields(CapCtx t, List<FieldDef> L)
        {
            int at = L.FindIndex(f => f.Key == "stiff");
            L.InsertRange(at, new[]
            {
                new FieldDef("End plates", "tj", "End plate thickness", FieldKind.Choice) { Options = CapParts.ThicknessOptions, Sym = "tp" },
                new FieldDef("End plates", "bj", "End plate width") { Sym = "bp" },
                new FieldDef("End plates", "info_joint", "End plate", FieldKind.Info),
                new FieldDef("End plates", "gj", "Gauge of the bolts through the end plates") { Sym = "p3" },
                new FieldDef("End plates", "nt", "Upper bolt rows", FieldKind.Number, ""),
                new FieldDef("End plates", "bt", "Upper row below the plate top") { Sym = "e1" },
                new FieldDef("End plates", "bp", "Pitch of the upper rows") { Sym = "p1" },
                new FieldDef("End plates", "bb", "Lowest row above the plate bottom") { Sym = "c" },
            });
            L.Insert(L.FindIndex(f => f.Key == "weldType"), new FieldDef("Welds", "kj", "Weld leg, end plate to beam") { Sym = "kf" });
        }

        protected override void JointChecks(CapCtx t, ParamSet p, List<Check> L)
        {
            double x = Inner(t, p); t = t.AlongLine();
            var c = t.C; int d = BeamColumnAnalysis.BoltD(p); double d0 = Detailing.D0(d), tj = p.D("tj"), kj = EndPlateWeld(p), g = p.D("gj"), b = p.D("bj"); var dm = BeamColumnAnalysis.Dims(c, d); double nut = dm.e / 2;
            double h = Hi(t, tj) - Lo(t, tj), tw = t.S.Max(s => s.C.tw), r = t.S.Max(s => s.C.r); int n = p.I("nt"); var rows = JointRows(t, p);
            p["info_joint"] = $"2 × {U.F(tj)} × {U.F(b)} × {U.F(Math.Round(h, 1))}, {2 * rows.Count} M{d} × {U.F(BeamColumnAnalysis.BoltLength(c, d, 2 * tj))}";
            double dh = Math.Abs(t.S[0].C.hb / t.S[0].K - t.S[1].C.hb / t.S[1].K), dw = Math.Abs(t.S[0].WebR - t.S[1].WebR);
            L.Add(Check.Rule(dh <= 10, Severity.Error, $"Beams of one depth, difference {U.F(dh)} ≤ 10 (else take T3)"));
            L.Add(Check.Rule(dw <= 2 + 1e-6, Severity.Error, $"Beam webs in one line, offset {U.F(dw)} ≤ 2"));
            L.Add(Check.Rule(tj >= 0.8 * d - 1e-6, Severity.Warning, $"End plate t = {U.F(tj)} ≥ 0.8·d = {U.F(0.8 * d)} (it bends in the joint: check it by calculation)"));
            L.Add(Check.Rule(b >= Width(t) - 5, Severity.Warning, $"End plate width {U.F(b)} ≥ beam flange {U.F(Width(t))} (room for the flange welds)"));
            L.Add(Check.Rule(n >= 1 && n <= 6, Severity.Error, $"Upper bolt rows {n} within 1…6"));
            Detailing.Pitch(L, "Gauge p3", g, d, true, tj); if (n > 1) Detailing.Pitch(L, "Row pitch p1", p.D("bp"), d, false, tj);
            Detailing.EdgeMin(L, "End plate side edge", (b - g) / 2, d);
            Detailing.EdgeMin(L, "End plate top edge", p.D("bt"), d); Detailing.EdgeMin(L, "End plate bottom edge", p.D("bb"), d);
            double free = g / 2 - tw / 2 - Math.Max(r, kj);
            L.Add(Check.Rule(free >= nut - 1e-6, Severity.Error, $"Nuts clear the beam web{(kj > 0 ? " weld" : "")} and root radius: {U.F(free)} ≥ {U.F(nut)}"));
            double low = Lowest(t, p, dm, x) - 2, high = Hi(t, tj) - FlangeHi(t, tj) + Room(t, p, nut) - 2;
            L.Add(Check.Rule(p.D("bb") >= low - 1e-6, Severity.Error, $"Lowest bolts clear the bottom flange and the bolts to the cap plate: {U.F(p.D("bb"))} ≥ {U.F(low)}"));
            L.Add(Check.Rule(p.D("bt") >= high - 1e-6, Severity.Error, $"Upper bolts clear the top flange: {U.F(p.D("bt"))} ≥ {U.F(high)}"));
            double sLow = SocketLow(t, d, dm, tj) - 1, sHigh = SocketHigh(t, d, dm, tj) - 1;
            if (t.S.Any(s => !s.Flat)) L.Add(Check.Rule(p.D("bb") >= sLow - 1e-6 && p.D("bt") >= sHigh - 1e-6, Severity.Warning, $"Room for the socket wrench beside the beam flanges (below / above): {U.F(p.D("bb"))} ≥ {U.F(sLow)} / {U.F(p.D("bt"))} ≥ {U.F(sHigh)}"));
            L.Add(Check.Rule(rows[1] - rows[0] >= 2.2 * d0 - 1e-6, Severity.Error, $"Lowest row to the upper rows {U.F(rows[1] - rows[0])} ≥ 2.2·d0 = {U.F(2.2 * d0)}"));
            double inner = x - tj - kj;
            L.Add(Check.Rule(inner >= nut - 1e-6, Severity.Error, $"Bolts to the cap plate clear the end plate{(kj > 0 ? " and its weld" : "")}: {U.F(inner)} ≥ {U.F(nut)}"));
            if (kj > 0) Detailing.FilletWeld(L, "End plate weld", kj, tj, tw, h - 2 * t.S.Max(s => s.C.tfBot) - 2 * Math.Max(r, kj + 1));
            if (t.S.Any(s => !s.Flat)) L.Add(new Check(Severity.Info, "Beam ends are cut plumb; the wedge between the two cap plates at the ridge stays open under the end plates"));
            L.Add(new Check(Severity.Info, "Moment of the beams: bolts, end plates and flange welds by calculation (EN 1993-1-8 6.2)"));
        }

        protected override void JointEnd(Document doc, CapCtx t, int j, ParamSet p, ConnectionRecord rec)
        {
            t = t.AlongLine(); var s = t.S[j]; double tj = p.D("tj");
            if (s.Flat) { TrimEnd(doc, t, j, tj, rec); return; }
            TrimEnd(doc, t, j, tj / s.K - s.C.hb * Math.Abs(s.M) - 20, rec);
            if (!Place.CutByPlane(doc, s.C.Beam, t.Cx + s.Ah * U.Ft(tj) + t.Up * U.Ft(s.Z0), -s.Ah, t.Up, false))
                throw new OokException("Revit could not cut the end of the sloped beam plumb.");
        }

        protected override void JointBuild(Document doc, CapCtx t, ParamSet p, ConnectionRecord rec, bool site, List<string> notes)
        {
            t = t.AlongLine();
            double tj = p.D("tj"), b = p.D("bj"), g = p.D("gj"), web = Web(t), lo = Lo(t, tj), h = Hi(t, tj) - lo; int d = BeamColumnAnalysis.BoltD(p), k = p.I("kj"); Element first = null;
            foreach (var s in t.S)
            {
                var c = s.C;
                var f = new LocalFrame { O = t.Cx + s.R * U.Ft(web - b / 2) + t.Up * U.Ft(lo), U = s.R, V = t.Up, N = s.Ah };
                var pl = Place.Plate(doc, null, f, b, h, tj, f.P(b / 2, h / 2, 0)).As(PartRole.End); rec.Parts.Add(pl.Id); doc.Regenerate(); first = first ?? pl;
                if (!p.B("welds")) continue;
                double zb = s.Z0 + s.M * tj - lo, y0 = zb + c.tfBot / s.K, y1 = zb + (c.hb - c.tfTop) / s.K, q = Math.Max(c.r, k + 1) + k * Math.Abs(s.M), uc = b / 2 + s.WebR - web;
                CapParts.Weld(doc, pl, f.P(uc - c.tw / 2, y0 + q, tj), f.V, f.N, -f.U, y1 - y0 - 2 * q, k, site, rec, notes);
                CapParts.Weld(doc, pl, f.P(uc + c.tw / 2, y0 + q, tj), f.V, f.N, f.U, y1 - y0 - 2 * q, k, site, rec, notes);
                // flanges from inside: the cap plate and the purlins keep the outside free; a flange that turns toward the weld lifts it by kf·tanθ
                double a0 = Math.Max(1, b / 2 + s.FlLo - web), a1 = Math.Min(b - 1, b / 2 + s.FlHi - web), side = Math.Max(c.r, k + 1);
                foreach (var top in new[] { false, true })
                    foreach (var (u0, u1) in new[] { (a0, uc - c.tw / 2 - side), (uc + c.tw / 2 + side, a1) })
                    {
                        if (u1 - u0 < 10) continue;
                        XYZ On(double u)
                        {
                            double more = (BuiltUp.BeamT(c, top, u - uc) - (top ? c.tfTop : c.tfBot)) / s.K;   // tapered flanges
                            return f.P(u, top ? y1 - k * Math.Max(0, -s.M) - more : y0 + k * Math.Max(0, s.M) + more, tj);
                        }
                        var (dir, sd, run) = BuiltUp.Along(On(u0), On(u1), top ? -f.V : f.V);
                        CapParts.Weld(doc, pl, On(u0), dir, f.N, sd, run, k, site, rec, notes);
                    }
            }
            var s1 = t.S[0]; double grip = 2 * tj, len = BeamColumnAnalysis.BoltLength(t.C, d, grip);
            foreach (var y in JointRows(t, p))
                foreach (int q in new[] { -1, 1 })
                    rec.Parts.Add(Place.Bolt(doc, first, t.Cx + s1.Ah * U.Ft(tj) + s1.R * U.Ft(web + q * g / 2) + t.Up * U.Ft(lo + y), s1.Ah, t.Up, d, grip, len).Id);
        }
    }
}
