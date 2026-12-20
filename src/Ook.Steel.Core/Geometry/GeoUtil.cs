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
        public static List<Solid> Solids(Element e)
        {
            var res = new List<Solid>();
            Collect(e.get_Geometry(Opt(false)), res, Transform.Identity, true);
            return res;
        }

        static void Collect(GeometryElement ge, List<Solid> res, Transform t, bool instanceGeo)
        {
            if (ge == null) return;
            foreach (var o in ge)
            {
                if (o is Solid s && s.Volume > 1e-9) res.Add(t.IsIdentity ? s : SolidUtils.CreateTransformed(s, t));
                else if (o is GeometryInstance gi) Collect(gi.GetInstanceGeometry(), res, t, true);
            }
        }

        /// <summary>Planar faces with hosting references. For geometry instances the reference comes from symbol geometry
        /// (same enumeration order as instance geometry).</summary>
        public static List<FaceInfo> PlanarFaces(Element e)
        {
            var res = new List<FaceInfo>();
            var ge = e.get_Geometry(Opt(true));
            if (ge == null) return res;
            foreach (var o in ge)
            {
                if (o is Solid s && s.Volume > 1e-9) AddFaces(s, null, Transform.Identity, res);
                else if (o is GeometryInstance gi)
                {
                    var tr = gi.Transform;
                    var sym = gi.GetSymbolGeometry().OfType<Solid>().Where(x => x.Volume > 1e-9).ToList();
                    foreach (var ss in sym) AddFaces(ss, ss, tr, res);
                }
            }
            return res;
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

        public static List<double> CylinderRadii(Element e, XYZ axis)
        {
            var res = new List<double>();
            foreach (var s in Solids(e))
                foreach (Face f in s.Faces)
                    if (f is CylindricalFace cf)
                    {
                        var ax = cf.Axis;
                        if (ax != null && Math.Abs(ax.Normalize().DotProduct(axis)) > 0.99) res.Add(cf.get_Radius(0).GetLength());
                    }
            return res;
        }

        /// <summary>Cylindrical faces coaxial with 'axis': radius and a point on the cylinder axis (world), largest first.</summary>
        public static List<(double r, XYZ origin)> Cylinders(Element e, XYZ axis)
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
