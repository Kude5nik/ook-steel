using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Geometry
{
    /// <summary>A planar face of an element in world coordinates, with a reference usable for hosting.</summary>
    public class FaceInfo
    {
        public XYZ Normal;      // world, outward
        public XYZ Origin;      // a point on the face, world
        public double Area;
        public Reference Ref;   // may be null
        public Face Face;       // instance-space face (for projection)
        public Transform ToWorld = Transform.Identity; // transform applied to Face to get world coords
    }

    public static class GeoUtil
    {
        public static Options Opt(bool refs = true) => new Options { ComputeReferences = refs, DetailLevel = ViewDetailLevel.Fine, IncludeNonVisibleObjects = false };

        /// <summary>All solids of an element in world coordinates.</summary>
        public static List<Solid> Solids(Element e) => Measure.Of(e, "solids", () => SolidsNow(e));
        static List<Solid> SolidsNow(Element e)
        {
            var res = new List<Solid>();
            Collect(Native.Keep(e.get_Geometry(Opt(false))), res, Transform.Identity, true);
            return res;
        }

        static void Collect(GeometryElement ge, List<Solid> res, Transform t, bool instanceGeo)
        {
            if (ge == null) return;
            foreach (var o in ge)
            {
                if (o is Solid s && s.Volume > 1e-9) res.Add(t.IsIdentity ? s : Native.Keep(SolidUtils.CreateTransformed(s, t)));
                else if (o is GeometryInstance gi) Collect(Native.Keep(gi.GetInstanceGeometry()), res, t, true);
            }
        }

        /// <summary>Planar faces with hosting references. For geometry instances the reference comes from symbol geometry
        /// (same enumeration order as instance geometry).</summary>
        public static List<FaceInfo> PlanarFaces(Element e) => Measure.Of(e, "faces", () => PlanarFacesNow(e));
        static List<FaceInfo> PlanarFacesNow(Element e)
        {
            var res = new List<FaceInfo>();
            var ge = Native.Keep(e.get_Geometry(Opt(true)));
            if (ge == null) return res;
            foreach (var o in ge)
            {
                if (o is Solid s && s.Volume > 1e-9) AddFaces(s, null, Transform.Identity, res);
                else if (o is GeometryInstance gi)
                {
                    var tr = gi.Transform;
                    var sym = Native.Keep(gi.GetSymbolGeometry()).OfType<Solid>().Where(x => x.Volume > 1e-9).ToList();
                    foreach (var ss in sym) AddFaces(ss, ss, tr, res);
                }
            }
            return res;
        }

        /// <summary>Planar faces that describe the section of a member. Some column families have a base or head plate inside: its narrow edges
        /// (shorter than 60 mm along the axis) are left out when the member itself is longer.</summary>
        public static List<FaceInfo> SectionFaces(Element e, XYZ axis) => Measure.Of(e, "section faces " + Measure.Key(axis), () => SectionFacesNow(e, axis));
        static List<FaceInfo> SectionFacesNow(Element e, XYZ axis)
        {
            var all = PlanarFaces(e); var plate = PlateEdges(e, axis, all);
            return plate.Count == 0 ? all : all.Except(plate).ToList();
        }
        /// <summary>Narrow edges of the base or head plate inside a member family (see SectionFaces); empty for an ordinary member.</summary>
        public static List<FaceInfo> PlateEdges(Element e, XYZ axis, List<FaceInfo> all = null)
        {
            var plate = (all ?? PlanarFaces(e)).Where(f => Math.Abs(f.Normal.DotProduct(axis)) < 0.02 && Along(f.Face, f.ToWorld, axis) < U.Ft(PlateEdge)).ToList();
            if (plate.Count == 0) return plate;
            var (mn, mx) = Extents(e, XYZ.Zero, axis, axis, axis);
            return mx[0] - mn[0] < U.Ft(4 * PlateEdge) ? new List<FaceInfo>() : plate;
        }
        const double PlateEdge = 60;
        /// <summary>The member has flat sides along its length (I, box, channel). The short faces of a notch, as a coping leaves them in a round tube, do not count.</summary>
        public static bool FlatSides(Element e, XYZ axis) => Measure.Of(e, "flat sides " + Measure.Key(axis), () =>
        {
            var (mn, mx) = Extents(e, XYZ.Zero, axis, axis, axis);
            return SectionFaces(e, axis).Any(f => Math.Abs(f.Normal.DotProduct(axis)) < 0.01 && Along(f.Face, f.ToWorld, axis) > (mx[0] - mn[0]) / 2);
        });
        /// <summary>Length of a face along a direction.</summary>
        internal static double Along(Face f, Transform tr, XYZ axis)
        {
            double lo = double.MaxValue, hi = double.MinValue;
            foreach (EdgeArray loop in f.EdgeLoops)
                foreach (Edge ed in loop)
                    foreach (var p in ed.Tessellate()) { double v = tr.OfPoint(p).DotProduct(axis); lo = Math.Min(lo, v); hi = Math.Max(hi, v); }
            return hi > lo ? hi - lo : 0;
        }

        static void AddFaces(Solid s, Solid symbolSolid, Transform tr, List<FaceInfo> res)
        {
            foreach (Face f in s.Faces)
            {
                if (!(f is PlanarFace pf)) continue;
                res.Add(new FaceInfo
                {
                    Normal = tr.OfVector(pf.FaceNormal).Normalize(),
                    Origin = tr.OfPoint(pf.Origin),
                    Area = f.Area,
                    Ref = f.Reference,
                    Face = f,
                    ToWorld = tr
                });
            }
        }

        public static List<double> CylinderRadii(Element e, XYZ axis) => Measure.Of(e, "radii " + Measure.Key(axis), () => CylinderRadiiNow(e, axis));
        static List<double> CylinderRadiiNow(Element e, XYZ axis)
        {
            var res = new List<(double r, double len)>();
            foreach (var s in Solids(e))
                foreach (Face f in s.Faces)
                    if (f is CylindricalFace cf)
                    {
                        var ax = cf.Axis;
                        if (ax != null && Math.Abs(ax.Normalize().DotProduct(axis)) > 0.99) res.Add((cf.get_Radius(0).GetLength(), Along(f, Transform.Identity, axis)));
                    }
            // holes in a base plate are not root radii
            var longer = res.Where(x => x.len >= U.Ft(PlateEdge)).ToList();
            return (longer.Count > 0 ? longer : res).Select(x => x.r).ToList();
        }

        /// <summary>Cylindrical faces coaxial with 'axis': radius and a point on the cylinder axis (world), largest first.</summary>
        public static List<(double r, XYZ origin)> Cylinders(Element e, XYZ axis) => Measure.Of(e, "cylinders " + Measure.Key(axis), () => CylindersNow(e, axis));
        static List<(double r, XYZ origin)> CylindersNow(Element e, XYZ axis)
        {
            var res = new List<(double, XYZ)>();
            foreach (var s in Solids(e))
                foreach (Face f in s.Faces)
                    if (f is CylindricalFace cf && cf.Axis != null && Math.Abs(cf.Axis.Normalize().DotProduct(axis)) > 0.99)
                        res.Add((cf.get_Radius(0).GetLength(), cf.Origin));
            return res.OrderByDescending(x => x.Item1).ToList();
        }

        /// <summary>Extents of the solids of an element along three axes, relative to origin. Returns min/max per axis.</summary>
        public static (double[] min, double[] max) Extents(Element e, XYZ origin, XYZ a0, XYZ a1, XYZ a2)
        {
            var axes = new[] { a0, a1, a2 };
            var mn = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
            var mx = new[] { double.MinValue, double.MinValue, double.MinValue };
            foreach (var s in Solids(e))
                foreach (Edge ed in s.Edges)
                    foreach (var p in ed.Tessellate())
                        for (int i = 0; i < 3; i++)
                        {
                            var v = (p - origin).DotProduct(axes[i]);
                            if (v < mn[i]) mn[i] = v;
                            if (v > mx[i]) mx[i] = v;
                        }
            return (mn, mx);
        }

        public static bool Parallel(XYZ a, XYZ b, double tol = 0.9995) => Math.Abs(a.DotProduct(b)) > tol;

        /// <summary>Find the planar face with the given outward normal whose plane is nearest to point p.</summary>
        public static FaceInfo FaceAt(Element e, XYZ normal, XYZ p, double maxDist)
        {
            FaceInfo best = null; double bd = double.MaxValue;
            foreach (var f in PlanarFaces(e))
            {
                if (f.Ref == null || f.Normal.DotProduct(normal) < 0.9995) continue;
                var d = Math.Abs((p - f.Origin).DotProduct(normal));
                if (d > maxDist) continue;
                // prefer faces that actually contain the projection of p (by distance to the face)
                double inFace = 0;
                try
                {
                    var local = f.ToWorld.Inverse.OfPoint(p);
                    var r = f.Face.Project(local);
                    inFace = r == null ? 1e6 : r.Distance - d;
                }
                catch { inFace = 1e6; }
                var score = d + Math.Max(0, inFace);
                if (score < bd) { bd = score; best = f; }
            }
            return best;
        }
    }
}
