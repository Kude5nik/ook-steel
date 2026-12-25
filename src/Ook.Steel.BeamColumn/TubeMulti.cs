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
    /// <summary>Shared parts of one level of a tube column with several beams (TubeMulti). Each beam has its own node object
    /// (in its BeamColumnCtx); Top/Bot are the shared diaphragms (through diaphragms, or the central ring of S1m/C1m), ArmTop/ArmBot
    /// the flange plate pieces the beam made itself (S1m/C1m).</summary>
    public class TubeNode
    {
        public Element Top, Bot, ArmTop, ArmBot;
    }

    public class TubeMultiCtx
    {
        public List<BeamColumnCtx> C = new List<BeamColumnCtx>();
        public List<Element> Beams = new List<Element>();
        public int[] Wall;
        /// <summary>Round tube: the shared plate of a level (turn, size, chamfers) and the projection of every beam.</summary>
        public RoundLayout Lay;
        public bool External;
        /// <summary>Beams of different depth (tops at one level): bottom of each beam above the lowest bottom (mm), and the
        /// lowest bottom in the frame of the first beam.</summary>
        public double[] Dy;
        public double BotMin;
        public BeamColumnCtx C1 => C[0];
    }

    /// <summary>Rigid joints of 2–4 beams at one level of a round or square tube column (S1m–S3m, C1m–C3m; 2–6 beams in C2m and C3m): ONE connection
    /// per column and level holding all the beams, so the diaphragms are made once and never overlap. Each beam gets the parts of
    /// its one-sided subtype (fin plate, flange plates / arms, stub, welds to the diaphragms) built by that subtype; the shared
    /// parts are made here: through diaphragms (one plate per level, corners cut clear of the beam flanges), or the
    /// external ring (a central ring plate with the hole and one tapered arm per beam, butt welded to it in the shop). The welds to the tube go
    /// once round each face of each diaphragm. Beams must frame at 90° to each other (sides of the tube), one per side, at the
    /// same level and depth; the user picks one, the others are found (or come as members 3… when the connection is edited).</summary>
    public abstract class TubeMulti : IConnectionType, IDimViews, ISelfTestSetup, IAllMembers
    {
        protected abstract IConnectionType Inner { get; }
        public abstract string Kind { get; }
        public abstract string Title { get; }
        public abstract string Description { get; }
        public abstract Sketch Preview { get; }
        /// <summary>External diaphragms (S1m, C1m) instead of through diaphragms.</summary>
        protected abstract bool External { get; }
        /// <summary>Stub on the diaphragms (S3m, C3m): the stub webs touch the tube between the diaphragms.</summary>
        protected virtual bool Stub => false;
        /// <summary>Through diaphragms round a round tube have eight edges (four sides, four cut corners) and take up to 6 beams (Pavel 2026-12-24);
        /// the ring of C1m needs 90° between its arms, a square tube has four sides.</summary>
        protected virtual int MaxBeams => 4;
        public IList<(string, BuiltInCategory)> MemberPrompts => Inner.MemberPrompts;
        public IList<(string name, Sketch sketch)> DimViews => (Inner as IDimViews)?.DimViews ?? new List<(string, Sketch)>();

        const double LevelTol = 2;      // mm: beam tops / bottoms at one level

        // ---------------- members ----------------
        public IEnumerable<Element> AllMembers(object ctx) { var t = (TubeMultiCtx)ctx; return new[] { t.C1.Column }.Concat(t.Beams); }

        public object Analyze(Document doc, IList<Element> members)
        {
            if (members.Count < 2) throw new OokException("Select the column and a beam.");
            var c1 = (BeamColumnCtx)Inner.Analyze(doc, new List<Element> { members[0], members[1] });
            var t = new TubeMultiCtx();
            t.C.Add(c1); t.Beams.Add(members[1]);
            if (members.Count > 2)
                foreach (var b in members.Skip(2))
                {
                    BeamColumnCtx cj;
                    try { cj = (BeamColumnCtx)Inner.Analyze(doc, new List<Element> { members[0], b }); }
                    catch (OokException ex) { throw new OokException("Beam " + Ids.Value(b.Id) + ": " + Lang.T(ex.Message)); }
                    t.C.Add(cj); t.Beams.Add(b);
                }
            else
            {
                foreach (var (b, raw) in Neighbours(doc, c1))
                {
                    BeamColumnCtx cj;
                    try { cj = (BeamColumnCtx)Inner.Analyze(doc, new List<Element> { members[0], b }); }
                    catch (OokException ex) { throw new OokException("Beam " + Ids.Value(b.Id) + " at this level of the tube does not fit: " + Lang.T(ex.Message)); }
                    t.C.Add(cj); t.Beams.Add(b);
                }
                if (t.Beams.Count < 2) throw new OokException("Only one beam at this level of the tube: use the one-sided subtype.");
                var connected = Pairs.Connected(doc);
                foreach (var b in t.Beams.Skip(1))
                    if (connected.Contains(Pairs.Key(members[0].Id, b.Id)))
                        throw new OokException("Beam " + Ids.Value(b.Id) + " at this level already has a connection: delete it first.");
                // mass placement: one place per group (the beam with the lowest id), the others are built with it
                if (Flow.Mass)
                {
                    var first = t.Beams.OrderBy(b => Ids.Value(b.Id)).First();
                    if (first.Id != t.Beams[0].Id) throw new OokException("Built together with beam " + Ids.Value(first.Id) + " (one connection for all beams at this level).");
                }
            }
            if (t.Beams.Count > MaxBeams)
                throw new OokException(MaxBeams > 4 ? "More than 6 beams at this level of the tube." : c1.Round ? "More than 4 beams at this level of the tube: take C2m or C3m, they hold up to 6 beams." : "More than 4 beams at this level of the tube.");
            t.Wall = t.C.Select(cj => TubeDiaphragm.WallOf(c1, cj)).ToArray();
            for (int j = 1; j < t.C.Count; j++)
            {
                var cj = t.C[j]; string id = Ids.Value(t.Beams[j].Id).ToString();
                // square tube: one beam per side (square to its face, checked by Require); round tube: any angle, see below
                if (!c1.Round && t.Wall.Take(j).Contains(t.Wall[j])) throw new OokException($"Beam {id}: two beams on one side of the tube.");
                double dTop = Dz(c1, cj) + cj.yTop - c1.yTop;
                if (Math.Abs(dTop) > LevelTol)
                    throw new OokException($"Beam {id}: top {U.F(Math.Abs(dTop))} mm off the first beam (≤ {U.F(LevelTol)}): the beam tops must be at one level.");
            }
            // beams of different depth (tops at one level): bottoms measured from the lowest one
            var bots = t.C.Select(cj => Dz(c1, cj) + cj.yBot).ToList();
            t.BotMin = bots.Min();
            t.Dy = bots.Select(b => b - t.BotMin < LevelTol ? 0 : b - t.BotMin).ToArray();
            if (External && t.Dy.Any(d => d > 0))
                throw new OokException($"Beams of different depth ({U.F(t.Dy.Max())} mm): external diaphragms need beams of one depth (use through diaphragms or stubs, with a haunch).");
            if (c1.Round && !RoundLayout.SlotsExist(t.C))
                throw new OokException("Beams too close to each other in plan: the diaphragm needs a straight edge square to every beam (one beam per side or corner of the plate).");
            // flanges of neighbouring beams must not meet at a tube corner (plan view, beam ends 35 mm off the tube)
            var clash = PlanClash(t, j => (35, 400, TubeDiaphragm.Flange(t.C[j])));
            if (clash != null) throw new OokException(clash);
            foreach (var cj in t.C) cj.Node = new TubeNode();
            if (c1.Round && !External && t.C.Count > 4)
            {
                // no edge long enough for every beam, also with a much larger diaphragm: another type is needed, not other sizes
                Defaults(doc, t);
                if (t.Lay?.Error != null) throw new OokException(t.Lay.Error);
            }
            return t;
        }

        static double Dz(BeamColumnCtx c1, BeamColumnCtx cj) => U.Mm((cj.Pc - c1.Pc).DotProduct(c1.Up));

        /// <summary>Beam j gets a haunch down to the lowest bottom diaphragm: stubs always (a diaphragm between would cut the
        /// deeper stub web), welded beams when the difference is below dHmax (else a diaphragm of its own).</summary>
        bool Haunched(TubeMultiCtx t, ParamSet p, int j) => HaunchOf(t, p, j) > 0;
        /// <summary>Height of the bottom diaphragm of beam j above the lowest bottom (mm), and the haunch down to it. From the
        /// deepest beam up: a beam less than dHmax above the last diaphragm level is haunched down to it, else gets a level
        /// of its own (stubs: always the lowest level).</summary>
        (double[] lvl, double[] h) Plan(TubeMultiCtx t, ParamSet p)
        {
            int n = t.C.Count; var lvl = new double[n]; var h = new double[n];
            double last = 0, dH = p.D("dHmax", 150);
            foreach (int j in Enumerable.Range(0, n).OrderBy(j => t.Dy[j]))
            {
                double d = t.Dy[j];
                if (External || d <= 0) { lvl[j] = 0; h[j] = 0; continue; }
                if (Stub || d - last < dH) { lvl[j] = Stub ? 0 : last; h[j] = d - lvl[j]; if (h[j] < LevelTol) h[j] = 0; }
                else { lvl[j] = last = d; h[j] = 0; }
            }
            return (lvl, h);
        }
        double LevelOf(TubeMultiCtx t, ParamSet p, int j) => Plan(t, p).lvl[j];
        double HaunchOf(TubeMultiCtx t, ParamSet p, int j) => Plan(t, p).h[j];
        /// <summary>Bottom levels (above the lowest bottom) with their beams.</summary>
        List<(double lvl, List<int> beams)> Levels(TubeMultiCtx t, ParamSet p)
        {
            var res = new List<(double, List<int>)>();
            foreach (int j in Enumerable.Range(0, t.C.Count).OrderBy(j => LevelOf(t, p, j)))
            {
                double l = LevelOf(t, p, j);
                if (res.Count > 0 && l - res[res.Count - 1].Item1 < LevelTol) res[res.Count - 1].Item2.Add(j);
                else res.Add((l, new List<int> { j }));
            }
            return res;
        }
        /// <summary>Haunch of beam j: length along the beam and the flange slope for the max slope hA (mm, degrees).</summary>
        static double HaunchLength(double dy, ParamSet p) => Math.Max(100, Math.Ceiling(dy / Math.Tan(Math.Max(5, p.D("hA", 25)) * Math.PI / 180) / 10) * 10);
        double HaunchTf(ParamSet p) => Stub ? p.D("tfs") : p.D("tfH") > 0 ? p.D("tfH") : 12;
        double HaunchTw(ParamSet p) => Stub ? p.D("tws") : p.D("twH") > 0 ? p.D("twH") : 10;
        /// <summary>Haunch of depth dy: length, vertical thickness of its sloped flange and height of its web at the diaphragm.</summary>
        (double Lh, double tfv, double hw) HaunchGeo(double dy, ParamSet p, double pr)
        {
            double tf = HaunchTf(p), Lh = HaunchLength(dy, p), tfv = tf, hw = dy - tf;
            if (Stub) Lh = Math.Min(Lh, Math.Max(50, p.D("Ls") - pr - RootGap(p) - 20));   // never past the stub end plate (the check reports a too short stub)
            for (int i = 0; i < 4; i++) { double a = Math.Atan2(Math.Max(1, hw), Lh); tfv = tf / Math.Cos(a); hw = dy - tfv; }
            return (Lh, Math.Round(tfv, 1), hw);
        }
        /// <summary>Inner (lower) face of the top diaphragm, mm from the beam line.</summary>
        double TopInner(TubeMultiCtx t, ParamSet p) => External ? t.C1.yTop : t.C1.yTop - TubeDiaphragm.InnerDepth(p.D("td"), Stub ? p.D("tfs") : t.C.Max(c => c.tfTop));
        static double RootGap(ParamSet p) => p.D("root", TubeDiaphragm.Root);
        /// <summary>Thickest flange welded to the bottom diaphragm of a level (the diaphragm is centred on it).</summary>
        double LevelTf(TubeMultiCtx t, ParamSet p, List<int> beams) => Stub ? p.D("tfs") : beams.Max(j => HaunchOf(t, p, j) > 0 ? HaunchTf(p) : t.C[j].tfBot);
        /// <summary>Inner (upper) face of the bottom diaphragm of a level, mm from the beam line.</summary>
        double LevelInner(TubeMultiCtx t, ParamSet p, (double lvl, List<int> beams) l) => t.BotMin + l.lvl + TubeDiaphragm.InnerDepth(p.D("td"), LevelTf(t, p, l.beams));

        /// <summary>The diaphragms, for the connections beside this one.</summary>
        internal List<ColumnPlate> ColumnPlates(TubeMultiCtx t, ParamSet p)
        {
            var c = t.C1; double td = p.D(External ? "ft" : "td"), leg = p.B("welds") ? p.D(External ? "kfp" : "kfd") : 0, z = Between.Z(c, c.Pc);
            double At(double yFace, double tf, int up) => z + yFace + up * (External ? td / 2 : -tf / 2);
            var l = new List<ColumnPlate> { new ColumnPlate { Z = At(c.yTop, Stub ? p.D("tfs") : c.tfTop, 1) } };
            foreach (var v in Levels(t, p)) l.Add(new ColumnPlate { Z = At(t.BotMin + v.lvl, LevelTf(t, p, v.beams), -1) });
            foreach (var r in l) { r.T = td; r.Leg = leg; r.Out = p.D(External ? "hr" : "pr"); }
            return l;
        }

        /// <summary>Web fin plates below the middle diaphragms (Pavel 2026-12-22): a middle diaphragm of a shallower beam stops the common fin
        /// plate of a deeper beam high up, so the deeper beam gets one more plate in every zone between two bottom diaphragms.
        /// Values for each plate (null: no room for two bolts).</summary>
        List<(int j, ParamSet q)> LowerFins(TubeMultiCtx t, ParamSet p)
        {
            var res = new List<(int, ParamSet)>();
            if (External || Stub || !p.B("fin2") || !t.Dy.Any(d => d > 0)) return res;
            var lv = Levels(t, p); double m = p.B("welds") ? p.D("kfd") : 0, td = p.D("td");
            for (int i = 1; i < lv.Count; i++)
                for (int j = 0; j < t.C.Count; j++)
                {
                    if (LevelOf(t, p, j) > lv[i].lvl - LevelTol) continue;   // the beam ends at this level or above it
                    var c = t.C[j]; double dz = Dz(t.C1, c);                 // heights of beam j from its own line
                    double hi = LevelInner(t, p, lv[i]) - td - m - dz;
                    double lo = Math.Max(LevelInner(t, p, lv[i - 1]) + m - dz, c.yBot + c.tfBot + c.r);
                    var q = ForBeam(t, p, j); q.Set("gap", q.D("pr") + RootGap(p));
                    double room = hi - lo, e1 = q.D("e1"), p1 = q.D("p1");
                    q.Set("rows", Math.Max(2, (int)Math.Ceiling((0.75 * room - 2 * e1) / p1 - 1e-9) + 1));
                    res.Add((j, room > 0 && TubeDiaphragm.FitFin(q, c.yTop, lo, hi, true) ? q : null));
                }
            return res;
        }
        int HaunchLeg(ParamSet p) => p.I("kfw") > 0 ? p.I("kfw") : (int)Detailing.DefaultLeg(HaunchTw(p));

        /// <summary>Beams that frame into the tube of c1 at the level of its beam (their depth overlaps), other than c1's beam;
        /// raw analysis only (no subtype rules). Used to find the beams of a TubeMulti and, in the one-sided tube subtypes,
        /// to warn that the diaphragms would clash.</summary>
        public static List<(Element beam, BeamColumnCtx c)> Neighbours(Document doc, BeamColumnCtx c1)
        {
            var res = new List<(Element, BeamColumnCtx)>();
            var bb = c1.Column.get_BoundingBox(null);
            if (bb == null) return res;
            var pad = new XYZ(1, 1, 0) * U.Ft(Pairs.ReachMm + 50);
            double z = c1.Pc.Z, h = U.Ft(Math.Max(c1.hb, 100) + 600);
            var box = new Outline(new XYZ(bb.Min.X, bb.Min.Y, z - h) - pad, new XYZ(bb.Max.X, bb.Max.Y, z + h) + pad);
            var near = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType()
                .WherePasses(new BoundingBoxIntersectsFilter(box)).Where(e => e.Id != c1.Beam.Id).ToList();
            foreach (var b in near)
            {
                BeamColumnCtx c;
                try { c = BeamColumnAnalysis.Analyze(doc, new List<Element> { c1.Column, b }); }
                catch (Exception) { continue; }
                double dz = U.Mm((c.Pc - c1.Pc).DotProduct(c1.Up));
                double top = dz + c.yTop, bot = dz + c.yBot;
                if (top <= c1.yBot + 1 || bot >= c1.yTop - 1) continue; // another level
                res.Add((b, c));
            }
            return res;
        }

        /// <summary>Plan overlap of the zones next to the tube: for beam j, along its axis u0..u1 from its face, across lo..hi.
        /// Neighbouring zones may touch, not overlap (0.5 mm). Returns the reason or null.</summary>
        static string PlanClash(TubeMultiCtx t, Func<int, (double u0, double u1, (double lo, double hi) v)> zone, string what = "Flanges")
        {
            var quads = new List<(double x, double y)[]>();
            for (int j = 0; j < t.C.Count; j++)
            {
                var c = t.C[j]; var (u0, u1, v) = zone(j);
                var O = -c.Oh; var R = c.Right;
                (double, double) P(double u, double r) { var q = c.Pc + O * U.Ft(u) + R * U.Ft(r); return (U.Mm(q.X), U.Mm(q.Y)); }
                const double e = 0.5;
                quads.Add(new[] { P(u0 + e, v.lo + e), P(u1 - e, v.lo + e), P(u1 - e, v.hi - e), P(u0 + e, v.hi - e) });
            }
            for (int a = 0; a < quads.Count; a++)
                for (int b = a + 1; b < quads.Count; b++)
                    if (Overlap(quads[a], quads[b]))
                        return $"{what} of beams {Ids.Value(t.Beams[a].Id)} and {Ids.Value(t.Beams[b].Id)} clash at the tube corner (plan view)";
            return null;
        }

        /// <summary>Two convex quadrilaterals overlap (separating axis test).</summary>
        internal static bool Overlap((double x, double y)[] p, (double x, double y)[] q)
        {
            foreach (var poly in new[] { p, q })
                for (int i = 0; i < poly.Length; i++)
                {
                    var a = poly[i]; var b = poly[(i + 1) % poly.Length];
                    double nx = b.y - a.y, ny = a.x - b.x;
                    double pMin = p.Min(s => s.x * nx + s.y * ny), pMax = p.Max(s => s.x * nx + s.y * ny);
                    double qMin = q.Min(s => s.x * nx + s.y * ny), qMax = q.Max(s => s.x * nx + s.y * ny);
                    if (pMax <= qMin || qMax <= pMin) return false;
                }
            return true;
        }

        /// <summary>Self test: copies of the beam on the other three sides of the tube (mirrored, and turned by ±90° round the
        /// tube centre), so all four sides are built.</summary>
        public IList<Element> TestMembers(Document doc, IList<Element> m)
        {
            if (m.Count != 2) return null;
            BeamColumnCtx c1;
            try { c1 = (BeamColumnCtx)Inner.Analyze(doc, m); } catch (OokException) { return null; }
            // other beams already at this level: they are the test case (copies would lie on top of them)
            if (Neighbours(doc, c1).Count > 0) return null;
            var (cx, cr) = TubeDiaphragm.Centre(c1);
            var centre = TubeDiaphragm.At(c1, cx, cr, 0);
            var res = new List<Element>(m);
            var ids = ElementTransformUtils.MirrorElements(doc, new List<ElementId> { m[1].Id }, Plane.CreateByNormalAndOrigin(c1.Oh, centre), true);
            if (ids != null && ids.Count > 0) res.Add(doc.GetElement(ids[0]));
            var axis = Line.CreateBound(centre, centre + c1.Up);
            foreach (var ang in new[] { Math.PI / 2, -Math.PI / 2 })
            {
                var copy = ElementTransformUtils.CopyElement(doc, m[1].Id, XYZ.Zero);
                if (copy == null || copy.Count == 0) continue;
                ElementTransformUtils.RotateElement(doc, copy.First(), axis, ang);
                res.Add(doc.GetElement(copy.First()));
            }
            doc.Regenerate();
            // (swapping test beam types to other framing families hung Revit in v69: types are no longer changed here;
            // beams of different depth are tested on beams drawn in the test model)
            return res.Count > 2 ? res : null;
        }

        // ---------------- values ----------------
        public ParamSet Defaults(Document doc, object ctx)
        {
            var t = (TubeMultiCtx)ctx;
            var p = Inner.Defaults(doc, t.C1);
            // weld legs: the smallest of all beams (a leg from a thicker flange is too big for a thinner one, kf ≤ 1.2·t)
            foreach (var cj in t.C.Skip(1))
            {
                ParamSet qj;
                try { qj = Inner.Defaults(doc, cj); } catch (Exception) { continue; }
                foreach (var kv in qj)
                    if (kv.Key.StartsWith("kf", StringComparison.Ordinal) && p.ContainsKey(kv.Key) && U.TryParse(kv.Value, out var v) && v < p.D(kv.Key)) p[kv.Key] = kv.Value;
            }
            if (t.Dy.Any(d => d > 0))
            {
                // beams of different depth: the fin plate / stub values must fit the shallowest beam
                var cMin = t.C.OrderBy(c => c.hb).First();
                if (cMin != t.C1) foreach (var kv in Inner.Defaults(doc, cMin)) if (kv.Key != "pr" && kv.Key != "hr" && !kv.Key.StartsWith("kf", StringComparison.Ordinal)) p[kv.Key] = kv.Value;
                p.Set("dHmax", 150); p.Set("hA", 25);
                if (Stub)
                {
                    // the stubs are long enough for the deepest haunch
                    double need = Enumerable.Range(0, t.C.Count).Max(j => t.Dy[j] > 0 ? HaunchLength(t.Dy[j], p) : 0) + p.D("pr") + RootGap(p) + 20;
                    if (p.D("Ls") < need) p.Set("Ls", Math.Ceiling(need / 10) * 10);
                }
                if (!Stub)
                {
                    p["tfH"] = U.F(Thick(t.C.Max(c => c.tfBot)));
                    p["twH"] = U.F(Thick(t.C.Max(c => c.tw)));
                    p.Set("fin2", true);
                }
            }
            if (!External)
            {
                // shared diaphragms (and the stub plates, one thickness for all): from the thickest flange and web of all beams
                double tfm = t.C.Max(c => Math.Max(c.tfTop, c.tfBot));
                if (Stub) { p["tfs"] = U.F(Thick(tfm)); p["tws"] = U.F(Thick(t.C.Max(c => c.tw))); tfm = p.D("tfs"); }
                else if (Enumerable.Range(0, t.C.Count).Any(j => HaunchOf(t, p, j) > 0)) tfm = Math.Max(tfm, p.D("tfH"));
                p["td"] = U.F(Thick(tfm + TubeDiaphragm.ExtraT));
                p.Set("kfd", Detailing.DefaultLeg(p.D("td"), t.C1.ColFaceTf));
                if (!Stub)
                {
                    // the common fin plate fits every beam between the top diaphragm and the highest bottom one
                    double m = p.D("kfd"), top = TubeDiaphragm.InnerDepth(p.D("td"), t.C.Max(c => c.tfTop)) + m;
                    double hi = t.C1.yTop - Math.Max(top, t.C.Max(c => c.tfTop + c.r));
                    double lo = Math.Max(Levels(t, p).Max(l => LevelInner(t, p, l)) + m, t.C.Max(c => Dz(t.C1, c) + c.yBot + c.tfBot + c.r));
                    TubeDiaphragm.FitFin(p, t.C1.yTop, lo, hi, false, 0.6 * t.C.Min(c => c.hb));
                }
            }
            if (External)
            {
                // S1m, C1m: the first bolt row clear of the butt welds of the arms to the ring (x = hr of each beam)
                Evaluate(ctx, p);
                int d = int.TryParse(p.S("fbolt", "M20").TrimStart('M', 'М'), out var dd) ? dd : 20;
                double e = 1.5 * Detailing.D0(d), gap = p.D("gap"), fp = p.D("fp"); int n = p.I("frows");
                var hrs = Enumerable.Range(0, t.C.Count).Select(j => ForBeam(t, p, j).D("hr")).Distinct().ToList();
                bool Clear(double feb) => hrs.All(hr => Enumerable.Range(0, Math.Max(1, n)).All(i => Math.Abs(gap + feb + i * fp - hr) >= e));
                double f0 = p.D("feb");
                for (double f = f0; f <= f0 + 300; f += 5) if (Clear(f)) { p.Set("feb", f); break; }
            }
            Evaluate(ctx, p);
            if (!External && t.C1.Round && (t.Lay?.Error != null || FlangeRoom(t) < Room))
            {
                // many beams: farther from the tube the edges of the diaphragm are long enough and the flanges stand apart
                double pr0 = p.D("pr"), best = 0; var wide = new ParamSet(p);
                for (double pr = Math.Ceiling(pr0 / 5) * 5; pr <= MaxFit; pr += 5)
                {
                    if (best > 0 && pr > MaxRoom) break;
                    wide.Set("pr", pr); Inner.Evaluate(t.C1, wide); PlanRound(t, wide);
                    if (t.Lay.Error != null) continue;
                    best = pr; if (FlangeRoom(t) >= Room) break;
                }
                if (best > pr0) { p.Set("pr", best); if (Stub && p.ContainsKey("Ls")) p.Set("Ls", p.D("Ls") + best - pr0); }
                Evaluate(ctx, p);
            }
            return p;
        }

        /// <summary>Clear distance that the defaults keep between the flanges of neighbouring beams at a round tube, mm: room to weld them (Pavel
        /// 2026-12-24; practice, not a norm). The projection grows for it up to MaxRoom, and up to MaxFit when the beams do not fit otherwise.</summary>
        const double Room = 100, MaxRoom = 150, MaxFit = 175;

        /// <summary>Round tube: shortest distance in plan between the flanges of two beams, both ending at their edge of the diaphragm.</summary>
        static double FlangeRoom(TubeMultiCtx t)
        {
            var q = new List<(double x, double y)[]>();
            for (int j = 0; j < t.C.Count; j++)
            {
                var c = t.C[j]; double u = t.Lay.D[j] - t.C1.ColRadius; var (lo, hi) = TubeDiaphragm.Flange(c);
                (double, double) P(double a, double b) { var x = c.Pc - c.Oh * U.Ft(a) + c.Right * U.Ft(b); return (U.Mm(x.X), U.Mm(x.Y)); }
                q.Add(new[] { P(u, lo), P(u + 400, lo), P(u + 400, hi), P(u, hi) });
            }
            double res = double.MaxValue;
            for (int a = 0; a < q.Count; a++)
                for (int b = 0; b < q.Count; b++)
                {
                    if (a == b) continue;
                    if (Overlap(q[a], q[b])) return 0;
                    foreach (var (x, y) in q[a])
                        for (int i = 0; i < 4; i++)
                        {
                            var (x1, y1) = q[b][i]; var (x2, y2) = q[b][(i + 1) % 4]; double dx = x2 - x1, dy = y2 - y1;
                            double k = Math.Max(0, Math.Min(1, ((x - x1) * dx + (y - y1) * dy) / (dx * dx + dy * dy)));
                            res = Math.Min(res, Math.Sqrt(Math.Pow(x - x1 - k * dx, 2) + Math.Pow(y - y1 - k * dy, 2)));
                        }
                }
            return res;
        }

        static double Thick(double min) => BeamColumnAnalysis.Thicknesses.Where(x => x >= min - 1e-9).DefaultIfEmpty(BeamColumnAnalysis.Thicknesses.Last()).First();

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var t = (TubeMultiCtx)ctx;
            var L = Inner.Fields(doc, t.C1);
            L.Insert(1, new FieldDef("Members", "info_beams", "Beams at this level", FieldKind.Info));
            if (t.Dy.Any(d => d > 0))
            {
                var th = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList();
                var H = new List<FieldDef>();
                if (!Stub) H.Add(new FieldDef("Haunch", "dHmax", "Depth difference for a diaphragm of its own (smaller: haunch)"));
                H.Add(new FieldDef("Haunch", "hA", "Haunch flange slope, max", FieldKind.Number, "°"));
                if (!Stub)
                {
                    H.Add(new FieldDef("Haunch", "tfH", "Haunch flange thickness", FieldKind.Choice) { Options = th });
                    H.Add(new FieldDef("Haunch", "twH", "Haunch web thickness", FieldKind.Choice) { Options = th });
                    H.Add(new FieldDef("Haunch", "fin2", "Fin plate of the deeper beam below a middle diaphragm", FieldKind.Bool));
                }
                H.Add(new FieldDef("Haunch", "info_haunch", "Beams of different depth", FieldKind.Info));
                L.InsertRange(2, H);
            }
            return L;
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var t = (TubeMultiCtx)ctx;
            var L = new List<Check>();
            if (External) foreach (var c in t.C) c.Node = c.Node ?? new TubeNode();
            for (int j = 0; j < t.C.Count; j++) t.C[j].Haunch = HaunchOf(t, p, j);
            if (t.C1.Round)
            {
                // round tube: the shared plate first (needs the flange plate length of the first beam), then every beam with
                // its own projection
                Inner.Evaluate(t.C1, p);
                PlanRound(t, p);
                if (t.Lay.Error != null) L.Add(new Check(Severity.Error, t.Lay.Error));
                var q1 = ForBeam(t, p, 0); q1.Set("rows", p.I("rows"));
                L.InsertRange(0, Inner.Evaluate(t.C1, q1));
                foreach (var kv in q1) if (kv.Key != Key) p[kv.Key] = kv.Value;
            }
            else L.InsertRange(0, Inner.Evaluate(t.C1, p));
            var seen = new HashSet<string>(L.Select(c => c.Text));
            // the first beam with rows of its own: the values in p stay those of the common plate
            bool more = OwnRows(t, p, 0) > p.I("rows");
            if (more) { L.RemoveAll(c => c.Text.Contains("nominal torsional restraint")); seen = new HashSet<string>(L.Select(c => c.Text)); }
            for (int j = more ? 0 : 1; j < t.C.Count; j++)
            {
                var q = ForBeam(t, p, j);
                int own = q.I("rows"); if (own > p.I("rows")) L.Add(new Check(Severity.Info, $"Beam {Ids.Value(t.Beams[j].Id)} is deeper than the others: {own} bolt rows instead of {p.I("rows")}"));
                foreach (var c in Inner.Evaluate(t.C[j], q).Where(c => c.Level == Severity.Warning || c.Level == Severity.Error))
                    if (seen.Add(c.Text)) L.Add(c.With("Beam " + Ids.Value(t.Beams[j].Id) + ": "));
            }
            p["info_beams"] = string.Join("\n", t.C.Select((c, j) => $"{BeamColumnAnalysis.TypeName(t.Beams[j])} ({Ids.Value(t.Beams[j].Id)}): h={U.F(c.hb)}, b={U.F(TubeDiaphragm.Flange(c).hi - TubeDiaphragm.Flange(c).lo)}, tf={U.F(c.tfTop)}"));
            // a deeper beam has a second fin plate below the middle diaphragm: together they hold the web over its depth
            if (LowerFins(t, p).Count > 0) L.RemoveAll(c => c.Text.Contains("nominal torsional restraint"));
            MultiChecks(t, p, L);
            TubeTop.Evaluate(L, t.C1, p, TopInner(t, p));
            if (!External)
            {
                var sizes = new List<string>();
                for (int j = 0; j < t.C.Count; j++)
                {
                    var c = t.C[j]; double root = RootGap(p);
                    sizes.Add(WeldButtFamily.Size(root, Stub ? p.D("tfs") : c.tfTop));
                    if (c.Haunch > 0) sizes.Add(WeldButtFamily.Size(root, HaunchGeo(c.Haunch, p, ForBeam(t, p, j).D("pr")).tfv));
                    else sizes.Add(WeldButtFamily.Size(root, Stub ? p.D("tfs") : c.tfBot));
                }
                p[WeldButtFamily.SizesKey] = string.Join(";", sizes.Distinct());
            }
            return L;
        }

        /// <summary>Round tube: the value that differs per beam (its distance to the diaphragm edge): ring width or projection.</summary>
        string Key => External ? "hr" : "pr";

        /// <summary>Values for beam j: round tube, its own projection / ring width from the plate plan.</summary>
        ParamSet ForBeam(TubeMultiCtx t, ParamSet p, int j)
        {
            var q = new ParamSet(p);
            if (t.Lay != null && t.Lay.Error == null)
                q.Set(t.External ? "hr" : "pr", Math.Round(t.Lay.D[j] - t.C1.ColRadius, 1));
            int own = OwnRows(t, p, j); if (own > p.I("rows")) q.Set("rows", own);
            return q;
        }

        /// <summary>The common fin plate suits the shallowest beam: under 0.6 of the depth of a deeper one, that beam gets more rows below the common ones,
        /// as in D2 (Pavel 2026-12-25). With a diaphragm between the beam bottoms the lower fin plate does this (LowerFins).</summary>
        int OwnRows(TubeMultiCtx t, ParamSet p, int j)
        {
            int n = p.I("rows"); if (External || Stub || !t.Dy.Any(d => d > 0) || t.Dy[j] > 0) return n;
            var c = t.C[j]; double p1 = p.D("p1"), H = 2 * p.D("e1") + (n - 1) * p1; if (p1 <= 0 || H >= 0.6 * c.hb) return n;
            var lv = Levels(t, p); if (lv.Count != 1) return n;
            double lo = Math.Max(LevelInner(t, p, lv[0]) + (p.B("welds") ? p.D("kfd") : 0) - Dz(t.C1, c), c.yBot + c.tfBot + c.r);
            while (H < BeamColumnAnalysis.WebPlateDepth * c.hb && c.yTop - p.D("top") - H - p1 >= lo - 1e-6 && n < 14) { n++; H += p1; }
            return n;
        }

        /// <summary>Round tube: plans the shared plate (turn, size, chamfers) for the current values.</summary>
        void PlanRound(TubeMultiCtx t, ParamSet p)
        {
            double R = t.C1.ColRadius, fB = p.D("fB"), Lp = p.D("fL");
            t.External = External;
            t.Lay = RoundLayout.Plan(t.C, R, p.D(Key), (j, D) =>
            {
                var c = t.C[j]; double m = TubeDiaphragm.RoundCentre(c);
                if (External)
                {
                    double wc = BeamColumnAnalysis.WebCenterRight(c);
                    var (hl, hh) = TubeDiaphragm.RoundArmHalf(c, D - R, Lp, wc - fB / 2, wc + fB / 2);
                    return (Math.Min(-hl, wc - fB / 2 - m), Math.Max(hh, wc + fB / 2 - m));
                }
                var (fl, fh) = TubeDiaphragm.Flange(c);
                return (fl - m, fh - m);
            }, External);
            p.Set("poly", t.Lay.PlaneCuts > 0);
        }

        /// <summary>Checks of the joint as a whole: zones of neighbouring beams in plan, bolts clear of the arm butt welds.</summary>
        void MultiChecks(TubeMultiCtx t, ParamSet p, List<Check> L)
        {
            // beam flanges at their real distance from the tube
            double gap = Stub ? p.D("pr") : p.D("gap");
            string clash = PlanClash(t, j => (gap, gap + 400, TubeDiaphragm.Flange(t.C[j])));
            L.Add(clash == null ? new Check(Severity.Ok, "Beams clear of each other at the tube corners") : new Check(Severity.Error, clash));
            if (External)
            {
                double hr = p.D("hr"), Lp = p.D("fL"), fB = p.D("fB");
                (double, double, (double, double)) Arm(int j)
                {
                    var c = t.C[j]; double wc = BeamColumnAnalysis.WebCenterRight(c);
                    double hj = ForBeam(t, p, j).D("hr");
                    return (hj, Lp, TubeDiaphragm.ArmBase(c, hj, Lp, wc - fB / 2, wc + fB / 2));
                }
                string pc = PlanClash(t, Arm, "Flange plates (diaphragm arms)");
                L.Add(pc == null ? new Check(Severity.Ok, "Diaphragm arms clear of each other") : new Check(Severity.Error, pc));
                // bolt rows clear of the butt weld of the arm to the ring (x = hr of the beam)
                int d = int.TryParse(p.S("fbolt", "M20").TrimStart('M', 'М'), out var dd) ? dd : 20;
                int n = p.I("frows"); double x0 = p.D("gap") + p.D("feb"), fp = p.D("fp");
                double e = Enumerable.Range(0, t.C.Count).Select(j => ForBeam(t, p, j).D("hr"))
                    .Min(hj => Enumerable.Range(0, Math.Max(1, n)).Select(i => Math.Abs(x0 + i * fp - hj)).Min());
                Detailing.EdgeMin(L, "Bolt row to the butt weld of the arm to the ring", e, d, Detailing.Rolled);
                if (t.Lay?.Error == null && t.Lay != null && t.Lay.D.Any(x => x > R0(t) + hr + 0.5))
                    L.Add(new Check(Severity.Info, $"The arms start {U.F(t.Lay.H - R0(t))} from the tube: the ring is enlarged so that every beam has a straight edge"));
                L.Add(new Check(Severity.Info, "External ring: central ring plate round the tube and one arm per beam, butt welded to the ring in the shop (full penetration; not modelled as a weld)"));
            }
            else
            {
                // through diaphragms: centred on the thickest flange
                double tfMax = t.C.Max(c => Math.Max(c.tfTop, c.tfBot)), tfMin = t.C.Min(c => Math.Min(c.tfTop, c.tfBot));
                if (!Stub && tfMax - tfMin > 0.5)
                {
                    L.Add(new Check(Severity.Info, $"Beam flanges {U.F(tfMin)}…{U.F(tfMax)}: the diaphragms are centred on the thickest flange"));
                    // the fin plates stay between the shared diaphragms (set by the thickest flanges) and clear of their welds
                    double m = p.B("welds") ? p.D("kfd") : 0, top = p.D("top"), H = p.D("H");
                    double tT = TubeDiaphragm.InnerDepth(p.D("td"), t.C.Max(c => c.tfTop)), tB = TubeDiaphragm.InnerDepth(p.D("td"), t.C.Max(c => c.tfBot));
                    for (int j = 0; j < t.C.Count; j++)
                    {
                        var c = t.C[j]; string id = Ids.Value(t.Beams[j].Id).ToString();
                        if (c.tfTop < t.C.Max(x => x.tfTop) - 0.5) L.Add(Check.Rule(top - tT >= m - 1e-6, Severity.Error, $"Beam {id}: fin plate clears the top diaphragm: {U.F(top - tT)} ≥ {U.F(m)}"));
                        double below = (c.yTop - top - H) - (c.yBot + tB);
                        if (c.tfBot < t.C.Max(x => x.tfBot) - 0.5 && t.Dy[j] == 0) L.Add(Check.Rule(below >= m - 1e-6, Severity.Error, $"Beam {id}: fin plate clears the bottom diaphragm: {U.F(below)} ≥ {U.F(m)}"));
                    }
                }
                L.Add(new Check(Severity.Info, "One through diaphragm per level for all beams, corners cut clear of the beam flanges"));
            }
            if (t.Dy.Any(d => d > 0)) DepthChecks(t, p, L);
        }

        static double R0(TubeMultiCtx t) => t.C1.ColRadius;

        /// <summary>Beams of different depth: haunches (slope, room on the stub) and the distance between bottom diaphragms.</summary>
        void DepthChecks(TubeMultiCtx t, ParamSet p, List<Check> L)
        {
            double hA = p.D("hA"), dH = p.D("dHmax"), tf = HaunchTf(p), tw = HaunchTw(p);
            var info = new List<string>();
            L.Add(Check.Rule(hA >= 10 && hA <= 45, Severity.Error, $"Haunch flange slope {U.F(hA)}° within 10…45° (usual about 20–30°)"));
            if (!Stub) L.Add(Check.Rule(dH >= 100, Severity.Warning, $"Diaphragms of their own from {U.F(dH)} mm ≥ 100 (room to weld the tube between two diaphragms)"));
            for (int j = 0; j < t.C.Count; j++)
            {
                if (t.Dy[j] <= 0) continue;
                var c = t.C[j]; string id = Ids.Value(t.Beams[j].Id).ToString();
                if (Haunched(t, p, j))
                {
                    double hj = HaunchOf(t, p, j), Lh = HaunchLength(hj, p), hw = hj - tf;
                    info.Add($"{id}: haunch {U.F(hj)} × {U.F(Lh)}" + (LevelOf(t, p, j) > 0 ? $", bottom diaphragm +{U.F(LevelOf(t, p, j))}" : ""));
                    L.Add(Check.Rule(hw >= 20, Severity.Error, $"Beam {id}: haunch web {U.F(hw)} ≥ 20 (depth difference {U.F(hj)} − haunch flange {U.F(tf)})"));
                    if (!Stub) L.Add(Check.Rule(tf >= c.tfBot - 1e-6, Severity.Warning, $"Beam {id}: haunch flange t = {U.F(tf)} ≥ beam flange t = {U.F(c.tfBot)}"));
                    L.Add(Check.Rule(tw >= c.tw - 1e-6, Severity.Warning, $"Beam {id}: haunch web t = {U.F(tw)} ≥ beam web t = {U.F(c.tw)}"));
                    if (Stub)
                    {
                        double room = p.D("Ls") - ForBeam(t, p, j).D("pr") - RootGap(p) - 20;
                        L.Add(Check.Rule(Lh <= room + 1e-6, Severity.Error, $"Beam {id}: haunch {U.F(Lh)} fits on the stub ({U.F(room)}): longer stub or steeper haunch"));
                    }
                }
                else info.Add($"{id}: own bottom diaphragm, +{U.F(t.Dy[j])}");
            }
            var lv = Levels(t, p);
            if (!Stub && lv.Count > 1 && p.ContainsKey("top") && p.ContainsKey("H"))
            {
                // fin plates of the deeper beams pass a bottom diaphragm of a shallower beam: they must stay above it
                double finBot = t.C1.yTop - p.D("top") - p.D("H"), m = p.B("welds") ? p.D("kfd") : 0;
                foreach (var (lvl, bs) in lv.Skip(1))
                {
                    double dTop = LevelInner(t, p, (lvl, bs));
                    L.Add(Check.Rule(finBot - dTop >= m - 1e-6, Severity.Error, $"Fin plates clear the bottom diaphragm {U.F(lvl)} mm higher: {U.F(finBot - dTop)} ≥ {U.F(m)} (shorter fin plate)"));
                }
            }
            var lowSeen = new HashSet<string>();
            foreach (var (j, q) in LowerFins(t, p))
            {
                string id = Ids.Value(t.Beams[j].Id).ToString();
                if (q == null) { L.Add(new Check(Severity.Info, $"Beam {id}: no room for a fin plate below the middle diaphragm")); continue; }
                foreach (var k in ((WeldedBeam)Inner).EvaluateFin(t.C[j], q).Where(k => k.Level == Severity.Error || k.Level == Severity.Warning))
                    if (!k.Text.Contains("Plate length") && lowSeen.Add(id + k.Text)) L.Add(k.With($"Beam {id}, lower fin plate: "));
                info.Add($"{id}: lower fin plate {q.S("info_H")} × {q.S("tp")}, {q.S("rows")} × {q.S("bolt")}");
            }
            for (int i = 1; i < lv.Count; i++)
                L.Add(Check.Rule(lv[i].lvl - lv[i - 1].lvl >= dH - 1e-6, Severity.Error, $"Distance between bottom diaphragms {U.F(lv[i].lvl - lv[i - 1].lvl)} ≥ {U.F(dH)}"));
            if (p.B("welds")) Detailing.FilletWeld(L, "Haunch web weld", HaunchLeg(p), tw, Math.Min(tf, t.C.Min(c => c.tfBot)), 100);
            L.Add(new Check(Severity.Info, "Beams of different depth: tops at one level, one top diaphragm; a shallower beam gets a haunch down to the lowest bottom diaphragm (shop welded" + (Stub ? " to the stub" : " to the beam") + "), or with a large difference a bottom diaphragm of its own"));
            p["info_haunch"] = string.Join("\n", info);
        }

        public void Prepare(Document doc, ParamSet p) { Inner.Prepare(doc, p); if (p.B("poly")) CutterFamily.Ensure(doc); }

        // ---------------- build ----------------
        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var t = (TubeMultiCtx)ctx;
            Evaluate(ctx, p);
            var notes = new List<string>();
            foreach (var c in t.C) c.Node = new TubeNode();
            TubeTop.Fit(doc, t.C1, p, TopInner(t, p), rec);
            if (External) BuildCentralRings(doc, t, p, rec, notes);
            else BuildThrough(doc, t, p, rec, notes);
            Element main = null;
            for (int j = 0; j < t.C.Count; j++)
            {
                if (j == 0) { main = Inner.Build(doc, t.C1, ForBeam(t, p, 0), rec); continue; }
                var q = ForBeam(t, p, j);
                string pre = "b" + (j + 1) + ".";
                var rj = new ConnectionRecord { Id = rec.Id, Kind = rec.Kind, Params = q, Members = new List<ElementId> { t.C1.Column.Id, t.Beams[j].Id } };
                foreach (var kv in rec.State.Where(kv => kv.Key.StartsWith(pre, StringComparison.Ordinal))) rj.State[kv.Key.Substring(pre.Length)] = kv.Value; // rebuild: original state of the beam
                Inner.Build(doc, t.C[j], q, rj);
                rec.Parts.AddRange(rj.Parts);
                foreach (var kv in rj.State) rec.State[pre + kv.Key] = kv.Value;
                if (!rec.Members.Contains(t.Beams[j].Id)) rec.Members.Add(t.Beams[j].Id);
            }
            if (External)
            {
                // arms butt welded to the central ring: one shipping piece with the column
                var pairs = new List<string>();
                foreach (var c in t.C)
                {
                    if (c.Node.Top != null && c.Node.ArmTop != null) pairs.Add(Ids.Value(c.Node.Top.Id) + "," + Ids.Value(c.Node.ArmTop.Id));
                    if (c.Node.Bot != null && c.Node.ArmBot != null) pairs.Add(Ids.Value(c.Node.Bot.Id) + "," + Ids.Value(c.Node.ArmBot.Id));
                }
                rec.State[Marks.JointsKey] = string.Join(";", pairs);
            }
            foreach (var (j, q) in LowerFins(t, p))
            {
                if (q == null) continue;
                string pre = "b" + (j + 1) + ".";
                var rj = new ConnectionRecord { Id = rec.Id, Kind = rec.Kind, Params = q, Members = new List<ElementId> { t.C1.Column.Id, t.Beams[j].Id } };
                // the beam is trimmed already: its original state goes in, so it is not stored again
                foreach (var kv in rec.State) if (j == 0) rj.State[kv.Key] = kv.Value; else if (kv.Key.StartsWith(pre, StringComparison.Ordinal)) rj.State[kv.Key.Substring(pre.Length)] = kv.Value;
                int nw = Flow.Warnings.Count;
                ((WeldedBeam)Inner).BuildFin(doc, t.C[j], q, rj);
                for (int k = Flow.Warnings.Count - 1; k >= nw; k--) if (Flow.Warnings.IndexOf(Flow.Warnings[k]) < k) Flow.Warnings.RemoveAt(k);   // the same note as from the first plate
                rec.Parts.AddRange(rj.Parts);
            }
            for (int j = 0; j < t.C.Count; j++)
                if (t.C[j].Haunch > 0) BuildHaunch(doc, t, p, j, rec, notes);
            if (notes.Count > 0) Flow.Warnings.Add("Some parts were not created: " + notes.First());
            return main;
        }

        static double Up(XYZ n, BeamColumnCtx c) => n.DotProduct(c.V) > 0 ? 1 : -1;

        /// <summary>Through diaphragms (S2m/3м, C2m/3м): one plate per level for all beams, the column cut by it, welded to the
        /// tube all round on both faces (beam side: clear of the stub webs).</summary>
        void BuildThrough(Document doc, TubeMultiCtx t, ParamSet p, ConnectionRecord rec, List<string> notes)
        {
            var c1 = t.C1;
            double pr = p.D("pr"), td = p.D("td"), tfs = p.D("tfs");
            bool welds = p.B("welds"); int kfd = p.I("kfd");
            // top: one diaphragm for all; bottom: one per level (beams of different depth), haunched beams on the lowest
            var levels = new List<(double yIn, XYZ n, List<int> beams)> { (TopInner(t, p), c1.V, Enumerable.Range(0, t.C.Count).ToList()) };
            foreach (var l in Levels(t, p)) levels.Add((LevelInner(t, p, l), -c1.V, l.beams));
            foreach (var (yIn, n, onLevel) in levels)
            {
                FamilyInstance pl; bool onEnd = n.DotProduct(c1.V) > 0 && p.B(TubeTop.Key);
                try
                {
                    if (c1.Round)
                    {
                        if (t.Lay?.Error != null) throw new OokException(t.Lay.Error);
                        var cR = t.C[t.Lay.Ref];
                        pl = t.Lay.Build(doc, cR, yIn + U.Mm((c1.Pc - cR.Pc).DotProduct(c1.Up)), n, td, false, notes, onEnd);
                    }
                    else
                    {
                        var (lo, hi) = TubeDiaphragm.Across(c1);
                        pl = TubeDiaphragm.Plate(doc, c1, -c1.ColDepthN - pr, pr, lo - pr, hi + pr, yIn, n, td, true);
                        doc.Regenerate();
                        TubeDiaphragm.CutThroughCorners(doc, c1, pl, pr, yIn, n, td, welds ? kfd : 0, onLevel.Select(j => t.C[j]), notes);
                        if (onEnd) pl.As(PartRole.Cap); else TubeDiaphragm.CutOrHole(doc, c1, pl, td);
                    }
                }
                catch (Exception ex) { Log.Write("Through diaphragm: " + ex); notes.Add("diaphragm: " + ex.Message); continue; }
                rec.Parts.Add(pl.Id);
                foreach (int j in onLevel) { var c = t.C[j]; if (n.DotProduct(c1.V) > 0) c.Node.Top = pl; else c.Node.Bot = pl; }
                if (!welds) continue;
                double up = Up(n, c1);
                // stub webs: the tube welds on the beam side stop short of them (no overlap with the web welds)
                var webs = new List<(int wall, BeamColumnCtx c, double a, double b)>();
                if (Stub)
                {
                    double tws = p.D("tws"), rr = Math.Max(Math.Max(p.D("kff"), p.D("kfw")), kfd) + 1;
                    foreach (int j in onLevel)
                    {
                        double wc = BeamColumnAnalysis.WebCenterRight(t.C[j]);
                        webs.Add((t.Wall[j], t.C[j], wc - tws / 2 - rr, wc + tws / 2 + rr));
                    }
                }
                if (c1.Round)
                {
                    if (!onEnd) TubeDiaphragm.RoundWeldsAngles(doc, c1, yIn + up * td, n, pl, kfd, new List<(double, double)>(), rec);
                    var gaps = webs.Select(w => { double f = TubeDiaphragm.AngleOf(c1, w.c); double a = TubeDiaphragm.AngleAt(w.c, w.a), b = TubeDiaphragm.AngleAt(w.c, w.b); return (f + Math.Min(a, b), f + Math.Max(a, b)); }).ToList();
                    TubeDiaphragm.RoundWeldsAngles(doc, c1, yIn, -n, pl, kfd, gaps, rec);
                }
                else
                {
                    if (!onEnd) TubeDiaphragm.RingWeldsWalls(doc, c1, yIn + up * td, n, w => pl, kfd, true, null, rec, notes);
                    TubeDiaphragm.RingWeldsWalls(doc, c1, yIn, -n, w => pl, kfd, true, w => WallGaps(c1, webs.Where(g => g.wall == w)), rec, notes);
                }
            }
        }

        /// <summary>Ranges across the beams (their own r) as ranges along the walls in the frame of c1 (walls 0/1: r, 2/3: x).</summary>
        static IList<(double, double)> WallGaps(BeamColumnCtx c1, IEnumerable<(int wall, BeamColumnCtx c, double a, double b)> webs)
        {
            var res = new List<(double, double)>();
            foreach (var (wall, c, a, b) in webs)
            {
                var (xa, ra) = TubeDiaphragm.InFrame(c1, TubeDiaphragm.At(c, 0, a, 0));
                var (xb, rb) = TubeDiaphragm.InFrame(c1, TubeDiaphragm.At(c, 0, b, 0));
                res.Add(wall <= 1 ? (Math.Min(ra, rb), Math.Max(ra, rb)) : (Math.Min(xa, xb), Math.Max(xa, xb)));
            }
            return res;
        }

        /// <summary>S1m, C1m, before the beams: the central ring plate per level (square round the tube, chamfered toward an octagon
        /// except where the arms join it, the hole cut by the column) and its welds to the tube.</summary>
        void BuildCentralRings(Document doc, TubeMultiCtx t, ParamSet p, ConnectionRecord rec, List<string> notes)
        {
            var c1 = t.C1;
            double hr = p.D("hr"), ft = p.D("ft"), fB = p.D("fB"), Lp = p.D("fL"), gap = p.D("gap");
            bool welds = p.B("welds"); int kfp = p.I("kfp");
            foreach (var (y, n) in new[] { (c1.yTop, c1.V), (c1.yBot, -c1.V) })
            {
                FamilyInstance ring; bool onEnd = n.DotProduct(c1.V) > 0 && p.B(TubeTop.Key);
                try
                {
                    if (t.Lay?.Error != null) throw new OokException(t.Lay.Error);
                    if (!c1.Round)
                        ring = TubeDiaphragm.RingSquareCentral(doc, c1, y, n, ft, hr, t.C.Select(c => { double wc = BeamColumnAnalysis.WebCenterRight(c); var (a, b) = TubeDiaphragm.ArmBase(c, hr, Lp, wc - fB / 2, wc + fB / 2); return (c, a, b); }), notes, onEnd);
                    else
                    {
                        var cR = t.C[t.Lay.Ref];
                        ring = t.Lay.Build(doc, cR, y + U.Mm((c1.Pc - cR.Pc).DotProduct(c1.Up)), n, ft, true, notes, onEnd);
                    }
                }
                catch (Exception ex) { Log.Write("Diaphragm ring: " + ex); notes.Add("diaphragm ring: " + ex.Message); continue; }
                rec.Parts.Add(ring.Id);
                foreach (var c in t.C) { if (n.DotProduct(c1.V) > 0) c.Node.Top = ring; else c.Node.Bot = ring; }
                if (!welds) continue;
                if (!c1.Round)
                {
                    if (!onEnd) TubeDiaphragm.RingWeldsWalls(doc, c1, y + Up(n, c1) * ft, n, w => ring, kfp, true, null, rec, notes);
                    // beam side: in front of a beam only if the weld fits in the gap to the beam end
                    TubeDiaphragm.RingWeldsWalls(doc, c1, y, -n, w => t.Wall.Contains(w) && kfp >= gap ? null : ring, kfp, true, null, rec, notes);
                    continue;
                }
                if (!onEnd) TubeDiaphragm.RoundWeldsAngles(doc, c1, y + Up(n, c1) * ft, n, ring, kfp, new List<(double, double)>(), rec);
                // beam side face: left out in front of each beam where the weld would reach the beam end (as C1)
                var gaps = new List<(double, double)>();
                double dl = kfp - gap, R0 = c1.ColRadius;
                if (dl > 0)
                    foreach (var c in t.C)
                    {
                        double am = Math.Sqrt(Math.Max(0, R0 * R0 - (R0 - dl) * (R0 - dl))), m0 = TubeDiaphragm.RoundCentre(c), wc = BeamColumnAnalysis.WebCenterRight(c);
                        double a1 = Math.Max(m0 - am, wc - fB / 2), a2 = Math.Min(m0 + am, wc + fB / 2);
                        if (a2 <= a1) continue;
                        double f = TubeDiaphragm.AngleOf(c1, c), g1 = TubeDiaphragm.AngleAt(c, a1), g2 = TubeDiaphragm.AngleAt(c, a2);
                        gaps.Add((f + Math.Min(g1, g2), f + Math.Max(g1, g2)));
                    }
                TubeDiaphragm.RoundWeldsAngles(doc, c1, y, -n, ring, kfp, gaps, rec);
            }
        }

        /// <summary>Haunch under beam j (welded beam) or under its stub, down to the shared bottom diaphragm: a web plate in the
        /// web plane, cut on the slope, and a flange plate on the slope welded to the diaphragm edge (as R5). Stub: the stub
        /// flange starts at the diaphragm edge, so the web is carried down to the diaphragm between the tube and that edge.</summary>
        void BuildHaunch(Document doc, TubeMultiCtx t, ParamSet p, int j, ConnectionRecord rec, List<string> notes)
        {
            var c = t.C[j]; var q = ForBeam(t, p, j);
            double dy = c.Haunch, tf = HaunchTf(p), tw = HaunchTw(p), pr = q.D("pr"), root = RootGap(p);
            var (Lh, tfv, hw) = HaunchGeo(dy, p, pr);
            bool welds = p.B("welds"), site = !Stub && p.S("weldTypeB") == "Site";
            double xf = pr + root;                                         // haunch start: the end of the beam / stub flange, a root gap off the diaphragm edge
            double xw = Stub ? Ook.Steel.BeamColumn.StubSplice.WebStart(c, tw) : xf;
            double yR = c.yBot, yD = c.yBot - dy;                          // beam (stub) underside, lowest bottom
            if (hw < 5) { notes.Add("haunch: depth difference too small for the haunch flange"); return; }
            var Nx = -c.O; var Up = c.V; var Uv = c.Right;
            double webC = BeamColumnAnalysis.WebCenterRight(c);
            var (fl, fh) = TubeDiaphragm.Flange(c);
            Element Add(Func<Element> make, string what)
            {
                try { var e = make(); rec.Parts.Add(e.Id); return e; }
                catch (Exception ex) { Log.Write("Haunch " + what + ": " + ex); notes.Add("haunch " + what + ": " + ex.Message); return null; }
            }
            // web: from xf (stub: from the tube, its part before xf from the stub web bottom) to xf + Lh, cut on the slope
            var fw = new LocalFrame { O = TubeDiaphragm.At(c, xf, webC - tw / 2, yR), U = Nx, V = -Up, N = Uv };
            var web = Add(() => Place.Plate(doc, c.Beam, fw, Lh, hw, tw, fw.P(Lh / 2, hw / 2, 0)).As(PartRole.Haunch), "web");
            if (web is FamilyInstance wi) try { Place.Chamfer(doc, wi, fw.P(Lh, hw, tw / 2), Nx, Lh, hw); } catch (Exception ex) { notes.Add("haunch web cut: " + ex.Message); }
            Element ext = null;
            double yBotE = LevelInner(t, p, Levels(t, p).First(l => l.beams.Contains(j))) - Dz(t.C1, c);   // top face of the diaphragm under the haunch
            if (Stub && xf - xw > 1)
            {
                // between the tube and the diaphragm edge: no stub flange there, the web goes on from the stub web down to the diaphragm
                double yTopE = yR + p.D("tfs");
                var fe = new LocalFrame { O = TubeDiaphragm.At(c, xw, webC - tw / 2, yTopE), U = Nx, V = -Up, N = Uv };
                ext = Add(() => Place.Plate(doc, c.Beam, fe, xf - xw, yTopE - yBotE, tw, fe.P((xf - xw) / 2, (yTopE - yBotE) / 2, 0)).As(PartRole.Haunch), "web at the tube");
            }
            doc.Regenerate();
            // flange on the slope, outside the web, from (xf, bottom of the web) to (xf + Lh, beam underside)
            var C = TubeDiaphragm.At(c, xf, webC, yR - hw); var B = TubeDiaphragm.At(c, xf + Lh, webC, yR);
            var Uf = (B - C).Normalize();
            var Nf = Uv.CrossProduct(Uf).Normalize(); if (Nf.DotProduct(Up) > 0) Nf = -Nf;
            double Lf = U.Mm((B - C).GetLength());
            var ff = new LocalFrame { O = C + Uv * U.Ft(fl - webC), U = Uf, V = Uv, N = Nf };
            Element fla = web == null ? null : Add(() => Place.Plate(doc, web, ff, Lf, fh - fl, tf, ff.P(Lf / 2, (fh - fl) / 2, 0)).As(PartRole.Haunch), "flange");
            doc.Regenerate();
            if (!welds) return;
            void Weld(Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double len, int leg, bool st)
            {
                if (host == null || len < 10) return;
                try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, len, leg, st).Id); }
                catch (Exception ex) { Log.Write("Haunch weld: " + ex.Message); notes.Add(ex.Message); }
            }
            // haunch flange to the diaphragm edge (outer side), web to the beam (stub) flange along the beam, both sides
            if (c.Node.Bot != null) TubeDiaphragm.FlangeToDiaphragm(doc, c, c.Node.Bot, yD, -Up, pr, fl, fh, root, tfv, site, rec, notes);
            int kw = HaunchLeg(p);
            if (fla != null)
                try { HaunchedEndPlate.FlangeToBeam(doc, c.Beam, B + Uv * U.Ft(fl - webC), Uv, -Up, Nx, Uf, tf, fh - fl, (int)Detailing.DefaultLeg(tf, Stub ? tf : c.tfBot), false, rec); }
                catch (Exception ex) { Log.Write("Haunch flange to the beam: " + ex.Message); notes.Add(ex.Message); }
            if (web != null && fla != null) HaunchedEndPlate.WebToFlange(doc, web, C, B, Nx, Uv, tw / 2, kw * hw / Lh + 1, kw, false, rec, notes);
            foreach (var sd in new[] { -1, 1 })
            {
                var face = Uv * U.Ft(sd * tw / 2);
                Weld(web, TubeDiaphragm.At(c, xf, webC, yR) + face, Nx, Uv * sd, -Up, Lh - kw * Lh / Math.Max(1, hw) - 1, kw, false);
                if (ext == null) continue;
                // stub: the web at the tube to the diaphragm (top face) and to the tube
                double yTopE = yR + p.D("tfs"), rr = Math.Max(kw, p.I("kfd")) + 1;
                Weld(c.Node.Bot, TubeDiaphragm.At(c, xw + rr, webC, yBotE) + face, Nx, Up, Uv * sd, pr - xw - rr, kw, false);
                if (c.Round) Weld(ext, TubeDiaphragm.At(c, xw, webC, yBotE + rr) + face, Up, Uv * sd, Nx, yTopE - yBotE - 2 * rr, kw, false);
                else Weld(c.Column, TubeDiaphragm.At(c, 0, webC, yBotE + rr) + face, Up, Nx, Uv * sd, yTopE - yBotE - 2 * rr, kw, false);
            }
        }

        public void Restore(Document doc, ConnectionRecord rec)
        {
            BeamColumnAnalysis.UncutColumn(doc, rec);
            Inner.Restore(doc, rec);
            for (int i = 2; i < rec.Members.Count; i++)
            {
                string pre = "b" + i + ".";
                var ri = new ConnectionRecord { Id = rec.Id, Kind = rec.Kind, Members = new List<ElementId> { rec.Members[0], rec.Members[i] } };
                foreach (var kv in rec.State.Where(kv => kv.Key.StartsWith(pre, StringComparison.Ordinal))) ri.State[kv.Key.Substring(pre.Length)] = kv.Value;
                Inner.Restore(doc, ri);
            }
        }
    }

    // ---------------- the six subtypes ----------------
    /// <summary>S1m: S1 (external diaphragms, bolted flange plates) with beams on 2–4 sides of a square tube.</summary>
    public class ExternalDiaphragmsMulti : TubeMulti
    {
        static readonly ExternalDiaphragms _inner = new ExternalDiaphragms();
        protected override IConnectionType Inner => _inner;
        protected override bool External => true;
        public override string Kind => "BeamColumn.TubeExternalDiaphragmsMulti";
        public override string Title => "Beams on 2–4 sides, external diaphragms, bolted flange plates (square tube)";
        public override string Description => "Rigid. One connection for all beams at the level: a central ring round the tube with one tapered arm per beam (butt welded in the shop), bolted to the beam flanges; webs on fin plates.";
        public override Sketch Preview => MultiSketch.Plan(false, MultiSketch.Kind.External);
    }

    /// <summary>S2m: S2 (beams welded to through diaphragms) with beams on 2–4 sides of a square tube.</summary>
    public class WeldedBeamTubeMulti : TubeMulti
    {
        static readonly WeldedBeamTube _inner = new WeldedBeamTube();
        protected override IConnectionType Inner => _inner;
        protected override bool External => false;
        public override string Kind => "BeamColumn.TubeThroughDiaphragmsMulti";
        public override string Title => "Beams on 2–4 sides, welded to through diaphragms (square tube)";
        public override string Description => "Rigid. One connection for all beams at the level: one diaphragm per level through the tube; beam flanges welded to it, webs bolted to fin plates.";
        public override Sketch Preview => MultiSketch.Plan(false, MultiSketch.Kind.Through);
    }

    /// <summary>S3m: S3 (stubs on through diaphragms, end plate splices) with beams on 2–4 sides of a square tube.</summary>
    public class StubSpliceTubeMulti : TubeMulti
    {
        static readonly StubSpliceTube _inner = new StubSpliceTube { MaxSlope = 0.5 };
        protected override IConnectionType Inner => _inner;
        protected override bool External => false;
        protected override bool Stub => true;
        public override string Kind => "BeamColumn.TubeStubSpliceMulti";
        public override string Title => "Beams on 2–4 sides, stubs on through diaphragms, end plate splices (square tube)";
        public override string Description => "Rigid. One connection for all beams at the level: one diaphragm per level through the tube, a stub on every side welded in the shop; beams bolted to the stubs on site.";
        public override Sketch Preview => MultiSketch.Plan(false, MultiSketch.Kind.Stub);
    }

    /// <summary>C1m: C1 (external ring, bolted flange plates) with beams on 2–4 sides of a round tube.</summary>
    public class ExternalRingRoundMulti : TubeMulti
    {
        static readonly ExternalRingRound _inner = new ExternalRingRound();
        protected override IConnectionType Inner => _inner;
        protected override bool External => true;
        public override string Kind => "BeamColumn.RoundExternalRingMulti";
        public override string Title => "Beams on 2–4 sides, external ring, bolted flange plates (round tube)";
        public override string Description => "Rigid. One connection for all beams at the level: a central ring round the tube with one tapered arm per beam (butt welded in the shop), bolted to the beam flanges; webs on fin plates.";
        public override Sketch Preview => MultiSketch.Plan(true, MultiSketch.Kind.External);
    }

    /// <summary>C2m: C2 (beams welded to through diaphragms) with beams on 2–4 sides of a round tube.</summary>
    public class WeldedBeamRoundMulti : TubeMulti
    {
        static readonly WeldedBeamRound _inner = new WeldedBeamRound();
        protected override IConnectionType Inner => _inner;
        protected override bool External => false;
        protected override int MaxBeams => 6;
        public override string Kind => "BeamColumn.RoundThroughDiaphragmsMulti";
        public override string Title => "Beams on 2–6 sides, welded to through diaphragms (round tube)";
        public override string Description => "Rigid. One connection for all beams at the level: one diaphragm per level through the tube; beam flanges welded to it, webs bolted to fin plates.";
        public override Sketch Preview => MultiSketch.Plan(true, MultiSketch.Kind.Through);
    }

    /// <summary>C3m: C3 (stubs on through diaphragms, end plate splices) with beams on 2–4 sides of a round tube.</summary>
    public class StubSpliceRoundMulti : TubeMulti
    {
        static readonly StubSpliceRound _inner = new StubSpliceRound { MaxSlope = 0.5 };
        protected override IConnectionType Inner => _inner;
        protected override bool External => false;
        protected override int MaxBeams => 6;
        protected override bool Stub => true;
        public override string Kind => "BeamColumn.RoundStubSpliceMulti";
        public override string Title => "Beams on 2–6 sides, stubs on through diaphragms, end plate splices (round tube)";
        public override string Description => "Rigid. One connection for all beams at the level: one diaphragm per level through the tube, a stub on every side welded in the shop; beams bolted to the stubs on site.";
        public override Sketch Preview => MultiSketch.Plan(true, MultiSketch.Kind.Stub);
    }
}
