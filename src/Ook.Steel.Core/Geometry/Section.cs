using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;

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

        public double H => DMax - DMin;
        public double B => WMax - WMin;
        public double Tw => Web2 - Web1;
        public double WebCenter => (Web1 + Web2) / 2;

        public override string ToString() =>
            $"h={U.F(U.Mm(H))} b={U.F(U.Mm(B))} tw={U.F(U.Mm(Tw))} tf={U.F(U.Mm(TfMax))}/{U.F(U.Mm(TfMin))} r={U.F(U.Mm(R))}";

        /// <summary>Position of the outer face along direction dir (dir must be ±D or ±W).</summary>
        public double Outer(XYZ dir)
        {
            if (GeoUtil.Parallel(dir, D)) return dir.DotProduct(D) > 0 ? DMax : -DMin;
            return dir.DotProduct(W) > 0 ? WMax : -WMin;
        }
        public double FlangeT(XYZ dirAlongD) => dirAlongD.DotProduct(D) > 0 ? TfMax : TfMin;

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

        public static Section Read(Element e)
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

            var faces = GeoUtil.PlanarFaces(e);
            if (faces.Count == 0) throw new OokException($"Could not read geometry of element {Ids.Value(e.Id)}.");
            double tol = U.Ft(0.5);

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
            if (pd.Count < 2 || pw.Count < 2) throw new OokException("Profile not recognised (need an I or H section).");
            var s = new Section { Element = e, Origin = origin, Axis = axis, D = D, W = W };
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
                s.Box = true; s.WallT = tW1; s.R = 0;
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
