using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Storage;
using Sketch = Ook.Steel.Core.UI.Sketch;

namespace Ook.Steel.BeamColumn
{
    /// <summary>A pinned side joint with the tick "Cap plate on the column top" (Pavel 2026-12-22: no subtype of its own). Off: the joint
    /// is built as without it. On: a horizontal plate welded on the column top, clear of the beam; the column is shortened by the plate
    /// thickness, or lengthened when the plate would run into the beam.</summary>
    public class Capped : IConnectionType, IDimViews, IMemberViews
    {
        internal readonly IConnectionType Inner;
        public Capped(IConnectionType inner) { Inner = inner; }
        public string Kind => Inner.Kind;
        public string Title => Inner.Title;
        public string Description => Inner.Description;
        public Sketch Preview => Inner.Preview;
        public IList<(string, BuiltInCategory)> MemberPrompts => Inner.MemberPrompts;
        public bool ChannelBeams => (Inner as IMemberViews)?.ChannelBeams ?? false;
        public Sketch PreviewFor(object ctx) => Inner is IMemberViews v ? v.PreviewFor(ctx) : Inner.Preview;
        IList<(string, Sketch)> With(IList<(string, Sketch)> v, double rise = 0, int? far = null) => CapSketches.Topped(Kind, v ?? new List<(string, Sketch)>()).Concat(new[] { CapSketches.DimsTop(rise, false, far) }).ToList();
        public IList<(string name, Sketch sketch)> DimViews => With((Inner as IDimViews)?.DimViews);
        public IList<(string name, Sketch sketch)> DimViewsFor(object ctx) => With(Inner is IMemberViews v ? v.DimViewsFor(ctx) : (Inner as IDimViews)?.DimViews, Rise(ctx), Far(ctx));
        /// <summary>The other half of the plate at a ridge or in a valley; null: one plane.</summary>
        internal static int? Far(object ctx) => ctx is BeamColumnCtx c && c.ToFlange && !c.Box && !c.Round && c.Col != null ? FlushCap.Far(c) : null;
        /// <summary>Slope of the beam away from the column, degrees, + = up.</summary>
        internal static double Rise(object ctx) => ctx is BeamColumnCtx c ? -Math.Sign(c.O.DotProduct(c.Up)) * c.SlopeDeg : 0;

        public virtual object Analyze(Document doc, IList<Element> members) => Inner.Analyze(doc, members);

        /// <summary>Highest point of the beam under the plate, mm from the axis point.</summary>
        static double BeamTop(CapCtx t, double over)
        {
            var c = t.C; double k = Math.Max(0.1, c.O.DotProduct(c.Oh)), m = -c.O.DotProduct(c.Up) / k;
            double range = c.ToFlange ? over : t.CW / 2 - t.Tw / 2 + over;
            return U.Mm((c.Pc - t.Cx).DotProduct(t.Up)) + c.yTop / k + Math.Max(0, m) * range;
        }
        /// <summary>Parts of the joint above the beam top (full depth end plate, top angle, top plate with its bolts).</summary>
        internal static double Above(ParamSet p)
        {
            double a = p.D("ov");
            if (p.B("top") && p.ContainsKey("topAngle")) a = Math.Max(a, AngleRules.Size(p, "topAngle")?.A ?? 100);
            if (p.B("top") && p.ContainsKey("tt")) a = Math.Max(a, p.D("tt") + 40);
            return a;
        }

        /// <summary>The beam is at the top of the column (Pavel 2026-12-22: then the cap plate is ticked by default): the column ends
        /// at most Pairs.ReachMm above the beam top, its top can be set, and no other column stands on it.</summary>
        internal static bool AtColumnTop(Document doc, CapCtx t)
        {
            double up = t.Top - BeamTop(t, 0);
            if (up > Pairs.ReachMm || up < -Pairs.ReachMm || ColumnTop.Fixed(t.C.Column) != null || ColumnTop.Taken(doc, t.C.Column, t.C.Beam)) return false;
            var top = t.Cx + t.Up * U.Ft(t.Top); double r = U.Ft(Math.Max(t.CD, t.CW) / 2);
            return !ColumnTop.Stands(doc, t.C.Column, t.Up, top, r);
        }

        /// <summary>What the pictures show of the column top: it ends at the beam; the flush plate is level although the beam slopes.
        /// A subtype without a cap plate changes nothing at the column, so there the column must end close above the beam as it is.</summary>
        internal static (bool top, bool level, int? far) Ends(BeamColumnCtx c, bool plate) => Core.Geometry.Measure.Of(c.Column, "card top " + Ids.Value(c.Beam.Id) + plate, () =>
        {
            var doc = c.Beam.Document; var t = CapCtx.Of(c);
            return (AtColumnTop(doc, t) && (plate || t.Top - BeamTop(t, 0) <= 60), c.SlopeDeg >= 0.5 && !FlushCap.Inclined(doc, c), c.ToFlange && !c.Box && !c.Round && c.Col != null ? FlushCap.Far(c) : null);
        });

        /// <summary>The pictures of a joint with several beams: the column ends at the highest of them, by the same rule as the build.</summary>
        internal static bool AtTop(IEnumerable<BeamColumnCtx> beams)
        {
            var c = beams.OrderByDescending(b => Between.Z(b, b.Pc) + b.yTop).FirstOrDefault(); if (c == null) return false;
            try { return Ends(c, true).top; } catch (OokException) { return false; }   // the card is only a picture
        }

        /// <summary>Underside of the cap plate, mm above c.Pc along the column (a level plate).</summary>
        internal static double Under(BeamColumnCtx c, ParamSet p)
        {
            var t = CapCtx.Of(c); double pc = U.Mm((c.Pc - t.Cx).DotProduct(t.Up)), tc = p.D("capT");
            return p.B("capF") ? FlushCap.Planes(t, p.B("capI")).Min(s => s.Z0 - tc / s.K) - pc : BeamTop(t, p.D("capO")) + p.D("capZ") - pc;
        }

        public virtual ParamSet Defaults(Document doc, object ctx)
        {
            var p = Inner.Defaults(doc, ctx); var t = CapCtx.Of((BeamColumnCtx)ctx);
            double tc = 12, kf = Detailing.DefaultLeg(tc, Math.Min(t.Tf, t.WebT)), o = Math.Max(15, kf + 5);
            p["capT"] = U.F(tc); p.Set("capO", o); p.Set("capK", kf);
            // P3w: the nuts of the top cleat are under the plate, a socket has to go over them
            double tool = Beside.AtWeb(Kind) && p.B("top") && p.ContainsKey("tt") ? U.Ceil5(p.D("tt") + 1.2 * BeamColumnAnalysis.BoltD(p) + 9 + Erection.WrenchDepth(BeamColumnAnalysis.BoltD(p))) : 0;
            p.Set("capZ", Math.Round(Math.Max(Math.Max(tool, U.Ceil5(Above(p) + kf + 5)), t.Top - tc - BeamTop(t, o)), 1));
            var c = (BeamColumnCtx)ctx;
            p.Set("capF", CanFlush(c) && Above(p) < 0.5 && !Beside.AtWeb(Kind) && !WebBeamAt(c, new ParamSet { ["capI"] = "1" }, tc)); p.Set("capI", FlushCap.Inclined(doc, c));
            p.Set("cap", ((BeamColumnCtx)ctx).Near?.Capped != true && ((BeamColumnCtx)ctx).Near?.NoCap == null && AtColumnTop(doc, t) && BeamTop(t, o) + p.D("capZ") - t.Top <= Pairs.ReachMm);
            return p;
        }

        /// <summary>I column: the plate can be flush with the beam top, as nothing has to pass over the edges of the section.</summary>
        static bool CanFlush(BeamColumnCtx c) => !c.Box && !c.Round && c.Col != null;
        /// <summary>A beam that runs up to the column web stands where the flush plate would be.</summary>
        static bool WebBeamAt(BeamColumnCtx c, ParamSet p, double tc)
        {
            if (c.Near == null) return false; var r = FlushCap.Plate(c, p, tc, 0);
            return c.Near.Beams.Any(b => b.hi > r.Lo + 0.5 && b.lo < r.Hi);
        }

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var L = Inner.Fields(doc, ctx); int i = L.FindIndex(f => f.Group == "Welds"); if (i < 0) i = L.Count;
            L.InsertRange(i, new[]
            {
                new FieldDef("Column top", "cap", "Cap plate on the column top", FieldKind.Bool),
                CanFlush((BeamColumnCtx)ctx) && !Beside.AtWeb(Kind) ? new FieldDef("Column top", "capF", "Flush with the beam top (room for purlins)", FieldKind.Bool) { Needs = new[] { "cap" } } : null,
                CanFlush((BeamColumnCtx)ctx) && !Beside.AtWeb(Kind) && FlushCap.Inclined(doc, (BeamColumnCtx)ctx) ? new FieldDef("Column top", "capI", FlushCap.InclinedName, FieldKind.Bool) { Needs = new[] { "cap", "capF" } } : null,
                new FieldDef("Column top", "capT", "Cap plate thickness", FieldKind.Choice) { Options = CapParts.ThicknessOptions, Sym = "tc" },
                new FieldDef("Column top", "capZ", "Cap plate above the beam top") { Sym = "z" },
                new FieldDef("Column top", "capO", "Cap plate beyond the column") { Sym = "c" },
                new FieldDef("Column top", "capK", "Weld leg, column to cap plate") { Sym = "kf" },
            }.Where(f => f != null));
            return L;
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var L = Inner.Evaluate(ctx, p);
            BuiltUp.Note(L, (BeamColumnCtx)ctx);
            if (!p.B("cap")) return L;
            var t = CapCtx.Of((BeamColumnCtx)ctx); double tc = p.D("capT"), o = p.D("capO"), k = p.B("welds") ? p.D("capK") : 0, need = Above(p) + k + 2;
            if (ColumnTop.Fixed(t.C.Column) is string why) L.Add(new Check(Severity.Error, why));
            var near = ((BeamColumnCtx)ctx).Near;
            if (near?.Capped == true) L.Add(new Check(Severity.Error, "Another connection already has a cap plate on this column."));
            else if (near?.NoCap != null) L.Add(new Check(Severity.Warning, $"The cap plate may meet the plates of {near.NoCap}, which rise above the beam: switch it off here"));
            if (p.B("capF"))
            {
                L.Add(Check.Rule(Above(p) < 0.5, Severity.Error, $"Parts of the joint above the beam top {U.F(Above(p))} ≤ 0 (the cap plate is flush with it)"));
                if (WebBeamAt((BeamColumnCtx)ctx, p, tc)) L.Add(new Check(Severity.Error, "Another beam runs up to the column web at the height of the cap plate: untick \"Flush with the beam top\""));
                FlushCap.Evaluate(L, (BeamColumnCtx)ctx, p, tc, p.D("capK"));
                return L;
            }
            L.Add(Check.Rule(p.D("capZ") >= need - 1e-6, Severity.Error, $"Cap plate {U.F(p.D("capZ"))} above the beam top ≥ {U.F(need)} (clear of the beam and the joint)"));
            L.Add(Check.Rule(o >= k + 3 - 1e-6, Severity.Error, $"Cap plate beyond the column {U.F(o)} ≥ weld leg + 3 = {U.F(k + 3)}"));
            CapParts.ColumnLength(L, t.C, BeamTop(t, o) + p.D("capZ") - t.Top);
            if (p.B("welds")) CapParts.ColumnWeld(L, t, p.D("capK"), tc);
            return L;
        }

        public void Prepare(Document doc, ParamSet p) { Inner.Prepare(doc, p); if (p.B("cap") && p.B("capF") && p.B("capI")) CutterFamily.Ensure(doc); }

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            if (!p.B("cap")) return Inner.Build(doc, ctx, p, rec);
            if (p.B("capF"))
            {
                double tf = p.D("capT"); var said = new List<string>();
                FlushCap.FitColumn(doc, (BeamColumnCtx)ctx, p, tf, rec);
                var part = Inner.Build(doc, ctx, p, rec);
                FlushCap.Build(doc, (BeamColumnCtx)ctx, p, tf, p.I("capK"), rec, said);
                if (said.Count > 0) Flow.Warnings.Add("Some parts were not created: " + said.First());
                return part;
            }
            var t = CapCtx.Of((BeamColumnCtx)ctx); double tc = p.D("capT"), o = p.D("capO");
            var lv = t.Level(BeamTop(t, o) + p.D("capZ") + tc); var notes = new List<string>();
            CapParts.FitColumn(doc, t, new[] { lv }, tc, rec);
            var main = Inner.Build(doc, ctx, p, rec);
            var cap = CapParts.Cap(doc, lv, -t.CD / 2 - o, t.CD / 2 + o, -t.CW / 2 - o, t.CW / 2 + o, tc, rec);
            if (t.C.Round)
            {
                // a round column: the four corners go, an octagon follows the tube with the same edge all round (Pavel 2026-12-25)
                double half = t.CD / 2 + o, leg = half * (2 - Math.Sqrt(2));
                foreach (int a in new[] { -1, 1 })
                    foreach (int r in new[] { -1, 1 })
                        try { Place.Chamfer(doc, cap, lv.P(a * half, r * (t.CW / 2 + o), -tc / 2), lv.A * -a, leg, leg); }
                        catch (Exception ex) { Log.Write("Cap plate corner: " + ex.Message); notes.Add(ex.Message); }
            }
            if (p.B("welds")) CapParts.ColumnWelds(doc, t, lv, tc, cap, -1e6, 1e6, p.I("capK"), p.S("weldType") == "Site", rec, notes);
            if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
            return main;
        }

        public void Restore(Document doc, ConnectionRecord rec) { Inner.Restore(doc, rec); ColumnTop.Restore(doc, rec); }
    }

    /// <summary>Self test only: a side joint (no cap plate) with sloped beams, rising and falling, on members of its own.</summary>
    class SlopedTest : Capped, ISelfTestSetup
    {
        IList<ElementId> _made; readonly double[] _slopes; readonly bool _web;
        public SlopedTest(IConnectionType inner, bool web, params double[] slopes) : base(inner) { _web = web; _slopes = slopes; }
        public override object Analyze(Document doc, IList<Element> m)
        {
            if (_made == null || !m.Select(e => e.Id).SequenceEqual(_made)) throw new OokException("Tested on members of its own.");
            return base.Analyze(doc, m);
        }
        public IList<Element> TestMembers(Document doc, IList<Element> m)
        {
            try { Inner.Analyze(doc, m); } catch (OokException) { return null; }
            var r = CapTest.Make(doc, m, Kind + " slope", _slopes, true, false, false, true, 1200, _web);
            _made = r?.Select(e => e.Id).ToList();
            return r;
        }
    }

    /// <summary>Self test only: the joint with the cap plate ticked, on its own members (a column that ends at the beam top).</summary>
    class CappedTest : Capped, ISelfTestSetup
    {
        IList<ElementId> _made;
        public CappedTest(IConnectionType inner) : base(inner) { }
        public override object Analyze(Document doc, IList<Element> m)
        {
            if (_made == null || !m.Select(e => e.Id).SequenceEqual(_made)) throw new OokException("Tested on members of its own.");
            return base.Analyze(doc, m);
        }
        public override ParamSet Defaults(Document doc, object ctx) { var p = base.Defaults(doc, ctx); p.Set("cap", true); return p; }
        public IList<Element> TestMembers(Document doc, IList<Element> m)
        {
            try { Inner.Analyze(doc, m); } catch (OokException) { return null; }
            var r = CapTest.Make(doc, m, Kind + " cap", new[] { 0.0, 10 }, true, false, false, true);
            _made = r?.Select(e => e.Id).ToList();
            return r;
        }
    }
}
