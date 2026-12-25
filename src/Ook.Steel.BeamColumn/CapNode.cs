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
    /// <summary>Beams lying on a column top (T1–T5): members, the second beam, restoring and test members, the same for all of them.
    /// The beam stays where it is; the column top is shortened (or lengthened, at most 250 mm) to the underside of the cap plate.</summary>
    public abstract class CapNode : IConnectionType, IDimViews, IMemberViews, IAllMembers, ISelfTestSetup
    {
        public abstract string Kind { get; }
        public abstract string Title { get; }
        public abstract string Description { get; }
        protected abstract Sketch Draw(MemberKind col);
        protected abstract IList<(string, Sketch)> Dims(MemberKind col);
        /// <summary>Two beams meet on the column.</summary>
        protected virtual bool Two => false;
        /// <summary>Beam that goes on past the column / beam that ends on it: which of them fit (one-beam subtypes).</summary>
        protected virtual bool Through => true;
        protected virtual bool End => true;
        protected virtual bool TubeOk => true;
        protected virtual double MaxSlope => 45;

        // ---- pictures follow the column ----
        static MemberKind KindOf(object ctx) => !(ctx is CapCtx t) ? MemberKind.ColumnI : t.C.Round ? MemberKind.ColumnRoundTube : t.C.Box ? MemberKind.ColumnSquareTube : MemberKind.ColumnI;
        public Sketch Preview => Draw(MemberKind.ColumnI);
        /// <summary>T1–T3: also channel beams, and beams across the web of an I column.</summary>
        public virtual bool ChannelBeams => false;
        public Sketch PreviewFor(object ctx) => Draw(KindOf(ctx));
        public IList<(string name, Sketch sketch)> DimViews => Dims(MemberKind.ColumnI);
        public IList<(string name, Sketch sketch)> DimViewsFor(object ctx) => Dims(KindOf(ctx));

        public IList<(string, BuiltInCategory)> MemberPrompts => new List<(string, BuiltInCategory)>
        { ("Select the column", BuiltInCategory.OST_StructuralColumns), ("Select the beam", BuiltInCategory.OST_StructuralFraming) };
        public IEnumerable<Element> AllMembers(object ctx) { var t = (CapCtx)ctx; return new[] { t.C.Column, t.C.Beam, t.Beam2 }.Where(e => e != null); }

        public object Analyze(Document doc, IList<Element> m)
        {
            if (m.Count < 2) throw new OokException("Select the column and a beam.");
            var c = CapParts.ReadOver(doc, m[0], m[1], ChannelBeams, ChannelBeams);
            if (ColumnTop.Fixed(m[0]) is string why) throw new OokException(why);
            if (c.End < 0 && (Two || !Through)) throw new OokException("The beam goes on past the column: use T1 or T5.");
            if (c.End >= 0 && !Two && !End) throw new OokException("The beam ends on the column: use T2, T3 or T4.");
            var t = CapCtx.Of(c);
            if (t.Tube && !TubeOk) throw new OokException("Tube column: the ribs under the cap plate need a column web (I or H column).");
            t.S.Add(t.Plane(c, c.yBot));
            var b2 = m.Count > 2 ? m[2] : c.End < 0 ? null : CapParts.Opposite(doc, t, ChannelBeams, ChannelBeams);
            if (!Two)
            {
                if (b2 != null) throw new OokException("Two beams end on this column: use T3 or T4.");
            }
            else
            {
                if (b2 == null) throw new OokException("Only one beam ends on this column: use T2 or T5.");
                if (m.Count == 2 && Pairs.Connected(doc).Contains(Pairs.Key(m[0].Id, b2.Id))) throw new OokException("The opposite beam " + Ids.Value(b2.Id) + " already has a connection: delete it first.");
                if (m.Count == 2 && Flow.Mass && Ids.Value(b2.Id) < Ids.Value(m[1].Id)) throw new OokException("Built together with beam " + Ids.Value(b2.Id) + " (one connection for both beams).");
                var c2 = CapParts.ReadOver(doc, m[0], b2, ChannelBeams, ChannelBeams);
                if (c2.End < 0 || c2.Oh.DotProduct(c.Oh) > -0.99) throw new OokException("The second beam does not end on the column from the opposite side.");
                t.S.Add(t.Plane(c2, c2.yBot)); t.Beam2 = b2;
                double dz = Math.Abs(t.S[0].Z0 - t.S[1].Z0);
                if (dz > 10) throw new OokException($"The undersides of the two beams are {U.F(dz)} mm apart on the column axis (≤ 10): one cap plate cannot carry both.");
            }
            foreach (var s in t.S)
                if (Math.Abs(s.SlopeDeg) > MaxSlope + 0.01) throw new FixableException(MaxSlope < 0.6 ? $"Sloped beam ({U.F(Math.Abs(s.SlopeDeg))}°): only horizontal beams." : $"Beam slope {U.F(Math.Abs(s.SlopeDeg))}° > {U.F(MaxSlope)}°.", "slope", MaxSlope);
            return t;
        }

        public abstract ParamSet Defaults(Document doc, object ctx);
        public abstract List<FieldDef> Fields(Document doc, object ctx);
        public abstract List<Check> Evaluate(object ctx, ParamSet p);
        public abstract Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec);
        public void Prepare(Document doc, ParamSet p) => CapParts.Prepare(doc, p);

        // ---- shared by the subtypes ----
        protected static string MembersInfo(CapCtx t)
        {
            string B(CapSide s) => $"{BeamColumnAnalysis.TypeName(s.C.Beam)}: h={U.F(s.C.hb)}, b={U.F(s.FlHi - s.FlLo)}, tf={U.F(s.C.tfBot)}, tw={U.F(s.C.tw)}" + (s.Flat ? "" : $", {U.F(s.SlopeDeg)}°");
            return BeamColumnAnalysis.Members(t.C) + "\n" + string.Join("\n", t.S.Select(B));
        }
        protected static bool OnePlate(CapCtx t) => t.S.Count == 1 || t.Straight;
        protected static double MinEdge(CapSide s, double g) => Math.Min(s.FlHi - s.WebR - g / 2, s.WebR - g / 2 - s.FlLo);

        /// <summary>Puts the end of the beam at uE (along the beam from the column axis, measured on its underside).</summary>
        protected static void TrimEnd(Document doc, CapCtx t, int j, double uE, ConnectionRecord rec)
        {
            var s = t.S[j]; double ext = s.EndA - uE;
            if (ext > 5) Flow.Warnings.Add($"Beam {Ids.Value(s.C.Beam.Id)} lengthened along its axis over the column: {U.F(ext)} mm");
            if (j == 0) { BeamColumnAnalysis.MoveBeamEnd(doc, s.C, U.Ft(ext), rec); return; }
            var r2 = new ConnectionRecord { Id = rec.Id, Kind = rec.Kind, Members = new List<ElementId> { t.C.Column.Id, t.Beam2.Id } };
            foreach (var kv in rec.State.Where(kv => kv.Key.StartsWith("b2.", StringComparison.Ordinal))) r2.State[kv.Key.Substring(3)] = kv.Value;
            BeamColumnAnalysis.MoveBeamEnd(doc, s.C, U.Ft(ext), r2);
            foreach (var kv in r2.State) rec.State["b2." + kv.Key] = kv.Value;
            if (!rec.Members.Contains(t.Beam2.Id)) rec.Members.Add(t.Beam2.Id);
        }

        public void Restore(Document doc, ConnectionRecord rec)
        {
            BeamColumnAnalysis.RestoreBeam(doc, rec);
            if (rec.Members.Count > 2)
            {
                var r2 = new ConnectionRecord { Id = rec.Id, Kind = rec.Kind, Members = new List<ElementId> { rec.Members[0], rec.Members[2] } };
                foreach (var kv in rec.State.Where(kv => kv.Key.StartsWith("b2.", StringComparison.Ordinal))) r2.State[kv.Key.Substring(3)] = kv.Value;
                BeamColumnAnalysis.RestoreBeam(doc, r2);
            }
            ColumnTop.Restore(doc, rec);
        }

        // ---- self test: a copy of the column with new beams on it; flat, rising and falling ----
        public IList<Element> TestMembers(Document doc, IList<Element> m)
        {
            double[] slopes = MaxSlope < 1 ? new[] { 0.0 } : new[] { 0.0, 12, -20 };
            return CapTest.Make(doc, m, Kind, slopes, TubeOk, !Two && Through && !End, Two, false, 0, ChannelBeams, ChannelBeams);
        }
    }

    /// <summary>T1, T2, T3 (pinned) and T5 (rigid): beam bottom flange bolted to a cap plate, web stiffeners over the column flanges or tube
    /// walls. The plate and the column top follow the slope; two beams of different slope lie on two plates that meet on the column axis.</summary>
    public abstract class CapBolted : CapNode
    {
        protected virtual bool Rigid => false;
        public override bool ChannelBeams => !Rigid;

        // ---- T7: the two beams are joined by end plates over the column axis (CapRidge) ----
        /// <summary>Thickness of the plumb end plate on each beam, 0: plain beam ends with a gap.</summary>
        protected virtual double EndPlateT(ParamSet p) => 0;
        protected virtual double EndPlateWeld(ParamSet p) => 0;
        protected virtual void JointDefaults(CapCtx t, ParamSet p) { }
        protected virtual void JointRowDefaults(CapCtx t, ParamSet p) { }
        protected virtual void JointFields(CapCtx t, List<FieldDef> L) { }
        protected virtual void JointChecks(CapCtx t, ParamSet p, List<Check> L) { }
        protected virtual void JointEnd(Document doc, CapCtx t, int j, ParamSet p, ConnectionRecord rec) { }
        protected virtual void JointBuild(Document doc, CapCtx t, ParamSet p, ConnectionRecord rec, bool site, List<string> notes) { }
        /// <summary>Bolt row to the cap plate nearest to the column axis.</summary>
        protected double Inner(CapCtx t, ParamSet p) => t.InLine ? t.S.Min(s => s.Us(Rows(t, p).Min(), p.D("tc"))) : Rows(t, p).Min();   // in one line: along the beam

        /// <summary>Bolts across the beam: both sides of the web, or one line in the flange of a channel (g: from its back).</summary>
        static IEnumerable<double> Lines(CapSide s, double g)
        {
            var c = s.C; if (!c.Channel) return new[] { s.WebR - g / 2, s.WebR + g / 2 };
            double open = c.Open * Math.Sign(c.Right.DotProduct(s.R)); return new[] { s.WebR + open * (g - c.tw / 2) };
        }
        /// <summary>Flange thickness under the bolt (channel with tapered flanges: at the thickest point of the head).</summary>
        static double Flange(CapSide s, double g, double nut) => s.C.Channel ? s.C.TfAt(false, s.C.FromBack(g - nut)) : BuiltUp.BeamT(s.C, false, g / 2, 2 * nut);
        /// <summary>Bolt length for taper washers.</summary>
        static double Wash(CapSide s) => s.C.Channel && s.C.Taper > 0.01 ? BuiltUp.Wash : BuiltUp.BeamWash(s.C);

        /// <summary>The cap plate as a beam at the column web sees it (K5): over 100 mm on both sides of the column axis.</summary>
        internal static ColumnPlate PlateOf(CapCtx t, ParamSet p)
        {
            double tc = p.D("tc"), hi = t.S.Max(s => s.Z0 + 100 * Math.Max(0, OnePlate(t) ? Math.Abs(s.M) : s.M)), lo = t.S.Min(s => s.Z0 - tc / s.K - 100 * Math.Max(0, OnePlate(t) ? Math.Abs(s.M) : -s.M));
            return new ColumnPlate { Z = (hi + lo) / 2, T = hi - lo, Leg = p.B("welds") ? p.D("kf") : 0, Cap = true };
        }

        /// <summary>Bolt rows: distances from the column axis on one side.</summary>
        List<double> Rows(CapCtx t, ParamSet p)
        {
            double hd = t.CD / 2, o = hd + p.D("ao"), i = t.Cross ? t.Tw / 2 + p.D("ai") : hd - t.Tf - p.D("ai");
            return !Rigid ? new List<double> { t.Tube ? o : i } : t.Tube ? new List<double> { o, o + p.D("p1") } : new List<double> { i, o };
        }
        /// <summary>Two rising beams lean toward each other: their ends are cut plumb, so that the bolts stay near the axis. Beams in one sloped line
        /// end square instead, with an even gap (Pavel 2026-12-25).</summary>
        static bool PlumbEnd(CapCtx t, CapSide s) => s.M > 0.0175 && !t.InLine;
        static double GapEnd(CapCtx t, CapSide s, double gap) => t.InLine ? gap / 2 : (gap / 2 + (PlumbEnd(t, s) ? 0 : Math.Max(0, s.C.hb * s.M * s.K))) / s.K;
        /// <summary>Beam end on the underside, along the beam from the column axis; NaN: the beam goes on.</summary>
        /// <summary>A stiffener stands square to the beam: over a rising beam its top leans toward the column axis, past a beam end that is cut plumb
        /// (T7 on a tube, T3 across the web at 12°: the stiffeners of the two beams ran through each other, 2026-12-24). Along the beam, mm.</summary>
        double Lean(CapCtx t, CapSide s, ParamSet p) => !t.InLine && (PlumbEnd(t, s) || EndPlateT(p) > 0) ? Math.Max(0, s.C.hb * s.M) : 0;
        /// <summary>From the end of the beam (or the weld of its end plate) to the stiffener, mm.</summary>
        double StiffRoom(CapCtx t, CapSide s, ParamSet p) => s.Us(StiffAt(t, p), p.D("tc")) - p.D("ts") / 2 - Lean(t, s, p) - EndU(t, s, p) - EndPlateWeld(p);
        bool NoStiffRoom(CapCtx t, ParamSet p)
        {
            if (!Two || t.Cross) return false;
            var q = new ParamSet(p); q.Set("sx", RibPlan.Most); return t.S.Any(s => StiffRoom(t, s, q) < (p.B("welds") ? p.D("kfs") : 0));
        }
        double EndU(CapCtx t, CapSide s, ParamSet p) => double.IsNaN(s.EndS) ? double.NaN : EndPlateT(p) > 0 ? EndPlateT(p) / (t.InLine ? 1 : s.K) : Two ? GapEnd(t, s, p.D("gap")) : -(t.CD / 2 + p.D("be")) / s.K;

        /// <summary>Room needed beside a wall: nut under the plate (it leans with the plate), bolt head over the flange beside a stiffener.</summary>
        double Clear(CapCtx t, ParamSet p, double nut, double tall)
        {
            double lean = t.S.Max(s => Math.Abs(s.M)) * tall, kf = p.B("welds") ? p.D("kf") : 0, ks = p.B("welds") ? p.D("kfs") : 0;
            return Math.Max(kf + nut + 2 + lean, p.B("stiff") ? (t.Cross && Two ? StiffAt(t, p) + (p.D("ts") - t.Tw) / 2 : Math.Max(0, (p.D("ts") - (t.Cross ? t.Tw : t.Tf)) / 2 + p.D("sx"))) + ks + nut + 2 : 0);
        }

        /// <summary>Sloped plate: distance of the bolts from the column wall for the socket over the nut, which leans with the plate; 0 when level.</summary>
        static double Socket(CapCtx t, int d, (double e, double m, double h) dm) { double lean = t.S.Max(s => Math.Abs(s.M)); return lean < 0.01 ? 0 : Erection.SocketRoom(d, dm, lean); }

        public override ParamSet Defaults(Document doc, object ctx)
        {
            var t = (CapCtx)ctx; var c = t.C; var p = new ParamSet();
            bool ch = c.Channel; double bf = ch ? t.S.Min(s => s.FlHi - s.FlLo) : t.S.Min(s => 2 * Math.Min(s.FlHi - s.WebR, s.WebR - s.FlLo)), tw = t.S.Max(s => s.C.tw), r = t.S.Max(s => s.C.r), off = t.S.Max(s => Math.Abs(s.WebR));
            p.Set("welds", true); p.Set("stiff", true); p.Set("gap", 10);
            var sizes = new[] { 24, 20, 16, 12 }.Where(x => c.BoltSizes.Count == 0 || c.BoltSizes.Contains(x)).DefaultIfEmpty(16).ToList();
            int want = Rigid ? Math.Max(20, BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes)) : BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes), d = sizes.Last();
            double gMin = 0, tc = 20, kf = 6;
            foreach (int x in sizes.Where(x => x <= want))
            {
                double e = BeamColumnAnalysis.Dims(c, x).e / 2;
                tc = CapParts.Thick(Rigid ? Math.Max(25, 1.25 * x) : 20); kf = Detailing.DefaultLeg(tc, Math.Min(t.Tf, t.WebT));
                if (ch)
                {
                    gMin = tw + c.RootR + e + 1; d = x; if (gMin + 1.2 * Detailing.D0(x) <= bf) break; else continue;
                }
                gMin = 2 * Math.Max(tw / 2 + r + e + 1, t.Tube || t.Cross ? 0 : off + t.Tw / 2 + kf + e + 2);
                gMin = Math.Max(gMin, 2.4 * Detailing.D0(x)); d = x;
                if (gMin + 2 * 1.2 * Detailing.D0(x) <= bf) break;
            }
            double d0 = Detailing.D0(d); var dm = BeamColumnAnalysis.Dims(c, d);
            p["bolt"] = "M" + d; p["tc"] = U.F(tc); p.Set("kf", kf);
            double ts = CapParts.Thick(Math.Max(tw, Math.Min(t.Tf, 20))); p["ts"] = U.F(ts);
            p.Set("kfs", Detailing.DefaultLeg(ts, t.S.Min(s => s.C.tw)));
            p.Set("g", ch ? Math.Min(Math.Max(U.Ceil5(gMin), U.Ceil5(0.55 * bf)), Math.Max(U.Ceil5(gMin), Math.Floor(bf - 1.2 * d0))) : Math.Max(U.Ceil5(gMin), Math.Min(U.Ceil5(0.55 * bf), Math.Floor((bf - 2 * 1.5 * d0) / 5) * 5)));
            // beam across the web: the socket goes over the nuts beside the column flanges
            if (t.Cross && !ch) p.Set("g", Math.Min(p.D("g"), Math.Max(U.Ceil5(gMin), Math.Floor(2 * (t.CW / 2 - t.Tf - off - Erection.WrenchRadius(dm.e * Math.Sqrt(3) / 2) - 1) / 5) * 5)));
            JointDefaults(t, p); double tj = EndPlateT(p), near = tj > 0 ? tj + EndPlateWeld(p) + dm.e / 2 + 2 + (t.InLine ? tc * Math.Abs(t.S[0].M) : 0) : 0;   // the bolts to the cap plate start beside the end plates
            // two deep, steep beams on a narrow column: the stiffeners step out from the column walls until they clear the beam ends (Pavel 2026-12-25)
            p.Set("sx", 0); if (Two && !t.Cross) for (int x = 5; x <= RibPlan.Most && t.S.Any(s => StiffRoom(t, s, p) < p.D("kfs")); x += 5) p.Set("sx", x);
            double a = U.Ceil5(Math.Max(Clear(t, p, dm.e / 2, dm.m + dm.h + 8), Socket(t, d, dm))), edge = U.Ceil5(1.5 * d0), ox = Math.Max(15, kf + 5);
            p.Set("ai", Rigid ? a : U.Ceil5(Math.Max(a, Math.Min(0.3 * t.CD, t.CD / 2 - t.Tf - (tj > 0 ? near + 5 : Two ? 10 + edge : 1.6 * d0))))); p.Set("ao", a); p.Set("p1", U.Ceil5(2.5 * d0));
            if (!Rigid && !t.Tube && !t.Cross) { double most = Math.Floor((t.CD / 2 - t.Tf - (tj > 0 ? near : Two ? 5 + 1.2 * d0 : 1.1 * d0)) / 5) * 5; if (p.D("ai") > most && most >= a) p.Set("ai", most); }
            if (t.Cross)
            {
                // rows between the column web and the flange tips; two beam ends also need room to their gap
                double edge0 = tj > 0 ? U.Ceil5(near - t.Tw / 2) : Two ? 5 + U.Ceil5(1.5 * d0) - t.Tw / 2 : 0, most = Math.Floor((t.CD / 2 - t.Tw / 2) / 5) * 5;
                p.Set("ai", Math.Max(Math.Max(a, edge0), Math.Min(U.Ceil5(0.25 * t.CD), most)));
                ox = Math.Max(ox, U.Ceil5(t.Tw / 2 + p.D("ai") + 1.5 * d0 - t.CD / 2));
            }
            if (Rigid || t.Tube) ox = a + (Rigid && t.Tube ? p.D("p1") : 0) + edge;
            double be = Rigid || t.Tube ? ox : U.Ceil5(p.D("kfs") + 2 + Math.Max(0, (ts - t.Tf) / 2));
            p.Set("be", be); p.Set("gap", 10);
            p.Set("ox", Math.Max(ox, be + (Rigid || t.Tube ? 0 : 5)));
            p.Set("oy", Math.Max(Math.Max(15, kf + 5), U.Ceil5(t.S.SelectMany(s => Lines(s, p.D("g"))).Max(Math.Abs) + 1.5 * d0 - t.CW / 2)));
            p.Set("gus", Rigid && t.Tube); p["tg"] = U.F(CapParts.Thick(Math.Max(10, tw))); p.Set("hg", Math.Round(1.2 * p.D("ox") / 10) * 10);
            p["weldType"] = "Shop"; JointRowDefaults(t, p);
            // no room for stiffeners even beside the column walls: the checks name the reason
            if (Two && !t.Cross && t.S.Any(s => StiffRoom(t, s, p) < p.D("kfs"))) { p.Set("stiff", false); p.Set("sx", 0); }
            Evaluate(ctx, p);
            return p;
        }

        public override List<FieldDef> Fields(Document doc, object ctx)
        {
            var t = (CapCtx)ctx; var th = CapParts.ThicknessOptions; bool tube = t.Tube;
            var L = new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Cap plate", "tc", "Cap plate thickness", FieldKind.Choice) { Options = th, Sym = "tc" },
                new FieldDef("Cap plate", "ox", "Beyond the column, along the beam") { Sym = "c1" },
                new FieldDef("Cap plate", "oy", "Beyond the column, across") { Sym = "c2" },
                new FieldDef("Cap plate", "info_cap", "Cap plate", FieldKind.Info),
                new FieldDef("Bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = BeamColumnAnalysis.SizeOptions(t.C), Sym = "d" },
                new FieldDef("Bolts", "g", t.C.Channel ? "Bolt line from the channel back" : "Gauge") { Sym = "p2" },
                Rigid || !tube ? tube ? null : new FieldDef("Bolts", "ai", t.Cross ? "Bolts to the column web" : "Inner bolts to the column flange") { Sym = "a1" } : null,
                Rigid || tube ? new FieldDef("Bolts", "ao", tube ? "Bolts to the tube wall" : "Outer bolts to the column flange") { Sym = "a2" } : null,
                Rigid && tube ? new FieldDef("Bolts", "p1", "Pitch of the bolt rows") { Sym = "p1" } : null,
                new FieldDef("Bolts", "info_boltL", "Bolt length", FieldKind.Info),
                Two ? new FieldDef("Beam", "gap", "Gap between the beam ends") { Sym = "g" } : !double.IsNaN(t.S[0].EndS) ? new FieldDef("Beam", "be", "Beam end beyond the column") { Sym = "u" } : null,
                new FieldDef("Beam", "stiff", t.Cross ? "Web stiffeners over the column web" : "Web stiffeners over the column flanges / walls", FieldKind.Bool),
                new FieldDef("Beam", "ts", "Stiffener thickness", FieldKind.Choice) { Options = th, Sym = "ts" },
                Two && !t.Cross ? new FieldDef("Beam", "sx", "Stiffeners outside the column walls by") { Needs = new[] { "stiff" } } : null,
                Rigid && tube ? new FieldDef("Gussets", "gus", "Gussets under the cap plate", FieldKind.Bool) : null,
                Rigid && tube ? new FieldDef("Gussets", "tg", "Gusset thickness", FieldKind.Choice) { Options = th, Sym = "tg" } : null,
                Rigid && tube ? new FieldDef("Gussets", "hg", "Gusset length") { Sym = "hg" } : null,
                new FieldDef("Column", "info_col", "Column length", FieldKind.Info),
                new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool),
                new FieldDef("Welds", "kf", "Weld leg, column to cap plate") { Sym = "kf1" },
                new FieldDef("Welds", "kfs", Rigid && tube ? "Weld leg, stiffeners and gussets" : "Weld leg, stiffeners") { Sym = "kf2", Needs = Rigid && tube ? null : new[] { "stiff" } },
                new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } },
            };
            L.RemoveAll(f => f == null);
            if (Two) { JointFields(t, L); if (L.Any(f => f.Key == "tj")) L.RemoveAll(f => f.Key == "gap"); }
            return L;
        }

        public override List<Check> Evaluate(object ctx, ParamSet p)
        {
            var t = (CapCtx)ctx; var L = new List<Check>(); var c = t.C;
            int d = BeamColumnAnalysis.BoltD(p); double d0 = Detailing.D0(d); var dm = BeamColumnAnalysis.Dims(c, d); double nut = dm.e / 2;
            double tc = p.D("tc"), ox = p.D("ox"), oy = p.D("oy"), g = p.D("g"), ts = p.D("ts"), kf = p.D("kf"), kfs = p.D("kfs"), hd = t.CD / 2;
            bool welds = p.B("welds"), stiff = p.B("stiff"), one = OnePlate(t); var rows = Rows(t, p);
            p.Set("sloped", t.S.Any(s => !s.Flat));
            double grip = tc + t.S.Max(s => Flange(s, g, nut)), taper = t.S.Max(Wash), boltL = BeamColumnAnalysis.BoltLength(c, d, grip + taper);
            p["info_members"] = MembersInfo(t); p["info_boltL"] = U.F(boltL);
            double len = one ? 2 * (hd + ox) / t.S[0].K : 0;
            p["info_cap"] = one ? $"{U.F(tc)} × {U.F(len)} × {U.F(t.CW + 2 * oy)}" : string.Join("; ", t.S.Select(s => $"{U.F(tc)} × {U.F(s.Us(hd + ox, tc) - Math.Max(0, -tc * s.M))} × {U.F(t.CW + 2 * oy)}"));
            var (lo, hi) = CapParts.Undersides(t, one ? t.S.Take(1).ToList() : t.S, tc);
            double change = hi - t.Top; p["info_col"] = $"{(change > 0 ? "+" : "")}{U.F(Math.Round(change, 1))} mm";

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            CapParts.Slope(L, t.S.Max(s => Math.Abs(s.SlopeDeg)));
            CapParts.ColumnLength(L, t.C, change);
            foreach (var s in t.S.Where(s => !double.IsNaN(s.EndS)))
            {
                double ext = Math.Min(s.EndA, s.EndA - EndU(t, s, p));   // a beam drawn to the column axis may always run on over the plate
                L.Add(Check.Rule(ext <= Pairs.ReachMm + 1e-6, Severity.Error, $"Beam lengthened by {U.F(Math.Max(0, ext))} ≤ {U.F(Pairs.ReachMm)}"));
            }
            // cap plate
            L.Add(Check.Rule(tc >= (Rigid ? d : 20) - 1e-6, Severity.Warning, Rigid ? $"Cap plate t = {U.F(tc)} ≥ d = {U.F(d)} (it bends in a rigid joint: check it by calculation)" : $"Cap plate t = {U.F(tc)} ≥ 20 (usual 20–30)"));
            double kfl = welds ? kf : 0;
            L.Add(Check.Rule(Math.Min(ox, oy) >= kfl + 3 - 1e-6, Severity.Error, $"Cap plate beyond the column {U.F(Math.Min(ox, oy))} ≥ weld leg + 3 = {U.F(kfl + 3)}"));
            // bolts across
            double off = t.S.Max(s => Math.Abs(s.WebR)), tmin = Math.Min(tc, t.S.Min(s => s.C.tfBot));
            if (off > 2) L.Add(new Check(Severity.Warning, $"Beam web {U.F(off)} mm off the column axis: the load is eccentric"));
            if (t.S.FirstOrDefault(s => s.C.FlTaper > 0) is CapSide sloping) BuiltUp.BeamNote(L, sloping.C);
            if (!c.Channel) Detailing.Pitch(L, "Gauge p2", g, d, true, tmin);
            else
            {
                if (taper > 0) L.Add(new Check(Severity.Warning, $"Tapered channel flange ({U.F(100 * c.Taper)} %): put square taper washers (DIN 434) under the bolt heads inside the channel; they are not modelled"));
                BeamColumnAnalysis.ChannelNote(L, c);
            }
            Detailing.EdgeMin(L, "Beam flange edge distance", t.S.Min(s => s.C.Channel ? s.FlHi - s.FlLo - g : MinEdge(s, g)), d, Detailing.Rolled);
            Detailing.EdgeMin(L, "Cap plate side edge", t.CW / 2 + oy - t.S.SelectMany(s => Lines(s, g)).Max(Math.Abs), d);
            foreach (var s in t.S) Detailing.ClearOfRoot(L, "Beam web", s.C.Channel ? g - s.C.tw - s.C.RootR : g / 2 - s.C.tw / 2 - s.C.r, d, nut);
            if (t.Cross)
            {
                double free = t.CW / 2 - t.Tf - kfl - t.S.SelectMany(s => Lines(s, g)).Max(Math.Abs);
                L.Add(Check.Rule(free >= nut - 1e-6, Severity.Error, $"Nuts under the cap plate clear the column flanges{(welds ? " and their welds" : "")}: {U.F(free)} ≥ {U.F(nut)}"));
            }
            else if (!t.Tube)
            {
                double free = t.S.SelectMany(s => Lines(s, g)).Min(Math.Abs) - t.Tw / 2 - kfl;
                L.Add(Check.Rule(free >= nut - 1e-6, Severity.Error, $"Nuts under the cap plate clear the column web{(welds ? " weld" : "")}: {U.F(free)} ≥ {U.F(nut)}"));
            }
            // bolts along
            double need = Clear(t, p, nut, dm.m + dm.h + 8) - 2;
            if (!t.Tube) L.Add(Check.Rule(p.D("ai") >= need - 1e-6, Severity.Error, t.Cross ? $"Bolts clear the column web, its weld and the stiffener: {U.F(p.D("ai"))} ≥ {U.F(need)}" : $"Inner bolts clear the column flange, its weld and the stiffener: {U.F(p.D("ai"))} ≥ {U.F(need)}"));
            if (t.Tube || Rigid) L.Add(Check.Rule(p.D("ao") >= need - 1e-6, Severity.Error, $"Outer bolts clear the column, its weld and the stiffener: {U.F(p.D("ao"))} ≥ {U.F(need)}"));
            double socket = Socket(t, d, dm) - 1, nearest = !t.Tube ? Rigid ? Math.Min(p.D("ai"), p.D("ao")) : p.D("ai") : p.D("ao");
            if (socket > 0) L.Add(Check.Rule(nearest >= socket - 1e-6, Severity.Warning, $"Room for the socket wrench beside the column: {U.F(nearest)} ≥ {U.F(socket)}"));
            if (Rigid && t.Tube) Detailing.Pitch(L, "Row pitch p1", p.D("p1"), d, false, tmin);
            if (!t.Tube && !Two) L.Add(Check.Rule(2 * rows[0] >= 2.2 * d0 - 1e-6, Severity.Error, $"Inner bolt rows {U.F(2 * rows[0])} apart ≥ 2.2·d0 = {U.F(2.2 * d0)}").NormIf(2 * rows[0] >= 2 * d));
            if (t.Tube || t.Cross || Rigid) Detailing.EdgeMin(L, "Cap plate end distance", hd + ox - rows.Max(), d);
            foreach (var s in t.S.Where(s => !double.IsNaN(s.EndS)))
                Detailing.EdgeMin(L, "Bolts to the beam end", Two ? s.Us(rows.Min(), tc) - EndU(t, s, p) : -(hd + p.D("be")) / s.K * -1 + s.Us(-rows.Max(), tc), d);
            if (EndPlateT(p) > 0) JointChecks(t, p, L);
            else if (Two)
            {
                L.Add(Check.Rule(p.D("gap") >= 5 - 1e-6, Severity.Warning, $"Gap between the beam ends {U.F(p.D("gap"))} ≥ 5"));
                double dz = Math.Abs(t.S[0].Z0 - t.S[1].Z0);
                if (dz > 1) L.Add(new Check(Severity.Warning, $"Beam undersides {U.F(dz)} mm apart on the column axis: pack the lower one"));
                if (t.S.Any(s => PlumbEnd(t, s))) L.Add(new Check(Severity.Info, "Ends of the rising beams are cut plumb"));
                if (!one) L.Add(new Check(Severity.Info, "Two cap plates meet on the column axis: join them with a butt weld (not modelled)"));
            }
            else if (!double.IsNaN(t.S[0].EndS)) L.Add(Check.Rule(p.D("be") <= ox + 1e-6, Severity.Warning, $"Beam end beyond the column {U.F(p.D("be"))} ≤ cap plate {U.F(ox)}"));
            // stiffeners
            double wmin = t.S.Min(s => s.C.Channel ? Math.Max(CapParts.StiffenerWidth(s, 1), CapParts.StiffenerWidth(s, -1)) : Math.Min(CapParts.StiffenerWidth(s, 1), CapParts.StiffenerWidth(s, -1)));
            if (stiff)
            {
                L.Add(Check.Rule(ts >= t.S.Max(s => s.C.tw) - 1e-6, Severity.Warning, $"Stiffener t = {U.F(ts)} ≥ beam web tw = {U.F(t.S.Max(s => s.C.tw))}"));
                L.Add(Check.Rule(wmin <= 14 * ts + 1e-6, Severity.Warning, $"Stiffener width {U.F(wmin)} ≤ 14·t = {U.F(14 * ts)} (local buckling)"));
                if (!Two && !t.Cross && !double.IsNaN(t.S[0].EndS))
                    L.Add(Check.Rule(p.D("be") + t.Tf / 2 - ts / 2 >= (welds ? kfs : 0) - 1e-6, Severity.Error, $"Beam end beyond the column {U.F(p.D("be"))} leaves room for the stiffener{(welds ? " weld" : "")}"));
                if (!t.Cross && p.D("sx") > 0) L.Add(Check.Rule(p.D("sx") <= RibPlan.Most, Severity.Warning, $"Stiffeners {U.F(p.D("sx"))} ≤ {U.F(RibPlan.Most)} outside the column walls, clear of the beam ends: check the eccentricity by calculation"));
                if (Two) foreach (var s in t.S)
                    { double room = StiffRoom(t, s, p); L.Add(Check.Rule(room >= (welds ? kfs : 0) - 1e-6, Severity.Error, $"Stiffener clear of the beam end: {U.F(room)} ≥ {U.F(welds ? kfs : 0)}")); }
                if (welds) Detailing.FilletWeld(L, "Stiffener weld", kfs, ts, t.S.Min(s => s.C.tw), wmin - Math.Max(t.S.Max(s => RibCorner.Leg(s.C.Channel ? s.C.RootR : s.C.r, wmin)), kfs + 1));
            }
            else if (NoStiffRoom(t, p)) L.Add(new Check(Severity.Warning, "No room for web stiffeners over the column: the steep beam ends take it, also 50 mm outside the column walls. Take a wider column or a flatter beam, or check the beam web under the reaction by calculation (EN 1993-1-5 6)"));
            else L.Add(new Check(Severity.Warning, "No web stiffeners over the column: check the beam web under the reaction by calculation (EN 1993-1-5 6)"));
            if (Rigid && t.Tube)
            {
                if (p.B("gus"))
                {
                    double tg = p.D("tg"), free = g / 2 - tg / 2 - (welds ? kfs : 0);
                    L.Add(Check.Rule(free >= nut - 1e-6, Severity.Error, $"Nuts clear the gusset{(welds ? " weld" : "")}: {U.F(free)} ≥ {U.F(nut)}"));
                    L.Add(Check.Rule(p.D("hg") >= 0.8 * ox, Severity.Warning, $"Gusset length {U.F(p.D("hg"))} ≥ 0.8 of its width = {U.F(0.8 * ox)}"));
                    if (welds) Detailing.FilletWeld(L, "Gusset weld", kfs, tg, Math.Min(t.Tf, tc), Math.Min(p.D("hg"), ox) - 2 * kf);
                }
                else L.Add(new Check(Severity.Warning, "No gussets under the cap plate: the plate cantilevers beyond the tube, check it by calculation"));
            }
            if (Rigid) L.Add(new Check(Severity.Info, "Rigid joint: bolts in tension, cap plate bending and column flanges by calculation (EN 1993-1-8 6.2)"));
            if (welds) CapParts.ColumnWeld(L, t, kf, tc);
            BuiltUp.Note(L, c, true);
            return L;
        }

        public override Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var t = (CapCtx)ctx; Evaluate(ctx, p);
            int d = BeamColumnAnalysis.BoltD(p); int kf = p.I("kf"), kfs = p.I("kfs");
            double tc = p.D("tc"), g = p.D("g"), ts = p.D("ts"), hd = t.CD / 2, ox = p.D("ox"), hw = t.CW / 2 + p.D("oy");
            bool welds = p.B("welds"), site = p.S("weldType") == "Site", one = OnePlate(t), gus = Rigid && t.Tube && p.B("gus"); var notes = new List<string>();
            for (int j = 0; j < t.S.Count; j++) 
            {
                var s = t.S[j]; double u = EndU(t, s, p); if (double.IsNaN(u)) continue;
                if (EndPlateT(p) > 0) { JointEnd(doc, t, j, p, rec); continue; }
                TrimEnd(doc, t, j, u, rec);
                if (!Two || !PlumbEnd(t, s) || Place.CutByPlane(doc, s.C.Beam, t.Cx + s.Ah * U.Ft(p.D("gap") / 2) + t.Up * U.Ft(s.Z0), -s.Ah, t.Up, false)) continue;
                TrimEnd(doc, t, j, (p.D("gap") / 2 + s.C.hb * s.M * s.K) / s.K, rec);
                Flow.Warnings.Add($"Revit could not cut the end of beam {Ids.Value(s.C.Beam.Id)} plumb: it is cut square and stops shorter, check the bolts at its end.");
            }
            var plates = one ? t.S.Take(1).ToList() : t.S;
            CapParts.FitColumn(doc, t, plates, tc, rec);
            var caps = plates.Select(s => CapParts.Cap(doc, s, one ? s.Us(-hd - ox, tc) : Math.Max(0, -tc * s.M), s.Us(hd + ox, tc), -hw, hw, tc, rec)).ToList();
            var rows = Rows(t, p);
            for (int j = 0; j < t.S.Count; j++)
            {
                var s = t.S[j]; var cap = caps[one ? 0 : j]; double nut = BeamColumnAnalysis.Dims(s.C, d).e / 2, grip = tc + Flange(s, g, nut), bl = BeamColumnAnalysis.BoltLength(s.C, d, grip + Wash(s));
                foreach (int e in Two ? new[] { 1 } : new[] { -1, 1 })
                {
                    foreach (var x in rows)
                        foreach (var r in Lines(s, g))
                            rec.Parts.Add(Place.Bolt(doc, cap, s.P(s.Us(e * x, tc), r, -tc), -s.Vb, s.A, d, grip, bl).Id);
                    if (p.B("stiff") && (!t.Cross || Two || e > 0)) CapParts.WebStiffeners(doc, s, s.Us(e * StiffAt(t, p), tc), ts, welds, kfs, site, rec, notes);
                    if (gus) Gusset(doc, t, s, e, p, cap, site, rec, notes);
                }
            }
            if (EndPlateT(p) > 0) JointBuild(doc, t, p, rec, site, notes);
            if (welds)
                for (int j = 0; j < plates.Count; j++)
                    CapParts.ColumnWelds(doc, t, plates[j], tc, caps[j], one ? -1e6 : plates[j].M < 0 ? (kf + 1) * -plates[j].M : 0, 1e6,   // ridge: the welds of the two plates lean toward each other
                        kf, site, rec, notes, true, t.S[0].WebR, gus ? p.D("tg") / 2 + kfs : 0);
            if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
            return caps[0];
        }

        /// <summary>Beam stiffeners: over the column flanges or walls; beam across the column web: one pair over the web, two beam ends each beside its gap.</summary>
        double StiffAt(CapCtx t, ParamSet p) => !t.Cross ? t.CD / 2 - t.Tf / 2 + p.D("sx") : !Two ? 0 : (EndPlateT(p) > 0 ? EndPlateT(p) + EndPlateWeld(p) : p.D("gap") / 2) + (p.B("welds") ? p.D("kfs") : 0) + p.D("ts") / 2 + 2 + t.S.Max(s => t.InLine ? p.D("tc") * Math.Abs(s.M) : Math.Max(0, (s.C.hb + p.D("tc")) * s.M * s.K));

        /// <summary>Triangular gusset under the plate outside the tube, in the plane of the beam web.</summary>
        static void Gusset(Document doc, CapCtx t, CapSide s, int e, ParamSet p, Element cap, bool site, ConnectionRecord rec, List<string> notes)
        {
            double tc = p.D("tc"), tg = p.D("tg"), hd = t.CD / 2; int k = p.I("kfs");
            var A = s.P(s.Us(e * hd, tc), s.WebR, -tc); var B = s.P(s.Us(e * (hd + p.D("ox") - 5), tc), s.WebR, -tc); var C = A - t.Up * U.Ft(p.D("hg"));
            FamilyInstance pl;
            try { pl = CapParts.Triangle(doc, A, B, C, s.R, tg, null); }
            catch (Exception ex) { Log.Write("Gusset: " + ex); notes.Add("gusset: " + ex.Message); return; }
            rec.Parts.Add(pl.Id);
            if (!p.B("welds")) return;
            var ub = (B - A).Normalize(); var wall = s.Ah * e; double gap = k + 1, lean = 1 + Math.Abs(s.M);
            var down = -s.Vb; double lb = U.Mm((B - A).GetLength()), lc = p.D("hg");
            foreach (int q in new[] { -1, 1 })
            {
                var f = s.R * U.Ft(q * tg / 2);
                CapParts.Weld(doc, pl, A + f + ub * U.Ft(gap * lean), ub, s.R * q, down, lb - gap * lean - k * (lb / lc + 1), k, site, rec, notes);
                CapParts.Weld(doc, pl, A + f - t.Up * U.Ft(gap * lean), -t.Up, s.R * q, wall, lc - gap * lean - k * (lc / lb + 1), k, site, rec, notes);
            }
        }
    }

    public class CapThrough : CapBolted
    {
        protected override bool End => false;
        public override string Kind => "BeamColumn.CapThrough";
        public override string Title => "Continuous beam on a cap plate";
        public override string Description => "Pinned. The beam runs over the column; cap plate welded to the column, bolts through the beam bottom flange, web stiffeners. Sloped beams allowed.";
        protected override Sketch Draw(MemberKind col) => CapSketches.Through(col);
        protected override IList<(string, Sketch)> Dims(MemberKind col) => CapSketches.Dims(1, col);
    }
    public class CapEnd : CapBolted
    {
        protected override bool Through => false;
        public override string Kind => "BeamColumn.CapEnd";
        public override string Title => "Beam end on a cap plate";
        public override string Description => "Pinned. One beam ends on the column (edge column); cap plate, bolts through the beam bottom flange, web stiffeners. Sloped beams allowed.";
        protected override Sketch Draw(MemberKind col) => CapSketches.EndOne(col);
        protected override IList<(string, Sketch)> Dims(MemberKind col) => CapSketches.Dims(2, col);
    }
    public class CapTwoEnds : CapBolted
    {
        protected override bool Two => true;
        public override string Kind => "BeamColumn.CapTwoEnds";
        public override string Title => "Two beam ends on a cap plate";
        public override string Description => "Pinned. Two beams end on the column with a gap; bolts through the bottom flanges, web stiffeners. Ridge and valley: two plates that meet on the column axis.";
        protected override Sketch Draw(MemberKind col) => CapSketches.EndTwo(col);
        protected override IList<(string, Sketch)> Dims(MemberKind col) => CapSketches.Dims(3, col);
    }
    public class CapRigid : CapBolted
    {
        protected override bool Rigid => true;
        public override string Kind => "BeamColumn.CapRigid";
        public override string Title => "Rigid cap plate, bolts on both sides of the column flanges";
        public override string Description => "Rigid. Thick wide cap plate, bolts outside and inside the column flanges (tube: outside, with gussets), web stiffeners. The beam goes on or ends on the column.";
        protected override Sketch Draw(MemberKind col) => CapSketches.Rigid(col);
        protected override IList<(string, Sketch)> Dims(MemberKind col) => CapSketches.Dims(5, col);
    }
}
