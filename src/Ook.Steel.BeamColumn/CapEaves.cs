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
    /// <summary>О6: rigid eaves knee, the beam frames into the side of the column top. I-column: Ж5 with a flush top and a cap plate in line
    /// with the beam top flange (EavesHaunch). Tube: ЖТ2 / ЖК2, the cap plate is the top diaphragm (EavesTube). One card for all.</summary>
    public class CapEaves : IConnectionType, IDimViews, IMemberViews, ISelfTestSetup
    {
        const string KindName = "BeamColumn.CapEaves", Name = "Rigid eaves knee with a cap plate";
        static readonly EavesHaunch _i = new EavesHaunch(); static readonly EavesTube _box = new EavesTube(false), _round = new EavesTube(true);
        static IConnectionType For(object ctx) => !(ctx is BeamColumnCtx c) ? _i : c.Round ? _round : c.Box ? _box : (IConnectionType)_i;

        public string Kind => KindName;
        public string Title => Name;
        public string Description => "Rigid. The beam frames into the side of the column top; the cap plate is in line with the beam top flange and works as the top stiffener. I-column: haunched end plate; tube: beam welded to the cap plate and a diaphragm.";
        public Sketch Preview => CapSketches.Eaves(0);
        public bool ChannelBeams => false;
        public Sketch PreviewFor(object ctx) => ctx is BeamColumnCtx c && (c.Round || c.Box) ? CapSketches.EavesTube(c.Round ? MemberKind.ColumnRoundTube : MemberKind.ColumnSquareTube)
            : ctx is BeamColumnCtx s && s.SlopeDeg > 0.5 ? CapSketches.Eaves(-s.O.DotProduct(s.Up) > 0 ? 0.15 : -0.15) : Preview;
        public IList<(string name, Sketch sketch)> DimViews => _i.DimViews;
        public IList<(string name, Sketch sketch)> DimViewsFor(object ctx) => ((IDimViews)For(ctx)).DimViews;
        public IList<(string, BuiltInCategory)> MemberPrompts => _i.MemberPrompts;

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            var res = (BeamColumnCtx)For(c).Analyze(doc, members);
            if (ColumnTop.Fixed(members[0]) is string why) throw new OokException(why);
            var t = CapCtx.Of(res); var s = t.Plane(res, res.yTop);
            if (t.Top > s.Z0 + 100 + t.CD / 2 * Math.Abs(s.M)) throw new OokException("The column runs on above the beam: a cap plate needs the column to end at the beam top.");
            return res;
        }
        public ParamSet Defaults(Document doc, object ctx) => For(ctx).Defaults(doc, ctx);
        public List<FieldDef> Fields(Document doc, object ctx) => For(ctx).Fields(doc, ctx);
        public List<Check> Evaluate(object ctx, ParamSet p) => For(ctx).Evaluate(ctx, p);
        public void Prepare(Document doc, ParamSet p) => CapParts.Prepare(doc, p);
        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec) => For(ctx).Build(doc, ctx, p, rec);
        public void Restore(Document doc, ConnectionRecord rec)
        {
            BeamColumnAnalysis.UncutColumn(doc, rec);
            BeamColumnAnalysis.RestoreBeam(doc, rec);
            ColumnTop.Restore(doc, rec);
        }
        public IList<Element> TestMembers(Document doc, IList<Element> m)
        {
            bool tube;
            try { var c = BeamColumnAnalysis.Analyze(doc, m); tube = c.Box || c.Round; } catch (OokException) { return null; }
            return CapTest.Make(doc, m, KindName, tube ? new[] { 0.0 } : new[] { 0.0, 8, -8 }, true, false, false, true);
        }
    }

    /// <summary>О6 on an I-column: Ж5 without the bolt row above the beam; the column ends under a cap plate that follows the beam top.</summary>
    class EavesHaunch : HaunchedEndPlate
    {
        public EavesHaunch() : base(true) { MaxSlope = 15; }
        public override string Title => "Rigid eaves knee with a cap plate";
        protected override bool TopFlangeStiffener => false;
        public override IList<(string name, Sketch sketch)> DimViews => CapSketches.DimsEaves(DimSketches.WithSeat(DimSketches.ExtendedEndPlate(true, true)));
        protected override string HeightRule => "h + ex + hH + exH";
        protected override List<double> BoltRows(BeamColumnCtx c, ParamSet p) { var r = base.BoltRows(c, p); r.Add(c.yBot - p.D("mx")); return r; }
        // the column top is cut before the end plate is placed: a sloped cut may change the references of its faces
        protected override Element PlateHost(BeamColumnCtx c) => c.PlumbCut ? null : base.PlateHost(c);
        protected override void CutPlumb(Document doc, BeamColumnCtx c0, double tp, ConnectionRecord rec)
        {
            // the column ends at the beam: coping by the column would leave the top flange uncut
            BeamColumnAnalysis.TrimBeam(doc, c0, -(c0.hb * Math.Tan(c0.SlopeDeg * Math.PI / 180) + 20), rec);
            if (!Place.CutByPlane(doc, c0.Beam, c0.Pc + c0.N * U.Ft(tp), -c0.N, c0.Up, false))
                throw new OokException("Revit could not cut the end of the sloped beam parallel to the column face.");
        }

        public override ParamSet Defaults(Document doc, object ctx)
        {
            var p = base.Defaults(doc, ctx); var t = CapCtx.Of((BeamColumnCtx)ctx); var c = t.C;
            double tc = CapParts.Thick(Math.Max(12, c.tfTop)), kc = Detailing.DefaultLeg(tc, Math.Min(t.Tf, t.Tw));
            p["tc"] = U.F(tc); p.Set("kc", kc); p.Set("ox", Math.Max(15, kc + 5)); p.Set("oy", Math.Max(15, kc + 5));
            Evaluate(ctx, p);
            return p;
        }

        public override List<FieldDef> Fields(Document doc, object ctx)
        {
            var L = base.Fields(doc, ctx);
            L.RemoveAll(f => f.Key == "webRf" || f.Key == "trf");
            int i = L.FindIndex(f => f.Key == "stiff"); L[i].Label = "Column stiffeners at the haunch flange";
            L.InsertRange(i, new[]
            {
                new FieldDef("Cap plate", "tc", "Cap plate thickness", FieldKind.Choice) { Options = CapParts.ThicknessOptions, Sym = "tc" },
                new FieldDef("Cap plate", "ox", "Beyond the column, on the back") { Sym = "c1" },
                new FieldDef("Cap plate", "oy", "Beyond the column, across"),
                new FieldDef("Cap plate", "info_cap", "Cap plate", FieldKind.Info),
                new FieldDef("Cap plate", "info_col", "Column length", FieldKind.Info),
            });
            L.Insert(L.FindIndex(f => f.Key == "kfw") + 1, new FieldDef("Welds", "kc", "Weld leg, column to cap plate") { Sym = "kf3" });
            return L;
        }

        static double U1(CapCtx t, CapSide s, double tc) => t.CD / 2 / s.K - Math.Max(0, tc * s.M);
        static double U0(CapCtx t, CapSide s, ParamSet p) => s.Us(-t.CD / 2 - p.D("ox"), p.D("tc"));

        public override List<Check> Evaluate(object ctx, ParamSet p)
        {
            p["webRf"] = "None";
            var L = base.Evaluate(ctx, p);
            if (!p.ContainsKey("tc")) return L; // first pass from the base defaults
            var t = CapCtx.Of((BeamColumnCtx)ctx); var s = t.Plane(t.C, t.C.yTop); bool welds = p.B("welds");
            p.Set("sloped", !s.Flat);
            double tc = p.D("tc"), kc = welds ? p.D("kc") : 0, nut = BeamColumnAnalysis.Dims(t.C, BeamColumnAnalysis.BoltD(p)).e / 2;
            var (_, hi) = CapParts.Undersides(t, new[] { s }, tc);
            p["info_cap"] = $"{U.F(tc)} × {U.F(U1(t, s, tc) - U0(t, s, p))} × {U.F(t.CW + 2 * p.D("oy"))}";
            p["info_col"] = $"{(hi > t.Top ? "+" : "")}{U.F(Math.Round(hi - t.Top, 1))} mm";
            CapParts.ColumnLength(L, t.C, hi - t.Top);
            L.Add(Check.Rule(tc >= t.C.tfTop - 1e-6, Severity.Warning, $"Cap plate t = {U.F(tc)} ≥ beam flange t = {U.F(t.C.tfTop)} (it takes the flange force)"));
            L.Add(Check.Rule(Math.Min(p.D("ox"), p.D("oy")) >= kc + 3 - 1e-6, Severity.Error, $"Cap plate beyond the column {U.F(Math.Min(p.D("ox"), p.D("oy")))} ≥ weld leg + 3 = {U.F(kc + 3)}"));
            double room = t.C.tfTop + p.D("mx") - tc - kc - Math.Abs(s.M) * 30;
            L.Add(Check.Rule(room >= nut - 1e-6, Severity.Error, $"Top bolts inside the column clear the cap plate{(welds ? " weld" : "")}: {U.F(room)} ≥ {U.F(nut)} (increase mx)"));
            L.Add(new Check(Severity.Info, "Cap plate in line with the beam top flange: its welds carry the flange force, check them by calculation"));
            if (welds) CapParts.ColumnWeld(L, t, p.D("kc"), tc);
            return L;
        }

        public override Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            Evaluate(ctx, p);
            var t = CapCtx.Of((BeamColumnCtx)ctx); var s = t.Plane(t.C, t.C.yTop); double tc = p.D("tc"), hw = t.CW / 2 + p.D("oy");
            CapParts.FitColumn(doc, t, new[] { s }, tc, rec);
            var main = base.Build(doc, ctx, p, rec);
            // the cap plate is the top stiffener of the knee and touches the end plate: coloured as a stiffener
            var cap = CapParts.Cap(doc, s, U0(t, s, p), U1(t, s, tc), -hw, hw, tc, rec).As(PartRole.Rib); var notes = new List<string>();
            if (p.B("welds")) CapParts.ColumnWelds(doc, t, s, tc, cap, -1e6, 1e6, p.I("kc"), p.S("weldType") == "Site", rec, notes, outer: false);
            if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
            return main;
        }
    }

    /// <summary>О6 on a tube: ЖТ2 / ЖК2 whose top diaphragm is the cap plate; the column ends under it.</summary>
    class EavesTube : WeldedBeam
    {
        public EavesTube(bool round) : base(!round, round, true) { }
        public override string Title => "Rigid eaves knee with a cap plate";
        public override List<Check> Evaluate(object ctx, ParamSet p)
        {
            var L = base.Evaluate(ctx, p); var c = (BeamColumnCtx)ctx; var t = CapCtx.Of(c);
            double z = U.Mm((c.Pc - t.Cx).DotProduct(c.Up)) + c.yTop - TubeDiaphragm.InnerDepth(p.D("td"), c.tfTop);
            CapParts.ColumnLength(L, t.C, z - t.Top);
            L.Add(new Check(Severity.Info, "The top diaphragm is the cap plate: the column ends under it"));
            return L;
        }
    }
}
