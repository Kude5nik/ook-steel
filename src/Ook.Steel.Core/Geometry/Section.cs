using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Geometry
{
    /// <summary>I/H-section dimensions read from element geometry. Positions (in feet) are measured from Origin
    /// (a point on the member's location line) along D (depth, normal of flange faces) and W (width, normal of web faces).</summary>
    public class Section
    {
        public Element Element;
        public XYZ Origin, Axis, D, W;
        public double DMin, DMax, WMin, WMax;     // outer extents
        public double Web1, Web2;                 // web face positions along W (Web1 < Web2)
        public double TfMax, TfMin;               // flange thickness at DMax side and DMin side
        public double R;                          // root radius (0 if none)
        /// <summary>Square/rectangular hollow section (SHS/RHS): the "web faces" found are the inner faces of the side walls.</summary>
        public bool Box;
        public double WallT;                      // box: wall thickness
        public double CornerR;                    // box: outer corner radius (0 if sharp)
        public double WallD, WallW;               // box: thickness of the walls whose normal is D / W (a box of two channels has two different ones)
        /// <summary>Two channels in one family (PairSection), or an I-section with tapered flanges, which looks the same when the channels are
        /// joined into one solid. Back to back: Web1/Web2 are the outer faces of the double web, D runs along the webs. Box: D is the normal of
        /// the flanges, where the seams are.</summary>
        public PairSection Pair;
        /// <summary>Made of two channels or of plates: the note about seams and battens applies.</summary>
        public bool Built;
        /// <summary>Thickness of one web (a double web counts once), for welds.</summary>
        public double WebOne => Pair != null && !Pair.Box ? U.Ft(Pair.Web) : Tw;
        /// <summary>Channel (UPN, UPE, ДСТУ 3436): web at one side of the section, both flanges on the other side. TfMax/TfMin are the
        /// thicknesses at half the flange width; R is measured so that tf + R is where the flat part of the web starts.</summary>
        public bool Channel;
        public bool BackAtMax;                    // channel: the flat back of the web lies at WMax (else at WMin)
        public double RootR;                      // channel: root radius between web and flange (0 if none)
        public double Taper;                      // channel: slope of the inner flange faces (0.08 = 8 %; 0: parallel flanges)
        double _aMax, _bMax, _aMin, _bMin;        // channel: inner flange faces d = a + b·w at the DMax / DMin side

        public double H => DMax - DMin;
        public double B => WMax - WMin;
        public double Tw => Web2 - Web1;
        public double WebCenter => (Web1 + Web2) / 2;

        public override string ToString() =>
            $"h={U.F(U.Mm(H))} b={U.F(U.Mm(B))} tw={U.F(U.Mm(Tw))} tf={U.F(U.Mm(TfMax))}/{U.F(U.Mm(TfMin))} r={U.F(U.Mm(R))}" + (Channel ? $" channel, taper {U.F(100 * Taper)} %, root {U.F(U.Mm(RootR))}" : "");

        /// <summary>Channel section, recognised from its faces: the flat back is the only face looking its way, the web inner face lies
        /// close behind it, and both flanges run over the full width. Null for any other section (I, tube, angle, T, lipped C).</summary>
        static Section ReadChannel(Element e, List<FaceInfo> faces, XYZ origin, XYZ axis, XYZ c1, XYZ c2)
        {
            double tol = U.Ft(0.5);
            var side = faces.Where(f => Math.Abs(f.Normal.DotProduct(axis)) < 0.02).ToList();
            foreach (var (back, dd) in new[] { (c1, c2), (-c1, c2), (c2, c1), (-c2, c1) })
            {
                double P(FaceInfo f, XYZ dir) => (f.Origin - origin).DotProduct(dir);
                List<FaceInfo> Facing(XYZ dir) => side.Where(f => f.Normal.DotProduct(dir) > 0.9995).ToList();
                var bk = Facing(back); var opp = Facing(-back); var tops = Facing(dd); var bots = Facing(-dd);
                if (bk.Count == 0 || opp.Count == 0 || tops.Count == 0 || bots.Count == 0) continue;
                double pb = bk.Max(f => P(f, back));
                if (bk.Any(f => P(f, back) < pb - tol)) continue;            // I, tube, lipped C: more faces look the same way
                double tip = opp.Min(f => P(f, back)), b = pb - tip;
                var inner = opp.Where(f => P(f, back) > tip + tol).OrderByDescending(f => f.Area).FirstOrDefault();
                if (inner == null || pb - P(inner, back) > 0.4 * b) continue;
                double hi = tops.Max(f => P(f, dd)), lo = -bots.Max(f => P(f, -dd)), h = hi - lo;
                double aBack = bk.Sum(f => f.Area);
                double aTop = tops.Where(f => P(f, dd) > hi - tol).Sum(f => f.Area), aBot = bots.Where(f => -P(f, -dd) < lo + tol).Sum(f => f.Area);
                if (inner.Area < 0.4 * aBack || aTop < 0.6 * aBack * b / h || aBot < 0.6 * aBack * b / h) continue; // angle, T

                var s = new Section { Element = e, Origin = origin, Axis = axis, Channel = true, D = dd.Z < -1e-6 ? -dd : dd };
                s.W = axis.CrossProduct(s.D).Normalize();
                bool up = s.D.DotProduct(dd) > 0; s.DMax = up ? hi : -lo; s.DMin = up ? lo : -hi;
                s.BackAtMax = back.DotProduct(s.W) > 0;
                double webIn = P(inner, back);
                if (s.BackAtMax) { s.WMax = pb; s.WMin = tip; s.Web1 = webIn; s.Web2 = pb; }
                else { s.WMin = -pb; s.WMax = -tip; s.Web1 = -pb; s.Web2 = -webIn; }
                // inner flange faces, parallel or tapered: d = a + b·w
                double mid = (s.WMin + s.WMax) / 2, dm = (s.DMin + s.DMax) / 2;
                (double a, double b, double area) Inner(int sg)
                {
                    (double, double, double) best = (0, 0, 0);
                    foreach (var f in side.Where(f => -sg * f.Normal.DotProduct(s.D) > 0.97))
                    {
                        double nd = f.Normal.DotProduct(s.D), a = (f.Origin - origin).DotProduct(f.Normal) / nd, k = -f.Normal.DotProduct(s.W) / nd;
                        double d = a + k * mid;
                        if (sg * (d - dm) <= 0 || f.Area <= best.Item3) continue;
                        best = (a, k, f.Area);
                    }
                    return best;
                }
                var im = Inner(1); var il = Inner(-1);
                if (im.area <= 0 || il.area <= 0) continue;
                (s._aMax, s._bMax, _) = im; (s._aMin, s._bMin, _) = il;
                s.TfMax = s.FlangeTAt(s.D, mid); s.TfMin = s.FlangeTAt(-s.D, mid);
                if (s.TfMax < tol || s.TfMin < tol || s.TfMax > 0.3 * s.H || s.TfMin > 0.3 * s.H) continue;
                s.Taper = Math.Max(Math.Abs(s._bMax), Math.Abs(s._bMin));
                // flat part of the web between the root radii
                var ds = new List<double>();
                foreach (EdgeArray loop in inner.Face.EdgeLoops)
                    foreach (Edge ed in loop)
                        ds.AddRange(ed.Tessellate().Select(q => (inner.ToWorld.OfPoint(q) - origin).DotProduct(s.D)));
                if (ds.Count > 0) s.R = Math.Max(0, Math.Max(s.DMax - s.TfMax - ds.Max(), ds.Min() - s.DMin - s.TfMin));
                if (s.R > s.H / 4) s.R = 0;
                s.RootR = GeoUtil.CylinderRadii(e, axis).Where(x => x < s.H / 4).DefaultIfEmpty(0).Max();
                return s;
            }
            return null;
        }

        /// <summary>Column of two channels, or null. An open one (battens) is refused.</summary>
        static Section ReadPair(Element e, List<FaceInfo> faces, XYZ origin, XYZ axis, XYZ c1, XYZ c2)
        {
            const double mm2 = 304.8 * 304.8;
            var fs = faces.Where(f => Math.Abs(f.Normal.DotProduct(axis)) < 0.02).Select(f => new PairSection.F
            {
                Nx = f.Normal.DotProduct(c1), Ny = f.Normal.DotProduct(c2), X = U.Mm((f.Origin - origin).DotProduct(c1)), Y = U.Mm((f.Origin - origin).DotProduct(c2)),
                Area = f.Area * mm2, Len = U.Mm(GeoUtil.Along(f.Face, f.ToWorld, axis))
            }).ToList();
            var p = PairSection.Read(fs); if (p == null) return null;
            if (p.Open) throw new OokException("Two channels with a gap (battens or lacing) are not supported.");
            XYZ x = p.Swapped ? c2 : c1, y = p.Swapped ? c1 : c2;
            var s = new Section { Element = e, Origin = origin, Axis = axis, Pair = p, D = y.Z < -1e-6 ? -y : y };
            s.W = axis.CrossProduct(s.D).Normalize();
            bool up = s.D.DotProduct(y) > 0, right = s.W.DotProduct(x) > 0;
            (s.DMin, s.DMax) = up ? (U.Ft(p.Y0), U.Ft(p.Y1)) : (-U.Ft(p.Y1), -U.Ft(p.Y0));
            (s.TfMax, s.TfMin) = up ? (U.Ft(p.TfTop), U.Ft(p.TfBot)) : (U.Ft(p.TfBot), U.Ft(p.TfTop));
            (s.WMin, s.WMax) = right ? (U.Ft(p.X0), U.Ft(p.X1)) : (-U.Ft(p.X1), -U.Ft(p.X0));
            (s.Web1, s.Web2) = right ? (U.Ft(p.W1), U.Ft(p.W2)) : (-U.Ft(p.W2), -U.Ft(p.W1));
            if (p.Box) { s.Box = true; s.WallW = U.Ft(p.Web); s.WallD = Math.Min(s.TfMax, s.TfMin); s.WallT = Math.Min(s.WallW, s.WallD); }
            else s.R = U.Ft(p.R);
            Log.Write($"Two channels or tapered flanges: {(p.Box ? "box" : "back to back")}, web {U.F(p.Web)}, flange {U.F(p.TfTop)}, taper {U.F(100 * p.Taper)} %, gap {U.F(p.Gap)}, two parts {p.Parts}");
            return s;
        }

        /// <summary>Position of the outer face along direction dir (dir must be ±D or ±W).</summary>
        public double Outer(XYZ dir)
        {
            if (GeoUtil.Parallel(dir, D)) return dir.DotProduct(D) > 0 ? DMax : -DMin;
            return dir.DotProduct(W) > 0 ? WMax : -WMin;
        }
        public double FlangeT(XYZ dirAlongD) => dirAlongD.DotProduct(D) > 0 ? TfMax : TfMin;
        /// <summary>Flange thickness at position w along W (the same everywhere unless the flanges are tapered).</summary>
        public double FlangeTAt(XYZ dirAlongD, double w)
        {
            if (Pair != null && !Pair.Box) return U.Ft(PairSection.At(U.Mm(FlangeT(dirAlongD)), Pair.Taper, Pair.Mid, false, Math.Max(U.Mm(Tw) / 2, Math.Min(U.Mm(B) / 2, U.Mm(Math.Abs(w - WebCenter))))));
            if (!Channel) return FlangeT(dirAlongD);
            w = Math.Max(WMin, Math.Min(WMax, w));
            return dirAlongD.DotProduct(D) > 0 ? DMax - (_aMax + _bMax * w) : _aMin + _bMin * w - DMin;
        }

        public static XYZ AxisOf(Element e, out XYZ origin, out Curve curve)
        {
            curve = null; origin = null;
            if (e.Location is LocationCurve lc && lc.Curve is Line ln)
            {
                curve = ln; origin = ln.GetEndPoint(0);
                return (ln.GetEndPoint(1) - ln.GetEndPoint(0)).Normalize();
            }
            if (e.Location is LocationPoint lp)
            {
                origin = lp.Point;
                return XYZ.BasisZ;
            }
            throw new OokException($"Element {Ids.Value(e.Id)} has no straight location line.");
        }

        public static Section Read(Element e) => Measure.Of(e, "section", () => ReadNow(e));
        static Section ReadNow(Element e)
        {
            var axis = AxisOf(e, out var origin, out _);
            var fi = e as FamilyInstance;
            var cands = new List<XYZ>();
            if (fi != null)
            {
                var t = fi.GetTransform();
                foreach (var b in new[] { t.BasisX, t.BasisY, t.BasisZ })
                    if (Math.Abs(b.Normalize().DotProduct(axis)) < 0.05) cands.Add(b.Normalize());
            }
            if (cands.Count < 2)
            {
                var helper = Math.Abs(axis.Z) > 0.9 ? XYZ.BasisX : XYZ.BasisZ;
                var a = axis.CrossProduct(helper).Normalize();
                cands = new List<XYZ> { a, axis.CrossProduct(a).Normalize() };
            }
            // make exactly perpendicular
            var c1 = (cands[0] - axis * cands[0].DotProduct(axis)).Normalize();
            var c2 = axis.CrossProduct(c1).Normalize();

            var faces = GeoUtil.SectionFaces(e, axis);
            if (faces.Count == 0) throw new OokException($"Could not read geometry of element {Ids.Value(e.Id)}.");
            double tol = U.Ft(0.5);
            var ch = ReadChannel(e, faces, origin, axis, c1, c2);
            if (ch != null) return ch;

            bool channels = System.Text.RegularExpressions.Regex.IsMatch(fi?.Symbol?.FamilyName ?? "", "швел|channel", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            var pair = ReadPair(e, faces, origin, axis, c1, c2);
            if (pair != null) { pair.Built = pair.Pair.Parts || pair.Pair.Box || channels; return pair; }

            List<double> Pos(XYZ dir) => faces.Where(f => GeoUtil.Parallel(f.Normal, dir))
                .Select(f => (f.Origin - origin).DotProduct(dir)).OrderBy(x => x).ToList();
            double ExtremeArea(XYZ dir)
            {
                var fs = faces.Where(f => GeoUtil.Parallel(f.Normal, dir)).ToList();
                if (fs.Count == 0) return 0;
                var mx = fs.Max(f => (f.Origin - origin).DotProduct(dir));
                return fs.Where(f => (f.Origin - origin).DotProduct(dir) > mx - tol).Sum(f => f.Area);
            }
            // depth direction: the one whose extreme faces (flange outer faces) are larger
            XYZ D = ExtremeArea(c1) + ExtremeArea(-c1) >= ExtremeArea(c2) + ExtremeArea(-c2) ? c1 : c2;
            XYZ W = D.IsAlmostEqualTo(c1) ? c2 : c1;
            // keep D pointing "up" where possible, W right-handed
            if (D.Z < -1e-6) D = -D;
            W = axis.CrossProduct(D).Normalize();

            var pd = Pos(D); var pw = Pos(W);
            if (pd.Count < 2 || pw.Count < 2) throw new OokException("Profile not recognised (need an I, H or channel section).");
            var s = new Section { Element = e, Origin = origin, Axis = axis, D = D, W = W, Built = channels };
            s.DMin = pd.First(); s.DMax = pd.Last(); s.WMin = pw.First(); s.WMax = pw.Last();

            var innerW = pw.Where(x => x > s.WMin + tol && x < s.WMax - tol).Distinct().ToList();
            double mid = (s.WMin + s.WMax) / 2;
            var left = innerW.Where(x => x <= mid + tol).ToList();
            var right = innerW.Where(x => x >= mid - tol).ToList();
            if (left.Count == 0 || right.Count == 0) throw new OokException("Profile not recognised: web faces not found (need an I or H section).");
            s.Web1 = left.Max(); s.Web2 = right.Where(x => x > s.Web1 + tol).DefaultIfEmpty(double.NaN).Min();
            if (double.IsNaN(s.Web2)) throw new OokException("Profile not recognised: web thickness not found.");

            var innerD = pd.Where(x => x > s.DMin + tol && x < s.DMax - tol).ToList();
            if (innerD.Count == 0) throw new OokException("Profile not recognised: flange inner faces not found.");
            s.TfMax = s.DMax - innerD.Max();
            s.TfMin = innerD.Min() - s.DMin;

            var radii = GeoUtil.CylinderRadii(e, axis);
            // hollow box: inner wall faces lie close to the outer faces on all four sides (an I-section has its web faces near the middle)
            double tW1 = s.Web1 - s.WMin, tW2 = s.WMax - s.Web2;
            if (tW1 < 0.3 * s.B && tW2 < 0.3 * s.B && s.TfMax < 0.3 * s.H && s.TfMin < 0.3 * s.H
                && Math.Abs(tW1 - tW2) < tol && Math.Abs(tW1 - s.TfMax) < tol && Math.Abs(tW1 - s.TfMin) < tol)
            {
                s.Box = true; s.WallT = s.WallD = s.WallW = tW1; s.R = 0;
                var outer = radii.Where(x => x < Math.Min(s.H, s.B) / 2 - 1e-6).ToList();
                s.CornerR = outer.Count > 0 ? outer.Max() : 0;
                if (s.CornerR > s.WallT * 3.5) s.CornerR = 0; // not a corner (should not happen)
                return s;
            }
            s.R = radii.Count > 0 ? radii.Min() : 0;
            if (s.R > s.H / 4) s.R = 0;
            return s;
        }
    }
}
