using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Storage;
using Sketch = Ook.Steel.Core.UI.Sketch;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Two beams on opposite faces of one column, one subtype on both sides with the same values (D1, D2).
    /// The user picks the column and one beam; the beam on the opposite face is found automatically (or comes as the
    /// third member when the connection is edited). Each side is built by the one-sided subtype; the shared parts
    /// (column stiffeners, common bolts) are built once.</summary>
    public class TwoSidedCtx
    {
        public BeamColumnCtx C1, C2;
        public Element Beam2;
        /// <summary>Set from outside: the other connections at this column (Between.cs).</summary>
        public Near Near;
    }

    public abstract class TwoSided : IConnectionType, IDimViews, IMemberViews, ISelfTestSetup, IAllMembers
    {
        protected abstract IConnectionType Inner { get; }
        public abstract string Kind { get; }
        public abstract string Title { get; }
        public abstract string Description { get; }
        public abstract Sketch Preview { get; }
        public IList<(string, BuiltInCategory)> MemberPrompts => Inner.MemberPrompts;
        public IList<(string name, Sketch sketch)> DimViews => (Inner as IDimViews)?.DimViews ?? new List<(string, Sketch)>();
        public bool ChannelBeams => false;
        public Sketch PreviewFor(object ctx) => Preview;
        public IList<(string name, Sketch sketch)> DimViewsFor(object ctx) => ctx is TwoSidedCtx t && Inner is IMemberViews v ? v.DimViewsFor(t.C1) : DimViews;
        /// <summary>D2: the bolts of side 1 pass through the column web and both end plates.</summary>
        protected virtual bool CommonBolts => false;

        public IEnumerable<Element> AllMembers(object ctx) { var t = (TwoSidedCtx)ctx; return new[] { t.C1.Column, t.C1.Beam, t.Beam2 }; }

        public object Analyze(Document doc, IList<Element> members)
        {
            if (members.Count < 2) throw new OokException("Select the column and a beam.");
            var c1 = (BeamColumnCtx)Inner.Analyze(doc, new List<Element> { members[0], members[1] });
            if (c1.Channel) throw new OokException("Channel beam: only P1, P2, P3 and P7 (fin plate, end plates, seat) are available.");
            Element b2 = members.Count > 2 ? members[2] : FindOpposite(doc, c1);
            if (b2 == null) throw new OokException("No beam on the opposite face of the column (within 250 mm): use a one-sided connection.");
            BeamColumnCtx c2;
            try { c2 = (BeamColumnCtx)Inner.Analyze(doc, new List<Element> { members[0], b2 }); }
            catch (OokException ex) { throw new OokException("Opposite beam " + Ids.Value(b2.Id) + ": " + Lang.T(ex.Message)); }
            if (c2.Channel) throw new OokException("Opposite beam " + Ids.Value(b2.Id) + ": " + Lang.T("Channel beam: only P1, P2, P3 and P7 (fin plate, end plates, seat) are available."));
            if (c2.N.DotProduct(c1.N) > -0.99) throw new OokException("The second beam is not on the opposite face of the column.");
            if (members.Count == 2 && Pairs.Connected(doc).Contains(Pairs.Key(members[0].Id, b2.Id)))
                throw new OokException("The opposite beam " + Ids.Value(b2.Id) + " already has a connection: delete it first.");
            if (members.Count == 2 && Flow.Mass && Ids.Value(b2.Id) < Ids.Value(members[1].Id)) throw new OokException("Built together with beam " + Ids.Value(b2.Id) + " (one connection for both beams).");
            if (!CommonBolts) c1.DeepH = c2.DeepH = Math.Max(c1.hb, c2.hb);
            return new TwoSidedCtx { C1 = c1, C2 = c2, Beam2 = b2 };
        }

        /// <summary>The beam that frames into the opposite face, nearest to the line of the first beam.</summary>
        static Element FindOpposite(Document doc, BeamColumnCtx c1)
        {
            var bb = c1.Column.get_BoundingBox(null);
            if (bb == null) return null;
            var pad = new XYZ(1, 1, 1) * U.Ft(Pairs.ReachMm + 50);
            var near = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType()
                .WherePasses(new BoundingBoxIntersectsFilter(new Outline(bb.Min - pad, bb.Max + pad))).Where(e => e.Id != c1.Beam.Id).ToList();
            Element best = null; double bd = double.MaxValue;
            foreach (var b in near)
            {
                try
                {
                    var c = BeamColumnAnalysis.Analyze(doc, new List<Element> { c1.Column, b });
                    if (c.N.DotProduct(c1.N) > -0.99) continue;
                    double da = Math.Abs(c.BeamLineOnColA - c1.BeamLineOnColA), dz = Math.Abs(U.Mm((c.Pc - c1.Pc).DotProduct(c1.Up)));
                    if (da > 300 || dz > 300) continue;
                    if (da + dz < bd) { bd = da + dz; best = b; }
                }
                catch (OokException) { }
                catch (Exception ex) { Log.Write("Opposite beam " + Ids.Value(b.Id) + ": " + ex.Message); }
            }
            return best;
        }

        /// <summary>Self test: a mirrored copy of the beam on the opposite face of the column.</summary>
        public IList<Element> TestMembers(Document doc, IList<Element> m)
        {
            if (m.Count != 2) return null;
            BeamColumnCtx c1;
            try { c1 = (BeamColumnCtx)Inner.Analyze(doc, m); } catch (OokException) { return null; }
            var col = c1.Col; if (col == null) return null;
            var centre = Math.Abs(c1.N.DotProduct(col.D)) > 0.9 ? col.Origin + col.D * ((col.DMin + col.DMax) / 2) : col.Origin + col.W * col.WebCenter;
            var ids = ElementTransformUtils.MirrorElements(doc, new List<ElementId> { m[1].Id }, Plane.CreateByNormalAndOrigin(c1.N, centre), true);
            if (ids == null || ids.Count == 0) return null;
            doc.Regenerate();
            return new List<Element> { m[0], m[1], doc.GetElement(ids[0]) };
        }

        static ParamSet Copy(ParamSet p) => new ParamSet(p);

        /// <summary>Distance between the flange centres of the two beams, top and bottom (sloped beams: in the plumb cut at the end plates).</summary>
        static (double top, double bot) Apart(TwoSidedCtx t, ParamSet p)
        {
            if (p.B("stI")) return (Math.Abs(InclinedRib.Height(t.C1, true) - InclinedRib.Height(t.C2, true)), Math.Abs(InclinedRib.Height(t.C1, false) - InclinedRib.Height(t.C2, false)));
            var c1 = t.C1.Plumb(p.D("tp")); var c2 = t.C2.Plumb(p.D("tp")); double dz = U.Mm((c2.Pc - c1.Pc).DotProduct(c1.Up));
            return (Math.Abs(dz + c2.yTop - c2.tfTop / 2 - c1.yTop + c1.tfTop / 2), Math.Abs(dz + c2.yBot + c2.tfBot / 2 - c1.yBot - c1.tfBot / 2));
        }

        /// <summary>Values for side 2: the same, minus parts built once by side 1.</summary>
        protected virtual ParamSet Side2(TwoSidedCtx t, ParamSet p)
        {
            var q = Copy(p);
            q["webRf"] = "None"; q[RibPlan.Key] = p.S(RibPlan.Key2) ?? "";
            if (CommonBolts) { q.Set("noBolts", true); q.Set("gripAdd", 0); if (Deeper(t) == 2) OwnRows(t, p, q); }
            Cap(t, p, q, 2);
            if (!CommonBolts && p.B("stiff"))
            {
                // column stiffeners: one for both beams where their flanges lie at one level
                var (dTop, dBot) = Apart(t, p); double tst = Math.Max(p.D("tst"), Neighbours.Together);
                q.Set("skipTop", dTop <= tst); q.Set("skipBot", dBot <= tst);
                if (dTop <= tst && dBot <= tst) q.Set("stiff", false);
            }
            return q;
        }

        /// <summary>D2, beams of different depth: the side of the deeper one, 0: equal.</summary>
        int Deeper(TwoSidedCtx t) => !CommonBolts || Math.Abs(t.C1.hb - t.C2.hb) < 20 ? 0 : t.C1.hb > t.C2.hb ? 1 : 2;
        /// <summary>D2: the plate of the deeper beam runs on below the common bolts, with rows of its own under the bottom flange of the shallower beam
        /// on the other side of the web (Pavel 2026-12-25: a plate under 0.6 of the beam depth).</summary>
        void OwnRows(TwoSidedCtx t, ParamSet p, ParamSet q)
        {
            int n = p.I("rows"), m = p.I("rowsD"); if (m <= n) return;
            var low = Deeper(t) == 1 ? t.C2 : t.C1; double nut = BeamColumnAnalysis.Dims(low, BeamColumnAnalysis.BoltD(p)).e / 2;
            q.Set("rows", m); q.Set("common", n); q.Set("jump", Math.Max(0, U.Ceil5(low.hb + nut + 5 - p.D("top") - p.D("e1") - n * p.D("p1"))));
        }
        /// <summary>Values of the first beam: the shown ones, with its own rows when it is the deeper one.</summary>
        ParamSet First(TwoSidedCtx t, ParamSet p)
        {
            Side1(t, p); if (Deeper(t) != 1) return p;
            var q = Copy(p); OwnRows(t, p, q); return q;
        }

        /// <summary>Column stiffeners built with the first and with the second beam.</summary>
        internal (List<ColumnPlate> one, List<ColumnPlate> two) Plates(TwoSidedCtx t, ParamSet p)
        {
            if (!(Inner is ExtendedEndPlate e) || !p.B("stiff")) return (new List<ColumnPlate>(), new List<ColumnPlate>());
            return (e.ColumnPlates(t.C1, p), e.ColumnPlates(t.C2, Side2(t, p)));
        }

        protected virtual ParamSet Side1(TwoSidedCtx t, ParamSet p)
        {
            if (CommonBolts) p.Set("gripAdd", p.D("tp"));
            Cap(t, p, p, 1);
            return p;
        }

        /// <summary>Cap plate instead of the top stiffener (D1): made with the higher beam; a lower one keeps its stiffener, and also its bolt row above
        /// the beam where the plate leaves room for it.</summary>
        static void Cap(TwoSidedCtx t, ParamSet p, ParamSet side, int no)
        {
            if (!p.B("capS")) return;
            var a = t.C1.Plumb(p.D("tp")); var b = t.C2.Plumb(p.D("tp")); double lower = U.Mm((b.Pc - a.Pc).DotProduct(a.Up)) + b.yTop - a.yTop; if (p.B("capI")) lower = FlushCap.Height(t.C2) - FlushCap.Height(t.C1);   // one slope through: compared in the plane of the plate
            if (no == 2) lower = -lower;   // of this side
            bool level = Math.Abs(lower) <= 5; side.Set("capOwn", !p.B("capNo") && (level ? no == 1 : lower < 0));   // capNo: the flange plates of R4w close the column top
            side.Set("capLow", !level && lower > 0); side.Set("capOff", !level && lower > p.D("mx") + p.D("ex") + p.D("capST") + 20);
            // the flange of the lower beam lies so near that its stiffener would run into the plate: the plate stiffens the column for both beams
            var (dTop, _) = Apart(t, p); double thick = no == 1 ? t.C2.tfTop : t.C1.tfTop;
            side.Set("capJoin", side.B("capLow") && (dTop <= Math.Max(p.D("tst"), Neighbours.Together) || dTop + thick / 2 - p.D("tst") / 2 < p.D("capST")));
        }

        public ParamSet Defaults(Document doc, object ctx)
        {
            var t = (TwoSidedCtx)ctx;
            t.C1.Near = t.C2.Near = t.Near;
            // common bolts: the plates suit the shallower beam (the beam tops are at one level)
            // own bolts (D1): plate width, thicknesses and rows suit the larger beam, whichever of the two was picked first
            var p = Inner.Defaults(doc, (CommonBolts ? t.C2.hb < t.C1.hb : t.C2.hb * U.Mm(t.C2.Bm.B) > t.C1.hb * U.Mm(t.C1.Bm.B)) ? t.C2 : t.C1);
            if (t.Near?.Ribs2 != null) p[RibPlan.Key2] = t.Near.Ribs2;
            // one weld leg for both beams: not more than the thinner flange and web take (1.2·t)
            if (!CommonBolts)
                foreach (var (leg, thin) in new[] { ("kff", Math.Min(Math.Min(t.C1.tfTop, t.C1.tfBot), Math.Min(t.C2.tfTop, t.C2.tfBot))), ("kfw", Math.Min(t.C1.tw, t.C2.tw)) })
                    if (p.D(leg) > 1.2 * thin && Math.Floor(1.2 * thin) >= 3) p.Set(leg, Math.Floor(1.2 * thin));
            if (Deeper(t) > 0)
            {
                // the common part lies between the flanges of both beams: the deeper one may have the thicker flange and the larger root radius at the top
                var low = Deeper(t) == 1 ? t.C2 : t.C1; double up = Math.Max(t.C1.tfTop + t.C1.r, t.C2.tfTop + t.C2.r), room = low.hb - low.tfBot - low.r - up;
                double hole = Detailing.D0(BeamColumnAnalysis.BoltD(p)); double Tall() => 2 * p.D("e1") + (p.I("rows") - 1) * p.D("p1");
                while (Tall() > room && p.D("e1") - 5 >= 1.5 * hole) p.Set("e1", p.D("e1") - 5);
                while (Tall() > room && p.I("rows") > 1 && p.D("p1") - 5 >= 2.5 * hole) p.Set("p1", p.D("p1") - 5);
                if (p.D("top") < up || p.D("top") + Tall() > up + room) p.Set("top", Math.Ceiling((up + Math.Max(0, Math.Floor(room - Tall()) / 2)) * 10 - 1e-6) / 10);
                // the deeper beam: rows until its plate is 0.75 of the depth, as many as fit between its flanges
                var c = Deeper(t) == 1 ? t.C1 : t.C2; int n = p.I("rows"), best = n; double free = c.hb - c.tfBot - c.r;
                for (int m = n + 1; m <= n + 12; m++)
                {
                    p.Set("rowsD", m); var q = Copy(p); OwnRows(t, p, q); double H = 2 * p.D("e1") + (m - 1) * p.D("p1") + q.D("jump");
                    if (p.D("top") + H > free + 1e-6) break;
                    best = m; if (H >= BeamColumnAnalysis.WebPlateDepth * c.hb) break;
                }
                p.Set("rowsD", best);
            }
            Evaluate(ctx, p);
            return p;
        }

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var L = Inner.Fields(doc, ((TwoSidedCtx)ctx).C1);
            L.Insert(1, new FieldDef("Members", "info_beam2", "Opposite beam", FieldKind.Info));
            if (Deeper((TwoSidedCtx)ctx) > 0) { int at = L.FindIndex(f => f.Key == "rows"); if (at >= 0) L.Insert(at + 1, new FieldDef("Bolts", "rowsD", "Bolt rows of the deeper beam", FieldKind.Number, "")); }
            return L;
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var t = (TwoSidedCtx)ctx;
            var p1 = First(t, p);
            // the bolts of each side clear the stiffeners of the other one, not only their own (Pavel 2026-12-23: beams 600 and 400)
            var sides = Plates(t, p);
            t.C1.Near = Near.With(t.Near, sides.two); t.C2.Near = Near.With(t.Near, sides.one);
            var L = Inner.Evaluate(t.C1, p1);
            if (p1 != p) foreach (var kv in p1.Where(kv => kv.Key.StartsWith("info_", StringComparison.Ordinal) || kv.Key == "sloped").ToList()) p[kv.Key] = kv.Value;
            if (CommonBolts) BuiltUp.Note(L, t.C1); // D1: the inner R1 has it already
            var q = Side2(t, p);
            var L2 = Inner.Evaluate(t.C2, q);
            if (q.B("sloped")) p.Set("sloped", true); // either beam: the cutter family is needed
            var c2 = t.C2;
            p["info_beam2"] = $"{BeamColumnAnalysis.TypeName(t.Beam2)}: h={U.F(c2.hb)}, tf={U.F(c2.tfTop)}, tw={U.F(c2.tw)}";
            var seen = new HashSet<string>(L.Select(c => c.Text));
            bool shared = p.B("stiff") && !q.B("stiff"); // side 2 uses the stiffeners of side 1
            foreach (var c in L2.Where(c => c.Level != Severity.Info && c.Level != Severity.Ok && !seen.Contains(c.Text) && !(shared && c.Text.StartsWith("No column stiffeners", StringComparison.Ordinal))))
                L.Add(c.With("Opposite beam: "));
            if (!CommonBolts && p.B("stiff"))
            {
                var (dTop, dBot) = Apart(t, p); double tst = p.D("tst"), one = Math.Max(tst, Neighbours.Together), room = Math.Ceiling(tst + (p.B("welds") ? 2 * p.D("kfw") : 0) + 50);
                foreach (var d in new[] { dTop, dBot }.Distinct())
                    if (d > tst / 2 && d <= one) L.Add(new Check(Severity.Warning, $"One column stiffener for both beams, flanges {U.F(Math.Round(d, 1))} mm apart: check the eccentricity"));
                    else if (d > one && d < room) L.Add(new Check(Severity.Warning, $"Column stiffeners of the two beams only {U.F(Math.Round(d, 1))} mm apart (< {U.F(room)}, no room to weld): use beams of one depth or a haunch"));
            }
            if (CommonBolts)
            {
                if (Deeper(t) > 0)
                {
                    if (p.I("rowsD") > 0) L.Add(Check.Rule(p.I("rowsD") >= p.I("rows"), Severity.Error, $"Bolt rows of the deeper beam {p.I("rowsD")} ≥ common rows {p.I("rows")}"));
                    if (p.I("rowsD") > p.I("rows")) L.Add(new Check(Severity.Info, $"Beams of different depth: {p.I("rows")} common bolt rows, {p.I("rowsD") - p.I("rows")} more under the shallower beam for the deeper one"));
                }
                double dz = U.Mm((t.C2.Pc - t.C1.Pc).DotProduct(t.C1.Up)) + t.C2.yTop - t.C1.yTop;
                L.Add(Check.Rule(Math.Abs(dz) <= 1, Severity.Error, $"Common bolts: beam tops at the same level, difference {U.F(Math.Abs(dz))} ≤ 1"));
                double da = Math.Abs(t.C2.BeamLineOnColA + BeamColumnAnalysis.WebCenterRight(t.C2) * t.C2.Right.DotProduct(t.C2.ColA)
                    - t.C1.BeamLineOnColA - BeamColumnAnalysis.WebCenterRight(t.C1) * t.C1.Right.DotProduct(t.C1.ColA));
                L.Add(Check.Rule(da <= 2, Severity.Error, $"Common bolts: beam webs in one line, offset {U.F(da)} ≤ 2"));
            }
            return L;
        }

        public void Prepare(Document doc, ParamSet p) => Inner.Prepare(doc, p);

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var t = (TwoSidedCtx)ctx;
            Evaluate(ctx, p);
            var main = Inner.Build(doc, t.C1, First(t, p), rec);
            var q = Side2(t, p);
            Inner.Evaluate(t.C2, q);
            var rec2 = new ConnectionRecord { Id = rec.Id, Kind = rec.Kind, Params = q, Members = new List<ElementId> { t.C1.Column.Id, t.Beam2.Id } };
            foreach (var kv in rec.State.Where(kv => kv.Key.StartsWith("b2.", StringComparison.Ordinal))) rec2.State[kv.Key.Substring(3)] = kv.Value; // rebuild: original state of beam 2
            Inner.Build(doc, t.C2, q, rec2);
            rec.Parts.AddRange(rec2.Parts);
            foreach (var k in rec2.State.Keys.Where(k => k.StartsWith("col.", StringComparison.Ordinal)).ToList()) { rec.State[k] = rec2.State[k]; rec2.State.Remove(k); }   // one column top, whichever side has the cap plate
            foreach (var kv in rec2.State) rec.State["b2." + kv.Key] = kv.Value;
            if (!rec.Members.Contains(t.Beam2.Id)) rec.Members.Add(t.Beam2.Id);
            return main;
        }

        public void Restore(Document doc, ConnectionRecord rec)
        {
            Inner.Restore(doc, rec);
            if (rec.Members.Count < 3) return;
            var rec2 = new ConnectionRecord { Id = rec.Id, Kind = rec.Kind, Members = new List<ElementId> { rec.Members[0], rec.Members[2] } };
            foreach (var kv in rec.State.Where(kv => kv.Key.StartsWith("b2.", StringComparison.Ordinal))) rec2.State[kv.Key.Substring(3)] = kv.Value;
            Inner.Restore(doc, rec2);
        }
    }

    /// <summary>D1: extended end plates (R1) on both column flanges; one set of column stiffeners when the flanges line up.</summary>
    public class TwoSidedExtended : TwoSided
    {
        static readonly ExtendedEndPlate _inner = new ExtendedEndPlate();
        protected override IConnectionType Inner => _inner;
        public override string Kind => "BeamColumn.TwoSidedExtended";
        public override string Title => "Two beams, extended end plates on both column flanges";
        public override string Description => "Rigid. Beams on both sides of the column, each with an extended end plate bolted to its column flange; common column stiffeners.";
        public override Sketch Preview => Sketch.BeamColumnBeam(false, 10, 10)
            .Solid(120, 40, 10, 140, Sketch.Plate).Solid(200, 40, 10, 140, Sketch.Plate)
            .Line(139, 73, 191, 73, Sketch.Plate, 4).Line(139, 147, 191, 147, Sketch.Plate, 4)
            .Weld(120, 70, -6, -6).Weld(120, 150, -6, 6).Weld(210, 70, 6, -6).Weld(210, 150, 6, 6)
            .BoltH(120, 139, 55).BoltH(120, 139, 92).BoltH(120, 139, 128).BoltH(120, 139, 165)
            .BoltH(210, 191, 55).BoltH(210, 191, 92).BoltH(210, 191, 128).BoltH(210, 191, 165);
    }

    /// <summary>D2: short end plates (P2w) on both sides of the column web, the same bolts through both plates and the web.</summary>
    public class TwoSidedWebEndPlates : TwoSided
    {
        static readonly EndPlateToWeb _inner = new EndPlateToWeb { MaxSlope = 0.5 };
        protected override IConnectionType Inner => _inner;
        protected override bool CommonBolts => true;
        public override string Kind => "BeamColumn.TwoSidedWebEndPlates";
        public override string Title => "Two beams, end plates on both sides of the column web";
        public override string Description => "Pinned. Beams on both sides of the column web, short end plates; the same bolts pass through both plates and the web.";
        public override Sketch Preview => Sketch.BeamColumnBeam(true, -25, -25)
            .Solid(155, 86, 8, 48, Sketch.Plate).Solid(167, 86, 8, 48, Sketch.Plate)
            .Solid(152, 86, 3, 48, Sketch.Ink).Solid(175, 86, 3, 48, Sketch.Ink)
            .BoltH(152, 178, 96).BoltH(152, 178, 110).BoltH(152, 178, 124);
    }
}
