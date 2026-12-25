using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Autodesk.Revit.UI;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;

namespace Ook.Steel.BeamColumn
{
    /// <summary>
    /// Developer test (command file: "SelfTestPairs groups[;kinds][;img]"): usual pairs of column and beam sections on members of its own, away
    /// from the model. Every suitable subtype is built with Auto sizes; sizes, checks, clashes and pictures go to the log and to the
    /// folder ook-pairs. Everything is rolled back. Groups: I, box, round, limit, channel, multi (or a name such as "30К1+450"), * for all.
    /// </summary>
    static class PairTest
    {
        class Case { public string Group, Name; public string Shape; public double A, T; public double[] Beams; public double[] Angles; public bool Web, Channel, Multi, Drawn, Cut; }   /* Drawn: the column is a vertical framing member; Cut: it ends at the beam and Revit joins them */

        static IEnumerable<Case> Cases()
        {
            foreach (var (a, k, b, g) in new[] { (20.0, 1, 200.0, "I"), (30, 1, 450, "I"), (40, 2, 600, "I"), (20, 1, 600, "limit"), (30, 1, 200, "channel"), (30, 1, 300, "channel") })
                foreach (bool web in new[] { false, true })
                    yield return new Case { Group = g, Shape = "I", A = a, T = k, Beams = new[] { b }, Angles = new[] { 0.0 }, Web = web, Channel = g == "channel" };
            foreach (var (a, t, b, g) in new[] { (150.0, 8.0, 200.0, "box"), (250, 10, 360, "box"), (400, 16, 500, "box"), (400, 16, 100, "limit"), (250, 10, 200, "channel"), (250, 10, 300, "channel") })
                yield return new Case { Group = g, Shape = "box", A = a, T = t, Beams = new[] { b }, Angles = new[] { 0.0 }, Channel = g == "channel" };
            foreach (var (a, t, b, g) in new[] { (168.0, 8.0, 200.0, "round"), (273, 10, 330, "round"), (426, 14, 500, "round"), (273, 10, 200, "channel"), (273, 10, 300, "channel") })
                yield return new Case { Group = g, Shape = "round", A = a, T = t, Beams = new[] { b }, Angles = new[] { 0.0 }, Channel = g == "channel" };
            // small, middle and large sections with each other, the extremes too (Pavel 2026-12-25); edge: fewer of them, for sloped beams
            foreach (var (g, n) in new[] { ("size", 5), ("edge", 2) })
            {
                var i = new[] { (20.0, 1.0), (40, 2), (25, 1), (30, 1), (35, 1) }; var q = new[] { (150.0, 8.0), (400, 16), (100, 5), (200, 10), (300, 10) }; var r = new[] { (168.0, 8.0), (530, 14), (114, 6), (219, 8), (325, 10) };
                foreach (var h in g == "size" ? new[] { 100.0, 200, 400, 600 } : new[] { 160.0, 500 })
                    for (int k = 0; k < n; k++)
                    {
                        foreach (bool web in new[] { false, true }) yield return new Case { Group = g + "I", Shape = "I", A = i[k].Item1, T = i[k].Item2, Beams = new[] { h }, Angles = new[] { 0.0 }, Web = web };
                        yield return new Case { Group = g + "Box", Shape = "box", A = q[k].Item1, T = q[k].Item2, Beams = new[] { h }, Angles = new[] { 0.0 } };
                        yield return new Case { Group = g + "Round", Shape = "round", A = r[k].Item1, T = r[k].Item2, Beams = new[] { h }, Angles = new[] { 0.0 } };
                    }
            }
            // columns of two channels: families in the folder "ook-families" next to the log, or in the model; A: which of them
            foreach (var a in new[] { 0.0, 1 }) foreach (var b in new[] { 160.0, 300 }) foreach (bool web in new[] { false, true })
                yield return new Case { Group = "twin", Shape = "twin", A = a, Beams = new[] { b }, Angles = new[] { 0.0 }, Web = web, Drawn = true };
            // columns drawn as beams and trimmed by Revit under the beam
            foreach (var (a, b) in new[] { (300.0, 300.0), (300, 450), (400, 600) }) foreach (bool web in new[] { false, true })
                yield return new Case { Group = "cut", Shape = "I", A = a, Beams = new[] { b }, Angles = new[] { 0.0 }, Web = web, Drawn = true, Cut = true };
            // several beams at one level
            var two = new[] { new[] { 300.0, 300 }, new[] { 300.0, 200 }, new[] { 450.0, 200 } };
            foreach (var h in two)
            {
                yield return new Case { Group = "multi", Multi = true, Shape = "I", A = 30, T = 1, Beams = h, Angles = new[] { 0.0, 180 } };
                yield return new Case { Group = "multi", Multi = true, Shape = "I", A = 30, T = 1, Beams = h, Angles = new[] { 0.0, 180 }, Web = true };
            }
            double[] Mix(double[] h, int n) => Enumerable.Range(0, n).Select(i => h[i % 2]).ToArray();
            foreach (var h in two)
                foreach (var a in new[] { new[] { 0.0, 180 }, new[] { 0.0, 90 }, new[] { 0.0, 90, 180 }, new[] { 0.0, 90, 180, 270 } })
                {
                    yield return new Case { Group = "multi", Multi = true, Shape = "box", A = 250, T = 10, Beams = Mix(h, a.Length), Angles = a };
                    yield return new Case { Group = "multi", Multi = true, Shape = "round", A = 273, T = 10, Beams = Mix(h, a.Length), Angles = a };
                }
            foreach (var a in new[] { new[] { 0.0, 135 }, new[] { 0.0, 60 }, new[] { 0.0, 45 }, new[] { 0.0, 120, 240 }, new[] { 0.0, 60, 180 } })
                yield return new Case { Group = "multi", Multi = true, Shape = "round", A = 273, T = 10, Beams = Mix(two[0], a.Length), Angles = a };
        }

        static double[] Numbers(string s) => Regex.Matches(s.Replace(',', '.'), @"\d+(\.\d+)?").Cast<Match>().Select(m => double.Parse(m.Value, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        static string Latin(string s) => s.ToUpperInvariant().Replace('К', 'K').Replace('Б', 'B').Replace('Ш', 'W').Replace('Х', 'X');

        /// <summary>Section kind of a family: I, box, round, channel or null; found on an instance in the model, or on one placed for the test.</summary>
        static string ShapeOf(Document doc, Family fam, bool column, Level level)
        {
            var all = fam.GetFamilySymbolIds().Select(doc.GetElement).OfType<FamilySymbol>().ToList(); if (all.Count == 0) return null;
            var sym = all[all.Count / 2];   /* the first type may be a very small one */
            try
            {
                if (!sym.IsActive) { sym.Activate(); doc.Regenerate(); }
                var fi = column ? Column(doc, sym, new XYZ(U.Ft(150000), U.Ft(150000), level.ProjectElevation), level)
                    : doc.Create.NewFamilyInstance(Line.CreateBound(new XYZ(U.Ft(150000), U.Ft(160000), level.ProjectElevation), new XYZ(U.Ft(153000), U.Ft(160000), level.ProjectElevation)), sym, level, StructuralType.Beam);
                doc.Regenerate();
                try { var s = Section.Read(fi); return s.Pair != null ? "twin" : s.Box ? "box" : s.Channel ? "channel" : "I"; }
                catch (OokException) { var r = GeoUtil.Cylinders(fi, column ? XYZ.BasisZ : XYZ.BasisX).Select(x => x.r).ToList(); var bx = fi.get_BoundingBox(null);
                    double wide = bx.Max.Y - bx.Min.Y;
                    return r.Count > 1 && r.Max() - r.Min() > U.Ft(1) && Math.Abs(2 * r.Max() - wide) < U.Ft(2) ? "round" : null; /* a tube, not a solid column or an angle with its root radii */ }
                finally { doc.Delete(fi.Id); }
            }
            catch (Exception ex) { Log.Write($"PAIR family {fam.Name}: {ex.Message}"); return null; }
        }

        static FamilyInstance Column(Document doc, FamilySymbol sym, XYZ p, Level level, double height = 4000)
        {
            if (!sym.IsActive) { sym.Activate(); doc.Regenerate(); }
            var fi = doc.Create.NewFamilyInstance(p, sym, level, StructuralType.Column);
            fi.get_Parameter(BuiltInParameter.FAMILY_BASE_LEVEL_OFFSET_PARAM)?.Set(0.0);
            fi.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_PARAM)?.Set(level.Id);
            fi.get_Parameter(BuiltInParameter.FAMILY_TOP_LEVEL_OFFSET_PARAM)?.Set(U.Ft(height));
            doc.Regenerate();
            return fi;
        }

        /// <summary>A vertical framing member used as a column.</summary>
        static FamilyInstance Standing(Document doc, FamilySymbol sym, XYZ p, Level level, double height)
        {
            if (!sym.IsActive) { sym.Activate(); doc.Regenerate(); }
            var fi = doc.Create.NewFamilyInstance(Line.CreateBound(p, p + XYZ.BasisZ * U.Ft(height)), sym, level, StructuralType.Beam);
            fi.get_Parameter(BuiltInParameter.YZ_JUSTIFICATION)?.Set(0);
            foreach (var j in new[] { BuiltInParameter.Y_JUSTIFICATION, BuiltInParameter.Z_JUSTIFICATION }) fi.get_Parameter(j)?.Set((int)YJustification.Center);   /* the steel stands on its line; the same number for both */
            doc.Regenerate();
            return fi;
        }

        public static void Run(UIApplication ui, string arg)
        {
            var doc = ui.ActiveUIDocument.Document; var a = arg.Split(';').Select(x => x.Trim()).ToArray();
            var groups = a[0].Split(',').Select(x => x.Trim()).ToList(); bool img = a.Contains("img"), seat = a.Contains("seat"), top = a.Contains("top"), side = a.Contains("side");   /* side: the beam is moved across, flush with the edge of the column; seat: bearing seat ticked; top: the column ends at the beam top */
            // slope=20: the beams rise from the column by 20°, slope=-20: they fall; skew=20: turned in plan
            double Option(string key) { var w = a.FirstOrDefault(x => x.StartsWith(key + "=", StringComparison.Ordinal)); return w == null ? 0 : double.Parse(w.Substring(key.Length + 1), System.Globalization.CultureInfo.InvariantCulture); }
            double slope = Option("slope"), skew = Option("skew"); var seen = new HashSet<string>();
            var kinds = a.Skip(1).Where(x => x.IndexOf('=') < 0 && x != "img" && x != "seat" && x != "top" && x != "side" && x != "").SelectMany(x => x.Split(',')).Select(x => x.Trim()).ToList();
            void Say(string s) => Log.Write("PAIR " + s);
            // cols=2: only the first two column sizes of a size group (the smallest and the largest); beams=100,600: only these depths; until=10:36: stops then
            string Text(string key) => a.FirstOrDefault(x => x.StartsWith(key + "=", StringComparison.Ordinal))?.Substring(key.Length + 1);
            var only = Text("beams")?.Split(',').Select(double.Parse).ToList(); int firstCols = (int)Option("cols"); var until = Text("until") is string u ? DateTime.Today + TimeSpan.Parse(u) : DateTime.MaxValue;
            if (DateTime.Now >= until) { Say("not started, the time is over: " + arg); return; }
            int built = 0, bad = 0, refused = 0, step = 0; bool stop = false; var time = System.Diagnostics.Stopwatch.StartNew();
            string dir = Path.Combine(Path.GetDirectoryName(Log.PathName), "ook-pairs"), stopFile = Path.Combine(Path.GetDirectoryName(Log.PathName), "ook-stop.txt");
            if (File.Exists(stopFile)) File.Delete(stopFile);
            if (img) { Directory.CreateDirectory(dir); foreach (var f in Directory.GetFiles(dir, "*.png")) File.Delete(f); }
            Flow.Quiet = true; SelfTest.RunNo++;
            using (new Unattended(ui))
            using (var progress = new ProgressWindow(100, "Ook self test"))
            using (var tg = new TransactionGroup(doc, "Ook pair test"))
            {
                tg.Start();
                try
                {
                    Core.Families.FamilyService.PrepareStandard(doc, true); ShopParams.Ensure(doc);
                    var level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => Math.Abs(l.ProjectElevation)).First();
                    var cols = new Dictionary<string, List<FamilySymbol>>(); var beams = new Dictionary<string, List<FamilySymbol>>(); View3D view = null;
                    using (var t = new Transaction(doc, "families"))
                    {
                        SelfTest.Quiet(t); t.Start();
                        foreach (var (cat, map, col) in new[] { (BuiltInCategory.OST_StructuralColumns, cols, true), (BuiltInCategory.OST_StructuralFraming, beams, false) })
                            foreach (var fam in new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Where(f => f.FamilyCategory != null && Ids.Value(f.FamilyCategory.Id) == (long)cat && (col || f.FamilyPlacementType == FamilyPlacementType.CurveDrivenStructural)).ToList())
                            {
                                var shape = ShapeOf(doc, fam, col, level);
                                var syms = fam.GetFamilySymbolIds().Select(doc.GetElement).OfType<FamilySymbol>().ToList();
                                Say($"family {(col ? "column" : "beam")} {fam.Name}: {shape ?? "?"}, {syms.Count} types: {string.Join(", ", syms.Select(s => s.Name).Take(60))}");
                                if (shape == null) continue;
                                if (!map.TryGetValue(shape, out var l)) map[shape] = l = new List<FamilySymbol>(); l.AddRange(syms);
                            }
                        var own = Path.Combine(Path.GetDirectoryName(Log.PathName), "ook-families");
                        if (Directory.Exists(own) && groups.Any(x => x == "twin" || x == "*"))
                            foreach (var file in Directory.GetFiles(own, "*.rfa").OrderBy(x => x))
                                if (doc.LoadFamily(file, out var fam) && fam != null)
                                {
                                    var shape = ShapeOf(doc, fam, false, level) ?? "?"; Say($"family loaded {fam.Name}: {shape}");
                                    if (!beams.TryGetValue(shape, out var l)) beams[shape] = l = new List<FamilySymbol>();
                                    l.AddRange(fam.GetFamilySymbolIds().Select(doc.GetElement).OfType<FamilySymbol>());
                                }
                                else Say("family not loaded " + file);
                        if (img)
                        {
                            var vt = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.ThreeDimensional);
                            view = View3D.CreateIsometric(doc, vt.Id); view.Name = "OOK PAIR TEST"; view.DetailLevel = ViewDetailLevel.Fine; view.Scale = 5; view.DisplayStyle = DisplayStyle.HLR;
                        }
                        t.Commit();
                    }
                    var todo = Cases().Where(c => groups.Contains("*") || groups.Contains(c.Group) || groups.Contains(NameOf(c))).Where(c => only == null || only.Contains(c.Beams[0])).ToList(); int n = 0;
                    if (firstCols > 0) todo = todo.GroupBy(c => c.Group).SelectMany(g => { var use = g.Select(c => c.A).Distinct().Take(firstCols).ToList(); return g.Where(c => use.Contains(c.A)); }).ToList();
                    foreach (var c in todo)
                    {
                        if (stop) break;
                        n++; c.Name = NameOf(c);
                        var one = new TransactionGroup(doc, "pair"); one.Start();
                        try
                        {
                            var members = new List<Element>();
                            using (var t = new Transaction(doc, "members"))
                            {
                                SelfTest.Quiet(t); t.Start();
                                var cs = c.Drawn ? (c.Shape == "twin" ? (beams.TryGetValue("twin", out var tw) ? tw.Skip((int)c.A).FirstOrDefault() : null) : PickBeam(beams, "I", c.A)) : PickColumn(cols, c);
                                bool drawn = c.Drawn; if (cs == null && !drawn && (cs = PickColumn(beams, c)) != null) drawn = true;   // tubes drawn with the beam tool
                                if (cs == null) { Say($"SKIP {c.Name}: no {c.Shape} column family in the model"); t.RollBack(); continue; }
                                var at = new XYZ(U.Ft(200000), U.Ft(150000), level.ProjectElevation);
                                var col = drawn ? Standing(doc, cs, at, level, top || c.Cut ? 2500 : 4000) : Column(doc, cs, at, level, top ? 2500 : 4000); members.Add(col);
                                var ctx0 = c.Shape == "round" ? null : Section.Read(col);
                                var x = ctx0 == null ? XYZ.BasisX : c.Web ? ctx0.W : ctx0.D;
                                for (int i = 0; i < c.Angles.Length; i++)
                                {
                                    double f = (c.Angles[i] + skew) * Math.PI / 180; var d = (x * Math.Cos(f) + XYZ.BasisZ.CrossProduct(x) * Math.Sin(f) + XYZ.BasisZ * Math.Tan(slope * Math.PI / 180)).Normalize();
                                    var bs = PickBeam(beams, c.Channel ? "channel" : "I", c.Beams[i]);
                                    if (bs == null) { Say($"SKIP {c.Name}: no {(c.Channel ? "channel" : "I")} beam family in the model"); members.Clear(); break; }
                                    if (!bs.IsActive) bs.Activate();
                                    var axis = c.Shape == "round" ? GeoUtil.Cylinders(col, XYZ.BasisZ)[0].origin : ctx0.Origin;
                                    var from = new XYZ(axis.X, axis.Y, level.ProjectElevation + U.Ft(2500));
                                    var b = doc.Create.NewFamilyInstance(Line.CreateBound(from, from + d * U.Ft(2500)), bs, level, StructuralType.Beam);
                                    doc.Regenerate();
                                    // beam tops at one level
                                    var bb = b.get_BoundingBox(null); ElementTransformUtils.MoveElement(doc, b.Id, XYZ.BasisZ * (from.Z - bb.Max.Z + Math.Max(0, d.Z) * U.Ft(2500)));
                                    if (side && c.Shape != "round")
                                    {
                                        doc.Regenerate(); var r = XYZ.BasisZ.CrossProduct(d).Normalize(); var (_, cm) = GeoUtil.Extents(col, axis, r, d, XYZ.BasisZ); var (_, bm) = GeoUtil.Extents(b, axis, r, d, XYZ.BasisZ);
                                        if (cm[0] > bm[0]) ElementTransformUtils.MoveElement(doc, b.Id, r * (cm[0] - bm[0]));
                                    }
                                    members.Add(b);
                                }
                                if (members.Count < 2) { t.RollBack(); continue; }
                                doc.Regenerate();
                                if (c.Cut) Say($"{c.Name}: the column was drawn to 2500, its steel ends at {U.F(Math.Round(ColumnTop.Height(col, XYZ.BasisZ, at), 1))}");
                                if (t.Commit() != TransactionStatus.Committed) { Say($"SKIP {c.Name}: Revit refused the members"); continue; }
                            }
                            if (c.Group.StartsWith("size", StringComparison.Ordinal) || c.Group.StartsWith("edge", StringComparison.Ordinal))
                                if (!seen.Add(c.Web + string.Join("+", members.Select(e => Ids.Value(e.GetTypeId()))))) { Say($"SKIP {c.Name}: the same sections again"); continue; }
                            if (slope != 0) c.Name += $" slope {slope}"; if (skew != 0) c.Name += $" skew {skew}"; if (side) c.Name += " side";
                            Say($"=== {c.Name}: column {BeamColumnAnalysis.TypeName(members[0])}, beam(s) {string.Join(" + ", members.Skip(1).Select(BeamColumnAnalysis.TypeName))}");
                            foreach (var type in Registry.Types.Values.Where(x => x.Kind.StartsWith("BeamColumn.", StringComparison.Ordinal) && (x is IAllMembers && !x.Kind.StartsWith("BeamColumn.Cap", StringComparison.Ordinal)) == c.Multi))
                            {
                                string kind = type.Kind.Substring(11), code = Registry.Code(type.Kind);
                                if (kinds.Count > 0 && !kinds.Contains(kind)) continue;
                                if (progress.StopRequested || File.Exists(stopFile) || DateTime.Now >= until) { stop = true; Say("STOPPED on request"); break; }
                                progress.Report((n - 1) * 100 / todo.Count, $"{n} / {todo.Count}   {c.Name}   {code}   ✔ {built - bad}   ✖ {bad}"); step++;
                                var g = new TransactionGroup(doc, "node"); g.Start(); var t0 = time.ElapsedMilliseconds;
                                try
                                {
                                    IList<Element> m = members; object ctx = null; string why = null;
                                    try { ctx = type.Analyze(doc, m); }
                                    catch (OokException ex)
                                    {
                                        why = ex.Message;
                                        // caps: a copy of the column with the beam on its top
                                        if (kind.StartsWith("Cap", StringComparison.Ordinal) && (!c.Web && !c.Channel || type is CapNode cn && cn.ChannelBeams) && type is ISelfTestSetup st)
                                        {
                                            IList<Element> mm; SelfTest.RunNo++;
                                            using (var t = new Transaction(doc, "cap members")) { SelfTest.Quiet(t); t.Start(); mm = st.TestMembers(doc, m); if (mm == null || t.Commit() != TransactionStatus.Committed) { mm = null; if (t.HasStarted() && !t.HasEnded()) t.RollBack(); } }
                                            if (mm != null) { m = mm; try { ctx = type.Analyze(doc, m); why = null; } catch (OokException ex2) { why = ex2.Message; } }
                                        }
                                    }
                                    if (ctx == null) { refused++; Say($"NO {c.Name} {code}: {why}"); continue; }
                                    var p = AutoSize.Defaults(type, doc, ctx); long tAuto = time.ElapsedMilliseconds - t0;
                                    if (seat) p = AutoSize.Resolve(new ConnTemplate { Name = "", Values = new ParamSet(p) { ["seat"] = "1" }, Auto = Autos(type, doc, ctx) }, type, doc, ctx);
                                    var checks = type.Evaluate(ctx, p);
                                    var sizes = type.Fields(doc, ctx).Where(f => f.Kind != FieldKind.Bool && f.Key != "info_members" && !string.IsNullOrEmpty(p.S(f.Key))).Select(f => $"{f.Key}={p.S(f.Key).Replace("\n", " ")}");
                                    Say($"SIZE {c.Name} {code}: {string.Join("; ", sizes)}" + (p.ContainsKey("cap") ? "; cap=" + p.S("cap") : ""));
                                    foreach (var k in checks.Where(k => k.Level == Severity.Error || k.Level == Severity.Warning)) Say($"{(k.Level == Severity.Error ? "ERR " : "WARN")} {c.Name} {code}: {k.Text}");
                                    if (checks.Any(k => k.Level == Severity.Error)) { refused++; continue; }
                                    Flow.Warnings.Clear();
                                    var rec = Flow.Run(doc, type, m, p, null, type.Title); built++;
                                    var errs = Flow.Warnings.Where(w => w.Contains("not created")).ToList();
                                    foreach (var w in Flow.Warnings.Except(errs).Distinct()) Say($"NOTE {c.Name} {code}: {w}");
                                    errs.AddRange(SelfTest.Verify(doc, rec, "create"));
                                    if (side) Beyond(doc, rec, s => Say($"EDGE {c.Name} {code}: {s}"));
                                    foreach (var o in JointTest.Open(doc, rec, out _)) Say($"OPEN {c.Name} {code}: {o.key}, {o.what}");
                                    if (errs.Count > 0)
                                    {
                                        bad++;
                                        var mb = doc.GetElement(rec.Members[0]).get_BoundingBox(null); var pad = new XYZ(0.5, 0.5, 0.5);
                                        foreach (var e in rec.Members.Select(doc.GetElement).Concat(new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance))
                                            .WherePasses(new BoundingBoxIntersectsFilter(new Outline(mb.Min - pad, mb.Max + pad))).Where(e => !rec.Members.Contains(e.Id) && !rec.Parts.Contains(e.Id))))
                                        {
                                            string At(XYZ q) => $"({U.F(U.Mm(q.X) % 100000)}, {U.F(U.Mm(q.Y) % 100000)}, {U.F(U.Mm(q.Z))})";
                                            var line = (e.Location as LocationCurve)?.Curve; var bx = e.get_BoundingBox(null); var so = GeoUtil.Solids(e);
                                            var (lo, hi) = GeoUtil.Extents(e, XYZ.Zero, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ);
                                            Say($"MEMBER steel {At(new XYZ(lo[0], lo[1], lo[2]))}{At(new XYZ(hi[0], hi[1], hi[2]))}, {(e as FamilyInstance)?.Symbol.Name}");
                                            Say($"MEMBER {Ids.Value(e.Id)} {(line == null ? "" : "line " + At(line.GetEndPoint(0)) + At(line.GetEndPoint(1)))} box {At(bx.Min)}{At(bx.Max)}, {so.Count} solid(s), {U.F(so.Sum(s => s.Volume) * Math.Pow(U.MmPerFt, 3) / 1000)} cm³");
                                        }
                                        foreach (var e in rec.Parts.Take(1).Select(doc.GetElement)) { var bx = e.get_BoundingBox(null); Say($"MEMBER first part z {U.F(U.Mm(bx.Min.Z))}…{U.F(U.Mm(bx.Max.Z))}, x {U.F(U.Mm(bx.Min.X) % 100000)}…{U.F(U.Mm(bx.Max.X) % 100000)}, y {U.F(U.Mm(bx.Min.Y) % 100000)}…{U.F(U.Mm(bx.Max.Y) % 100000)}"); }
                                    }
                                    foreach (var e in errs.Take(8)) Say($"BAD {c.Name} {code}: {e}");
                                    if (view != null) Shot(doc, view, rec, dir, $"{n:00} {c.Name} {code}".Replace("+", " "));
                                    Say($"OK {c.Name} {code}: {rec.Parts.Count} parts, auto {tAuto} ms, all {time.ElapsedMilliseconds - t0} ms");
                                }
                                catch (Exception ex) { built++; bad++; Say($"BAD {c.Name} {code}: exception {ex.Message}"); Log.Write(ex.ToString()); }
                                finally { if (g.HasStarted() && !g.HasEnded()) g.RollBack(); g.Dispose(); }
                            }
                        }
                        catch (Exception ex) { Say($"BAD {c.Name}: {ex.Message}"); Log.Write(ex.ToString()); }
                        finally { if (one.HasStarted() && !one.HasEnded()) one.RollBack(); one.Dispose(); }
                    }
                }
                catch (Exception ex) { Say("BAD run: " + ex.Message); Log.Write(ex.ToString()); }
                finally { Flow.Quiet = false; Flow.Warnings.Clear(); Flow.BatchNotes.Clear(); if (tg.HasStarted() && !tg.HasEnded()) tg.RollBack(); }
            }
            Say($"DONE {arg}: {built} built, {bad} bad, {refused} refused, {time.ElapsedMilliseconds / 1000} s. The model was not changed.");
        }

        /// <summary>Plates and angles that stand out sideways beyond the column and the beam, mm.</summary>
        static void Beyond(Document doc, ConnectionRecord rec, Action<string> say)
        {
            var col = doc.GetElement(rec.Members[0]); var beam = doc.GetElement(rec.Members[1]); var line = (beam.Location as LocationCurve).Curve; var d = line.GetEndPoint(1) - line.GetEndPoint(0);
            var r = XYZ.BasisZ.CrossProduct(d).Normalize(); var o = line.GetEndPoint(0); var (cl, ch) = GeoUtil.Extents(col, o, r, XYZ.BasisZ, d.Normalize()); var (bl, bh) = GeoUtil.Extents(beam, o, r, XYZ.BasisZ, d.Normalize()); double most = double.MinValue; string who = "";
            foreach (var e in rec.Parts.Select(doc.GetElement).Where(e => e?.Category != null && Ids.Value(e.Category.Id) == (long)BuiltInCategory.OST_StructuralFraming))
            {
                var (lo, hi) = GeoUtil.Extents(e, o, r, XYZ.BasisZ, d.Normalize()); double q = U.Mm(Math.Max(hi[0] - Math.Max(ch[0], bh[0]), Math.Min(cl[0], bl[0]) - lo[0])); if (q > most) { most = q; who = Ids.Value(e.Id) + " " + (e as FamilyInstance)?.Symbol.Name; }
            }
            if (most > double.MinValue) say($"{(most > 0.1 ? "OVER" : "inside")} {U.F(Math.Round(most, 2))} mm, {who}");
        }

        /// <summary>Developer command "GallerySamples": in an empty test model one column of every kind and one beam, from the types that are loaded; Gallery copies them.</summary>
        public static void Samples(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; if (doc.Title.IndexOf("test", StringComparison.OrdinalIgnoreCase) < 0) { Log.Write("SAMPLES only in a test model"); return; }
            var level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => Math.Abs(l.ProjectElevation)).First();
            using (new Unattended(ui))
            using (var t = new Transaction(doc, "Ook: sample members"))
            {
                SelfTest.Quiet(t); t.Start(); var cols = new Dictionary<string, List<FamilySymbol>>(); var beams = new Dictionary<string, List<FamilySymbol>>();
                foreach (var fam in new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Where(f => f.FamilyCategory != null).ToList())
                {
                    long cat = Ids.Value(fam.FamilyCategory.Id); bool col = cat == (long)BuiltInCategory.OST_StructuralColumns; if (!col && (cat != (long)BuiltInCategory.OST_StructuralFraming || fam.FamilyPlacementType != FamilyPlacementType.CurveDrivenStructural)) continue;
                    var shape = ShapeOf(doc, fam, col, level); var syms = fam.GetFamilySymbolIds().Select(doc.GetElement).OfType<FamilySymbol>().ToList();
                    Log.Write($"SAMPLES family {(col ? "column" : "beam")} {fam.Name}: {shape ?? "?"}, {syms.Count} types: {string.Join(", ", syms.Select(s => s.Name).Take(40))}"); if (shape == null) continue;
                    var map = col ? cols : beams; if (!map.TryGetValue(shape, out var l)) map[shape] = l = new List<FamilySymbol>(); l.AddRange(syms);
                }
                int n = 0;
                foreach (var c in new[] { new Case { Shape = "I", A = 40, T = 1 }, new Case { Shape = "box", A = 300, T = 10 }, new Case { Shape = "round", A = 351, T = 10 } })
                {
                    var at = new XYZ(U.Ft(4000 * n++), 0, level.ProjectElevation); var cs = PickColumn(cols, c); bool drawn = cs == null; if (drawn) cs = PickColumn(beams, c); if (cs == null) { Log.Write("SAMPLES no column " + c.Shape); continue; }
                    var e = drawn ? Standing(doc, cs, at, level, 4000) : Column(doc, cs, at, level); Log.Write($"SAMPLES {c.Shape}: {cs.FamilyName} {cs.Name}, {Ids.Value(e.Id)}{(drawn ? ", drawn as a beam" : "")}");
                }
                var bs = PickBeam(beams, "I", 300); if (bs == null) Log.Write("SAMPLES no I-beam");
                else { if (!bs.IsActive) bs.Activate(); var p = new XYZ(0, U.Ft(-3000), level.ProjectElevation + U.Ft(2000)); doc.Create.NewFamilyInstance(Line.CreateBound(p, p + XYZ.BasisX * U.Ft(3000)), bs, level, StructuralType.Beam); Log.Write($"SAMPLES beam: {bs.FamilyName} {bs.Name}"); }
                Log.Write("SAMPLES " + t.Commit());
            }
        }

        static HashSet<string> Autos(IConnectionType type, Document doc, object ctx) => new HashSet<string>(type.Fields(doc, ctx).Where(f => f.Kind == FieldKind.Number || f.Kind == FieldKind.Choice).Select(f => f.Key));

        static string NameOf(Case c) => (c.Cut ? "cut " : "") + (c.Shape == "twin" ? "twin" + (c.A + 1) : c.Shape == "I" ? $"{c.A}К{c.T}" : $"{(c.Shape == "box" ? "sq" : "d")}{c.A}x{c.T}") + "+" + (c.Channel ? "ch" : "") + string.Join("+", c.Beams.Select(b => b.ToString()))
            + (c.Web ? " web" : "") + (c.Multi ? " at " + string.Join("-", c.Angles) : "");

        static FamilySymbol PickColumn(Dictionary<string, List<FamilySymbol>> cols, Case c)
        {
            if (!cols.TryGetValue(c.Shape, out var l)) return null;
            if (c.Shape == "I")
            {
                // "30К1": number, series K, number
                var exact = l.FirstOrDefault(s => Regex.IsMatch(Latin(s.Name), $@"(^|\D){c.A}K{c.T}(\D|$)")); if (exact != null) return exact;
                return l.Where(s => Latin(s.Name).Contains("K") && Numbers(s.Name).Length > 0).OrderBy(s => Math.Abs(Numbers(s.Name)[0] - c.A)).FirstOrDefault() ?? l.OrderBy(s => Math.Abs(Numbers(s.Name).DefaultIfEmpty(0).First() - c.A * 10)).First();
            }
            return l.Where(s => Numbers(s.Name).Length > 1).OrderBy(s => { var n = Numbers(s.Name); return Math.Abs(n[0] - c.A) + 5 * Math.Abs(n.Last() - c.T); }).FirstOrDefault();
        }

        static FamilySymbol PickBeam(Dictionary<string, List<FamilySymbol>> beams, string shape, double h)
        {
            if (!beams.TryGetValue(shape, out var l)) return null;
            double H(FamilySymbol s) { var n = Numbers(s.Name); if (n.Length == 0) return 1e6; return n[0] < 101 && !(n[0] == 100 && n.Length == 1) ? n[0] * 10 : n[0]; }
            return l.OrderBy(s => Math.Abs(H(s) - h)).ThenBy(s => s.Name.Length).FirstOrDefault();
        }

        /// <summary>Picture of the node from the side of its first beam, coloured by part role.</summary>
        static void Shot(Document doc, View3D v, ConnectionRecord rec, string dir, string name)
        {
            try
            {
                using (var t = new Transaction(doc, "picture"))
                {
                    SelfTest.Quiet(t); t.Start();
                    XYZ lo = null, hi = null;
                    foreach (var id in rec.Parts)
                    {
                        var b = doc.GetElement(id)?.get_BoundingBox(null); if (b == null) continue;
                        lo = lo == null ? b.Min : new XYZ(Math.Min(lo.X, b.Min.X), Math.Min(lo.Y, b.Min.Y), Math.Min(lo.Z, b.Min.Z));
                        hi = hi == null ? b.Max : new XYZ(Math.Max(hi.X, b.Max.X), Math.Max(hi.Y, b.Max.Y), Math.Max(hi.Z, b.Max.Z));
                    }
                    double m = U.Ft(180); var e = new XYZ(m, m, m);
                    v.SetSectionBox(new BoundingBoxXYZ { Min = lo - e, Max = hi + e });
                    var beam = (LocationCurve)doc.GetElement(rec.Members.Last()).Location; var ln = (Line)beam.Curve; var col = (lo + hi) / 2;
                    var d = ln.GetEndPoint(0).DistanceTo(col) < ln.GetEndPoint(1).DistanceTo(col) ? ln.Direction : -ln.Direction; d = new XYZ(d.X, d.Y, 0).Normalize();
                    var side = XYZ.BasisZ.CrossProduct(d); // looks at the beam side, half from the beam, a little from above
                    var look = (side - d * 0.75 - XYZ.BasisZ * 0.35).Normalize(); var right = look.CrossProduct(XYZ.BasisZ).Normalize();
                    v.SetOrientation(new ViewOrientation3D(col - look * 20, right.CrossProduct(look).Normalize(), look));
                    SelfTest.Paint?.Invoke(doc, v);
                    t.Commit();
                }
                doc.ExportImage(new ImageExportOptions { ExportRange = ExportRange.SetOfViews, FilePath = Path.Combine(dir, name), HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ZoomType = ZoomFitType.FitToPage, PixelSize = 1000, ImageResolution = ImageResolution.DPI_72 }.With(v.Id));
            }
            catch (Exception ex) { Log.Write("PAIR picture: " + ex.Message); }
        }
        static ImageExportOptions With(this ImageExportOptions o, ElementId id) { o.SetViewsAndSheets(new List<ElementId> { id }); return o; }
    }
}
