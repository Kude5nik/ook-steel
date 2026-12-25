using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Annotations of the sections made by Node Views (Pavel 2026-12-23): break lines where the view cuts off a beam or a column (his line based detail
    /// family, a masking strip hides the rest of the member behind it) and, as an option, dimensions: bolt pitch and edge distances of every bolted
    /// plate or angle, its overall size, the gap to the beam. The dimensions stand in rows outside the picture, so that they do not cover the node.
    /// Everything works in the axes of the view: x to the right, y up, feet, measured from the origin of the crop box.
    /// </summary>
    public static class NodeAnnotations
    {
        public const string BreakFamily = "OOK_BreakLine";
        /// <summary>On paper, mm: break line inside the crop edge, its length beyond the member (the ends of the family add 3 mm by themselves), first row of dimensions from the crop edge.</summary>
        const double Inset = 2, Overhang = 0, FirstRow = 8;
        /// <summary>The strip of the family that hides the rest of the member (named by FamilyEnglish).</summary>
        const string MaskDepth = "Mask Depth";

        /// <summary>The last view had bolts of an older build: their family has no axes to dimension.</summary>
        public static bool NoBoltAxes;
        /// <summary>Number of dimensions made in the last view.</summary>
        public static int Made;

        class Frame
        {
            public View V; public XYZ O, X, Y, Look; public double X0, X1, Y0, Y1, Paper;
            public Frame(View v)
            {
                V = v; var cb = v.CropBox; O = cb.Transform.Origin; X = v.RightDirection.Normalize(); Y = v.UpDirection.Normalize(); Look = -v.ViewDirection.Normalize();
                var pts = new[] { cb.Min, cb.Max }.Select(p => cb.Transform.OfPoint(p) - O).ToList();
                X0 = pts.Min(p => p.DotProduct(X)); X1 = pts.Max(p => p.DotProduct(X)); Y0 = pts.Min(p => p.DotProduct(Y)); Y1 = pts.Max(p => p.DotProduct(Y));
                Paper = U.Ft(1) * v.Scale;      // 1 mm on paper
            }
            public double Px(XYZ p) => (p - O).DotProduct(X);
            public double Py(XYZ p) => (p - O).DotProduct(Y);
            /// <summary>Point of the drawing plane.</summary>
            public XYZ At(double x, double y) => O + X * x + Y * y;
        }

        static readonly HashSet<string> _tried = new HashSet<string>();
        /// <summary>Loads the break line family. OUTSIDE a transaction.</summary>
        public static void Ensure(Document doc)
        {
            // a project with the break line of an older build gets the present one, once per session (Pavel 2026-12-25)
            var have = FamilyService.Find(doc, new[] { BreakFamily }); if (have != null && (BreakLineFix.IsNew(have) || !_tried.Add(doc.PathName + "|" + doc.Title))) return;
            try
            {
                var path = FamilyService.ExtractResource("BreakLine.rfa", BreakFamily + ".rfa");
                using (var t = new Transaction(doc, "Load break line")) { t.Start(); if (have == null) doc.LoadFamily(path, out _); else doc.LoadFamily(path, new BreakLineFix.Overwrite(), out _); t.Commit(); }
            }
            catch (Exception ex) { Log.Write("Break line family: " + ex.Message); }
        }

        /// <summary>Removes the earlier annotations of the tool and makes them anew; inside a transaction. The user's own annotations stay.</summary>
        public static List<string> Update(Document doc, View v, List<Element> members, List<Element> parts, IEnumerable<string> old, bool dims, ElementId dimType)
        {
            foreach (var u in old) if (doc.GetElement(u) is Element e && e.OwnerViewId == v.Id) try { doc.Delete(e.Id); } catch (Exception ex) { Log.Write("Node view annotation: " + ex.Message); }
            doc.Regenerate();
            NoBoltAxes = false; Made = 0;
            var made = new List<Element>(); var f = new Frame(v);
            try { Breaks(doc, f, members, made); } catch (Exception ex) { Log.Write("Break lines: " + ex); }
            if (dims) try { Dimensions(doc, f, members, parts, dimType, made); } catch (Exception ex) { Log.Write("Dimensions: " + ex); }
            return made.Where(e => e.IsValidObject).Select(e => e.UniqueId).ToList();
        }

        // ---------- break lines ----------

        static void Breaks(Document doc, Frame f, List<Element> members, List<Element> made)
        {
            var fam = FamilyService.Find(doc, new[] { BreakFamily }); var sym = fam == null ? null : FamilyService.Symbols(fam).FirstOrDefault(); if (sym == null) return;
            if (!sym.IsActive) { sym.Activate(); doc.Regenerate(); }     // without it the first ones stay empty
            double inset = Inset * f.Paper, thin = U.Ft(2), over = Overhang * f.Paper, join = 6 * f.Paper, far = U.Ft(20000); int n = 0;
            foreach (var (ox, oy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                var bands = new List<(double a, double b)>();
                double edge = ox > 0 ? f.X1 : ox < 0 ? -f.X0 : oy > 0 ? f.Y1 : -f.Y0;       // along the outward direction
                double t0 = ox != 0 ? f.Y0 : f.X0, t1 = ox != 0 ? f.Y1 : f.X1;
                var probe = Slab(f, ox, oy, edge - thin, edge, t0, t1, far);
                foreach (var m in members)
                {
                    double lo = double.MaxValue, hi = double.MinValue;
                    foreach (var s in GeoUtil.Solids(m))
                        try
                        {
                            var x = Native.Keep(BooleanOperationsUtils.ExecuteBooleanOperation(s, probe, BooleanOperationsType.Intersect)); if (x == null || x.Volume < 1e-9) continue;
                            foreach (Edge e in x.Edges) foreach (var p in e.Tessellate()) { double q = ox != 0 ? f.Py(p) : f.Px(p); lo = Math.Min(lo, q); hi = Math.Max(hi, q); }
                        }
                        catch (Autodesk.Revit.Exceptions.ApplicationException ex) { Log.Write($"Break line of {Ids.Value(m.Id)}: {ex.Message}"); }
                    if (hi > lo) bands.Add((lo, hi));
                }
                // members behind each other get one common line
                var lines = new List<(double a, double b)>();
                foreach (var b in bands.OrderBy(b => b.a))
                    if (lines.Count > 0 && b.a <= lines[lines.Count - 1].b + join) lines[lines.Count - 1] = (lines[lines.Count - 1].a, Math.Max(lines[lines.Count - 1].b, b.b)); else lines.Add(b);
                foreach (var (a, b) in lines)
                {
                    double c = edge - inset, s0 = a - over, s1 = b + over;
                    XYZ P(double s) => ox != 0 ? f.At(ox * c, s) : f.At(s, oy * c);
                    // the hiding strip lies to the left of the line, seen from its start: it has to be on the outer side
                    var p0 = P(s0); var p1 = P(s1); var left = f.Look.Negate().CrossProduct((p1 - p0).Normalize());
                    if (left.DotProduct(f.X * ox + f.Y * oy) < 0) (p0, p1) = (p1, p0);
                    var fi = doc.Create.NewFamilyInstance(Line.CreateBound(p0, p1), sym, f.V); made.Add(fi); n++;
                    var d = fi.LookupParameter(MaskDepth) ?? fi.LookupParameter("Глубина"); if (d != null && !d.IsReadOnly) d.Set(inset + f.Paper);
                }
            }
            Log.Write($"Break lines in '{f.V.Name}': {n}");
        }

        /// <summary>Box of the drawing from u0 to u1 along the outward direction (ox, oy), t0 to t1 across, deep on both sides of the drawing plane.</summary>
        static Solid Slab(Frame f, int ox, int oy, double u0, double u1, double t0, double t1, double deep)
        {
            XYZ P(double u, double t) => (ox != 0 ? f.At(ox * u, t) : f.At(t, oy * u)) - f.Look * deep;
            var c = new[] { P(u0, t0), P(u1, t0), P(u1, t1), P(u0, t1) };
            return Native.Keep(GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { CurveLoop.Create(Enumerable.Range(0, 4).Select(i => (Curve)Line.CreateBound(c[i], c[(i + 1) % 4])).ToList()) }, f.Look, 2 * deep));
        }

        // ---------- dimensions ----------

        public static List<DimensionType> Types(Document doc)
        {
            var all = new FilteredElementCollector(doc).OfClass(typeof(DimensionType)).Cast<DimensionType>().Where(t => t.StyleType == DimensionStyleType.Linear && !string.IsNullOrEmpty(t.Name)).OrderBy(t => t.Name).ToList();
            // Revit also returns the families themselves ("Linear Dimension Style"), which the user does not know as types
            var own = all.Where(t => t.Name != t.FamilyName).ToList(); return own.Count > 0 ? own : all;
        }
        public static ElementId DefaultType(Document doc)
        {
            var id = doc.GetDefaultElementTypeId(ElementTypeGroup.LinearDimensionType);
            return doc.GetElement(id) is DimensionType ? id : Types(doc).FirstOrDefault()?.Id ?? ElementId.InvalidElementId;
        }

        /// <summary>A place on the drawing that a dimension can hold on to.</summary>
        class Spot { public double At; public Reference Ref; }
        class Chain { public List<Spot> Spots; public bool Vertical; public double Mid; public int Rank; public string Key => (Vertical ? "v" : "h") + string.Join(";", Spots.Select(s => Math.Round(U.Mm(s.At)))); }

        static void Dimensions(Document doc, Frame f, List<Element> members, List<Element> parts, ElementId typeId, List<Element> made)
        {
            if (!(doc.GetElement(typeId) is DimensionType type)) typeId = DefaultType(doc);
            type = doc.GetElement(typeId) as DimensionType; if (type == null) { Log.Write("Dimensions: the project has no linear dimension type"); return; }
            double text = U.Mm(type.get_Parameter(BuiltInParameter.TEXT_SIZE)?.AsDouble() ?? U.Ft(2.5));
            // dimensions stand outside the crop: the crop of annotations would cut them off
            var crop = f.V.get_Parameter(BuiltInParameter.VIEWER_ANNOTATION_CROP_ACTIVE); if (crop != null && !crop.IsReadOnly) crop.Set(0);

            var bolts = parts.OfType<FamilyInstance>().Where(Probe.IsBolt).ToList();
            var chains = new List<Chain>(); int noRef = 0, hidden = 0;
            foreach (var part in parts.OfType<FamilyInstance>().Where(p => Probe.IsPlate(p) || p.Location is LocationCurve && !Probe.IsBolt(p) && !Probe.IsWeld(p)))
            {
                var faces = GeoUtil.PlanarFaces(part); if (faces.Count == 0) continue;
                foreach (var g in bolts.GroupBy(b => Dir(b.GetTransform().BasisZ)))
                {
                    var axis = g.First().GetTransform().BasisZ.Normalize();
                    var (mn, mx) = GeoUtil.Extents(part, XYZ.Zero, axis, f.X, f.Y);
                    if (!faces.Any(q => GeoUtil.Parallel(q.Normal, axis))) continue;
                    var own = g.Where(b => Goes(b, axis, part)).ToList(); if (own.Count == 0) continue;
                    bool front = GeoUtil.Parallel(axis, f.Look);
                    if (front && own.All(b => Behind(f, b, members))) { hidden++; continue; }                          // the column stands before it: nothing to see here
                    // seen from its edge: every view stands on its own, whatever the others show (Pavel 2026-12-23)
                    if (!front && Math.Abs(axis.DotProduct(f.Look)) > 0.01) continue;
                    if (!front && !own.Any(b => EndSeen(f, b, members))) { hidden++; continue; }
                    if (!front && Probe.IsPlate(part) && (GeoUtil.Parallel(axis, f.X) || GeoUtil.Parallel(axis, f.Y)))
                    {
                        bool up = GeoUtil.Parallel(axis, f.Y); double T(XYZ p) => up ? f.Py(p) : f.Px(p);
                        var sides = faces.Where(q => q.Ref != null && GeoUtil.Parallel(q.Normal, axis)).Select(q => new Spot { At = T(q.Origin), Ref = q.Ref }).OrderBy(s => s.At).ToList();
                        if (sides.Count >= 2 && sides.Last().At - sides[0].At > U.Ft(1))
                            chains.Add(new Chain { Spots = new List<Spot> { sides[0], sides.Last() }, Vertical = up, Rank = 0,
                                Mid = up ? (mn[1] + mx[1]) / 2 - f.O.DotProduct(f.X) : (mn[2] + mx[2]) / 2 - f.O.DotProduct(f.Y) });
                    }
                    foreach (bool vertical in new[] { true, false })
                    {
                        var a = vertical ? f.Y : f.X; if (GeoUtil.Parallel(a, axis) || Math.Abs(a.DotProduct(axis)) > 0.01) continue;
                        double At(XYZ p) => vertical ? f.Py(p) : f.Px(p);
                        var edges = faces.Where(q => GeoUtil.Parallel(q.Normal, a) && q.Ref != null).Select(q => new Spot { At = At(q.Origin), Ref = q.Ref }).OrderBy(s => s.At).ToList();
                        if (edges.Count < 2) continue;                                                              // turned against the view, or round
                        var holes = new List<Spot>();
                        foreach (var b in own)
                        {
                            var r = Centre(b, a); if (r == null) { noRef++; continue; }
                            holes.Add(new Spot { At = At(((LocationPoint)b.Location).Point), Ref = r });
                        }
                        var lo = edges.First(); var hi = edges.Last(); double mid = vertical ? (mn[1] + mx[1]) / 2 - f.O.DotProduct(f.X) : (mn[2] + mx[2]) / 2 - f.O.DotProduct(f.Y);
                        var row = Apart(new[] { lo }.Concat(holes.Where(h => h.At > lo.At && h.At < hi.At)).Concat(new[] { hi }));
                        if (row.Count > 2) chains.Add(new Chain { Spots = row, Vertical = vertical, Mid = mid, Rank = 0 });
                        chains.Add(new Chain { Spots = new List<Spot> { lo, hi }, Vertical = vertical, Mid = mid, Rank = 1 });
                    }
                }
            }
            Gaps(f, members, chains); Sections(f, members, chains);
            NoBoltAxes = noRef > 0;
            if (hidden > 0) Log.Write($"Dimensions in '{f.V.Name}': {hidden} part(s) hidden behind a member are left out");
            if (noRef > 0) Log.Write($"Dimensions in '{f.V.Name}': {noRef} bolt(s) without a centre reference");

            // rows outside the crop: a chain takes the nearest row of its side that is free along its length
            double pitch = Math.Max(8, 3.2 * text) * f.Paper; int done = 0;
            var rows = new Dictionary<(bool vertical, bool high), List<List<(double a, double b)>>>();
            foreach (var c in chains.GroupBy(c => c.Key).Select(g => g.First()).OrderBy(c => c.Rank).ThenBy(c => c.Spots.Last().At - c.Spots[0].At).ToList())
            {
                bool high = c.Vertical ? c.Mid >= (f.X0 + f.X1) / 2 : c.Mid >= (f.Y0 + f.Y1) / 2;
                if (!rows.TryGetValue((c.Vertical, high), out var used)) rows[(c.Vertical, high)] = used = new List<List<(double, double)>>();
                // chains that only meet at their ends stand in one row (Pavel 2026-12-25); a number written beyond the end needs its place
                double touch = U.Ft(0.5), a = c.Spots[0].At, b = c.Spots.Last().At, first = c.Spots[1].At - a, last = b - c.Spots[c.Spots.Count - 2].At;
                if (c.Spots.Count > 2 && Beyond(f, c, first, false, text)) a -= Room(first, text, f);
                if (Beyond(f, c, last, true, text)) b += Room(last, text, f);
                int k = 0; while (k < used.Count && used[k].Any(u => u.a < b - touch && a + touch < u.b)) k++;
                if (k == used.Count) used.Add(new List<(double, double)>());
                double off = FirstRow * f.Paper + k * pitch, at = c.Vertical ? high ? f.X1 + off : f.X0 - off : high ? f.Y1 + off : f.Y0 - off;
                var line = c.Vertical ? Line.CreateBound(f.At(at, c.Spots[0].At), f.At(at, c.Spots.Last().At)) : Line.CreateBound(f.At(c.Spots[0].At, at), f.At(c.Spots.Last().At, at));
                using (var st = new SubTransaction(doc))
                {
                    st.Start();
                    try
                    {
                        var refs = new ReferenceArray(); foreach (var s in c.Spots) refs.Append(s.Ref);
                        var d = doc.Create.NewDimension(f.V, line, refs, type); doc.Regenerate();
                        double got = d.NumberOfSegments > 0 ? d.Segments.Cast<DimensionSegment>().Sum(s => s.Value ?? 0) : d.Value ?? 0, want = c.Spots.Last().At - c.Spots[0].At;
                        if (Math.Abs(got - want) > U.Ft(1)) throw new OokException($"shows {U.F(U.Mm(got))} instead of {U.F(U.Mm(want))}: " + string.Join("; ", d.Segments.Cast<DimensionSegment>().Select(s => (s.Value.HasValue ? U.F(U.Mm(s.Value.Value)) : "null") + "/" + s.ValueString)));
                        Spread(d, c, f, text);
                        st.Commit(); made.Add(d); used[k].Add((a, b)); done++;
                    }
                    catch (Exception ex) { st.RollBack(); Log.Write($"Dimension {c.Key} in '{f.V.Name}': {ex.Message}"); }
                }
            }
            Made = done;
            Log.Write($"Dimensions in '{f.V.Name}': {done} of {chains.Select(c => c.Key).Distinct().Count()}");
        }

        /// <summary>Beam end to the parallel face of the column, 1 to 60 mm: seen from the side of the beam.</summary>
        static void Gaps(Frame f, List<Element> members, List<Chain> chains)
        {
            foreach (var col in members.Where(Pairs.IsColumn))
                foreach (var beam in members.Where(m => !Pairs.IsColumn(m)))
                    foreach (var e in GeoUtil.PlanarFaces(beam).Where(q => q.Ref != null && GeoUtil.Parallel(q.Normal, f.X)))
                    {
                        if (!(beam.Location is LocationCurve lc) || !(lc.Curve is Line ln) || !GeoUtil.Parallel(ln.Direction, f.X)) break;
                        var near = GeoUtil.PlanarFaces(col).Where(q => q.Ref != null && q.Normal.DotProduct(e.Normal) < -0.9995)
                            .Select(q => (q, d: (q.Origin - e.Origin).DotProduct(e.Normal))).Where(x => x.d > U.Ft(1) && x.d < U.Ft(60)).OrderBy(x => x.d).FirstOrDefault();
                        if (near.q == null) continue;
                        var s = new[] { new Spot { At = f.Px(near.q.Origin), Ref = near.q.Ref }, new Spot { At = f.Px(e.Origin), Ref = e.Ref } }.OrderBy(x => x.At).ToList();
                        var bb = beam.get_BoundingBox(null);
                        chains.Add(new Chain { Spots = s, Vertical = false, Mid = f.Py((bb.Min + bb.Max) / 2), Rank = 0 });
                    }
        }

        static string Dir(XYZ d) { if (d.X < -1e-6 || Math.Abs(d.X) <= 1e-6 && (d.Y < -1e-6 || Math.Abs(d.Y) <= 1e-6 && d.Z < 0)) d = -d; return $"{Math.Round(d.X, 3)};{Math.Round(d.Y, 3)};{Math.Round(d.Z, 3)}"; }

        /// <summary>The bolt goes through this part: a short piece of its axis inside the solid's extents, right beside the hole.</summary>
        static bool Goes(FamilyInstance b, XYZ axis, FamilyInstance part)
        {
            var p = ((LocationPoint)b.Location).Point; double grip = ParamNames.Get(b, ParamNames.Grip)?.AsDouble() ?? 0;
            double r = U.Ft((FamilyService.TypeLength(b.Symbol, "d") is double d ? U.Mm(d) : 20) * 0.5 + 6);
            var side = Math.Abs(axis.Z) < 0.9 ? XYZ.BasisZ.CrossProduct(axis).Normalize() : XYZ.BasisX.CrossProduct(axis).Normalize(); var up = axis.CrossProduct(side);
            // the head stands beyond the package: on its side the bolt reaches grip + washer + head from the host face
            double T(string n) => FamilyService.TypeLength(b.Symbol, n) ?? 0; var z = b.GetTransform().BasisZ.Normalize();
            var (mn, mx) = GeoUtil.Extents(b, p, z, side, up); double want = grip + T("h") + T("k");
            var way = Math.Abs(-mn[0] - want) <= Math.Abs(mx[0] - want) ? -z : z;
            foreach (var o in new[] { side, up, -side, -up })
            {
                var q = p + o * r; var ln = Line.CreateBound(q - way * U.Ft(1), q + way * (Math.Max(grip, U.Ft(5)) + U.Ft(1)));
                foreach (var s in GeoUtil.Solids(part))
                    try { if (s.IntersectWithCurve(ln, new SolidCurveIntersectionOptions()) is SolidCurveIntersection x && x.SegmentCount > 0 && x.GetCurveSegment(0).Length > U.Ft(2)) return true; } catch { }
            }
            return false;
        }

        /// <summary>A beam or a column that the bolt does not go through stands between it and the cutting plane of the view: the bolt is not seen.</summary>
        static bool Behind(Frame f, FamilyInstance b, List<Element> members)
        {
            var p = ((LocationPoint)b.Location).Point; double depth = (p - f.V.Origin).DotProduct(f.Look); if (depth < U.Ft(2)) return false;
            var t = b.GetTransform(); double own = (ParamNames.Get(b, ParamNames.Grip)?.AsDouble() ?? 0) + U.Ft(1);
            // beside the bolt hole, away from its own package
            var o = p + f.X * U.Ft((FamilyService.TypeLength(b.Symbol, "d") is double d ? U.Mm(d) : 20) * 0.5 + 6);
            double near = depth - own; if (near < U.Ft(2)) return false;
            var ln = Line.CreateBound(o - f.Look * depth, o - f.Look * own);
            foreach (var m in members)
                foreach (var s in GeoUtil.Solids(m))
                    try { if (s.IntersectWithCurve(ln, new SolidCurveIntersectionOptions()) is SolidCurveIntersection x && x.SegmentCount > 0) return true; } catch (Autodesk.Revit.Exceptions.ApplicationException) { }
            return false;
        }

        /// <summary>A bolt lying across the view: its head or its nut is beyond the cutting plane and no beam or column stands before it.</summary>
        static bool EndSeen(Frame f, FamilyInstance b, List<Element> members)
        {
            var p = ((LocationPoint)b.Location).Point; var z = b.GetTransform().BasisZ.Normalize();
            double depth = (p - f.V.Origin).DotProduct(f.Look); if (depth < -U.Ft(5)) return false;      // cut away
            if (depth < U.Ft(2)) return true;                                                          // cut along its axis
            var (mn, mx) = GeoUtil.Extents(b, p, z, f.Look, z.CrossProduct(f.Look));
            foreach (double end in new[] { mn[0] + U.Ft(2), mx[0] - U.Ft(2) })
            {
                var o = p + z * end; var ln = Line.CreateBound(o - f.Look * depth, o); bool free = true;
                foreach (var s in members.SelectMany(GeoUtil.Solids))
                    try { if (s.IntersectWithCurve(ln, new SolidCurveIntersectionOptions()) is SolidCurveIntersection x && x.SegmentCount > 0) { free = false; break; } } catch (Autodesk.Revit.Exceptions.ApplicationException) { }
                if (free) return true;
            }
            return false;
        }

        /// <summary>Centre plane of the bolt square to a.</summary>
        static Reference Centre(FamilyInstance b, XYZ a)
        {
            var t = b.GetTransform();
            var kind = GeoUtil.Parallel(t.BasisX, a) ? FamilyInstanceReferenceType.CenterLeftRight : GeoUtil.Parallel(t.BasisY, a) ? FamilyInstanceReferenceType.CenterFrontBack : (FamilyInstanceReferenceType?)null;
            return kind == null ? null : b.GetReferences(kind.Value).FirstOrDefault();
        }

        static List<Spot> Apart(IEnumerable<Spot> all)
        {
            var res = new List<Spot>(); foreach (var s in all.OrderBy(s => s.At)) if (res.Count == 0 || s.At - res[res.Count - 1].At > U.Ft(0.5)) res.Add(s);
            return res;
        }

        static double Width(double v, double text, Frame f) => (Math.Round(U.Mm(v)).ToString().Length * 0.75 + 0.8) * text * f.Paper;
        /// <summary>What a number written beyond the end of its chain takes there.</summary>
        static double Room(double v, double text, Frame f) => Width(v, text, f) * 1.15;
        /// <summary>The number of the first or last segment is wider than it and is written beyond the end of the chain: not where a section mark of the
        /// neighbouring view stands, at the edge of the picture (then it goes one line further out).</summary>
        static bool Beyond(Frame f, Chain c, double v, bool atEnd, double text)
        {
            if (Width(v, text, f) <= v) return false; const double mark = 8;     // mm on paper
            double end = atEnd ? c.Spots.Last().At + Room(v, text, f) : c.Spots[0].At - Room(v, text, f);
            return atEnd ? end < (c.Vertical ? f.Y1 : f.X1) - mark * f.Paper : end > (c.Vertical ? f.Y0 : f.X0) + mark * f.Paper;
        }

        /// <summary>Overall height and width of a beam or a column that the view shows cut across, once per section (Pavel 2026-12-25: no web and flange
        /// thicknesses, they come with the section).</summary>
        static void Sections(Frame f, List<Element> members, List<Chain> chains)
        {
            var seen = new HashSet<string>();
            foreach (var m in members)
                try
                {
                    var axis = Section.AxisOf(m, out _, out _); if (axis == null || Math.Abs(axis.Normalize().DotProduct(f.Look)) < 0.9995) continue;
                    var (mn, mx) = GeoUtil.Extents(m, f.V.Origin, f.Look, f.X, f.Y); if (mn[0] > -U.Ft(1) || mx[0] < U.Ft(1)) continue;      // it does not cross the cutting plane
                    double ox = f.V.Origin.DotProduct(f.X) - f.O.DotProduct(f.X), oy = f.V.Origin.DotProduct(f.Y) - f.O.DotProduct(f.Y);
                    var faces = GeoUtil.PlanarFaces(m).Where(q => q.Ref != null).ToList();
                    foreach (bool vertical in new[] { true, false })
                    {
                        var a = vertical ? f.Y : f.X; double At(XYZ p) => vertical ? f.Py(p) : f.Px(p);
                        var sides = faces.Where(q => GeoUtil.Parallel(q.Normal, a)).Select(q => new Spot { At = At(q.Origin), Ref = q.Ref }).OrderBy(s => s.At).ToList();
                        if (sides.Count < 2) continue;
                        var row = new List<Spot> { sides[0], sides.Last() }; double size = row[1].At - row[0].At, whole = vertical ? mx[2] - mn[2] : mx[1] - mn[1];
                        // a cope or a turned section: these faces are not the outside of the section
                        if (size < U.Ft(20) || Math.Abs(size - whole) > U.Ft(1) || !seen.Add(m.GetTypeId() + "|" + Math.Round(U.Mm(size)))) continue;
                        chains.Add(new Chain { Spots = row, Vertical = vertical, Rank = 1, Mid = vertical ? (mn[1] + mx[1]) / 2 + ox : (mn[2] + mx[2]) / 2 + oy });
                    }
                }
                catch (Exception ex) { Log.Write($"Section size of {Ids.Value(m.Id)}: {ex.Message}"); }
        }

        /// <summary>Numbers wider than their segment go outside: at the ends beyond the last mark, inside the chain one line further out.</summary>
        static void Spread(Dimension d, Chain c, Frame f, double text)
        {
            var along = c.Vertical ? f.Y : f.X; var outward = c.Vertical ? -f.X : f.Y;                    // text of vertical dimensions stands to the left of the line
            double Width(double v) => NodeAnnotations.Width(v, text, f); double up = 1.3 * text * f.Paper;
            if (d.NumberOfSegments == 0)
            {
                double v = d.Value ?? 0; if (Width(v) > v && d.IsTextPositionAdjustable()) d.TextPosition += Beyond(f, c, v, true, text) ? along * (v / 2 + Width(v) * 0.6) : outward * up;
                return;
            }
            var segs = d.Segments.Cast<DimensionSegment>().OrderBy(s => s.Origin.DotProduct(along)).ToList();
            for (int i = 0; i < segs.Count; i++)
            {
                double v = segs[i].Value ?? 0; if (Width(v) <= v || !segs[i].IsTextPositionAdjustable()) continue;
                double w = v / 2 + Width(v) * 0.6;
                segs[i].TextPosition += i == 0 && Beyond(f, c, v, false, text) ? -along * w : i == segs.Count - 1 && Beyond(f, c, v, true, text) ? along * w : outward * up;
            }
        }
    }
}
