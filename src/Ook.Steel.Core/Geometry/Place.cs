using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Families;

namespace Ook.Steel.Core.Geometry
{
    /// <summary>Local right-handed frame: U, V, N unit vectors and origin O.</summary>
    public class LocalFrame
    {
        public XYZ O, U, V, N;
        public XYZ P(double xMm, double yMm, double zMm) => O + U * Core.U.Ft(xMm) + V * Core.U.Ft(yMm) + N * Core.U.Ft(zMm);
    }

    /// <summary>Places plates, bolts and welds on faces and corrects their position by measuring the result,
    /// so the plugin does not depend on where a family has its origin.</summary>
    public static class Place
    {
        static bool _boltLogged;
        static Parameter FindLengthParam(Element e, params string[] names)
        {
            foreach (var n in names) { var p = e.LookupParameter(n); if (p != null && !p.IsReadOnly && p.StorageType == StorageType.Double) return p; }
            return null;
        }

        static List<Parameter> FreeLengthParams(FamilyInstance fi)
        {
            var res = new List<Parameter>();
            foreach (Parameter p in fi.Parameters)
            {
                if (p.IsReadOnly || p.StorageType != StorageType.Double || p.Definition == null) continue;
                if (p.Definition is InternalDefinition idf && idf.BuiltInParameter != BuiltInParameter.INVALID) continue;
                try { if (p.Definition.GetDataType() != SpecTypeId.Length) continue; } catch { continue; }
                res.Add(p);
            }
            return res;
        }

        /// <summary>Box plate: size along f.U = lenMm (from 0), along f.V = widMm (from 0), thickness along +f.N from host face.
        /// The host face must contain f.O-plane with outward normal f.N... i.e. host face normal = f.N.</summary>
        public static bool DiagPlateCuts = true;
        public static FamilyInstance Plate(Document doc, Element hostElem, LocalFrame f, double lenMm, double widMm, double tMm, XYZ insidePoint, double nOffsetMm = 0)
        {
            var sym = FamilyService.PlateType(doc, tMm);
            // host: a face of hostElem in the plate plane; with no host element, an invisible sketch plane through insidePoint
            Reference hostRef; XYZ faceOrigin;
            if (hostElem != null)
            {
                var face = GeoUtil.FaceAt(hostElem, f.N, insidePoint, Core.U.Ft(2))
                           ?? throw new OokException($"Host face for plate not found on element {Ids.Value(hostElem.Id)}.");
                hostRef = face.Ref; faceOrigin = face.Origin;
            }
            else
            {
                var sp = SketchPlane.Create(doc, Plane.CreateByNormalAndOrigin(f.N, insidePoint));
                hostRef = sp.GetPlaneReference(); faceOrigin = insidePoint;
            }
            var loc = insidePoint - f.N * (insidePoint - faceOrigin).DotProduct(f.N);
            var fi = doc.Create.NewFamilyInstance(hostRef, loc, f.U, sym);
            var pl = FindLengthParam(fi, "Рзм.Длина", "Длина", "Length", "L");
            var pw = FindLengthParam(fi, "Рзм.Ширина", "Ширина", "Width", "B", "b");
            if (pl == null || pw == null)
            {
                var free = FreeLengthParams(fi);
                Log.Write("Plate params: " + string.Join(", ", free.Select(x => x.Definition.Name)));
                if (pl == null) pl = free.FirstOrDefault(x => x.Definition.Name.IndexOf("Длин", StringComparison.OrdinalIgnoreCase) >= 0 || x.Definition.Name.IndexOf("Length", StringComparison.OrdinalIgnoreCase) >= 0);
                if (pw == null) pw = free.FirstOrDefault(x => x.Definition.Name.IndexOf("Шир", StringComparison.OrdinalIgnoreCase) >= 0 || x.Definition.Name.IndexOf("Width", StringComparison.OrdinalIgnoreCase) >= 0);
            }
            if (pl == null || pw == null) throw new OokException("Plate family: length/width parameters not found.");
            pl.Set(Core.U.Ft(lenMm)); pw.Set(Core.U.Ft(widMm));
            doc.Regenerate();
            if (DiagPlateCuts)
            {
                DiagPlateCuts = false;
                try
                {
                    double Vol() { var v = fi.get_Parameter(BuiltInParameter.HOST_VOLUME_COMPUTED); return v == null ? double.NaN : v.AsDouble() * 28316846.592; }
                    Log.Write($"PLATEDIAG size {lenMm}x{widMm}x{tMm} vol={Vol():0}");
                    foreach (Parameter prm in fi.Parameters)
                        Log.Write($"PLATEDIAG param '{prm.Definition.Name}' {prm.StorageType} ro={prm.IsReadOnly} val={(prm.StorageType == StorageType.Double ? Core.U.Mm(prm.AsDouble()).ToString("0.#") : prm.AsValueString())}");
                    foreach (Parameter prm in fi.Parameters)
                    {
                        if (prm.IsReadOnly || prm.StorageType != StorageType.Double || !prm.Definition.Name.StartsWith("Вырез")) continue;
                        double old = prm.AsDouble();
                        try { prm.Set(Core.U.Ft(40)); doc.Regenerate(); Log.Write($"PLATEDIAG {prm.Definition.Name}=40 -> vol {Vol():0}"); }
                        catch (Exception ex) { Log.Write($"PLATEDIAG {prm.Definition.Name}: {ex.Message}"); }
                        prm.Set(old); doc.Regenerate();
                    }
                    // cut switches ("Вырез A", "Вырез B" are Yes/No): switch each on, then vary every cut size (volume + extents)
                    foreach (Parameter sw in fi.Parameters)
                    {
                        if (sw.IsReadOnly || sw.StorageType != StorageType.Integer || !sw.Definition.Name.StartsWith("Вырез")) continue;
                        int o = sw.AsInteger();
                        try
                        {
                            sw.Set(1); doc.Regenerate();
                            var (a0, b0) = GeoUtil.Extents(fi, f.O, f.U, f.V, f.N);
                            Log.Write($"PLATEDIAG switch {sw.Definition.Name}=1 -> vol {Vol():0} u[{Core.U.F(Core.U.Mm(a0[0]))};{Core.U.F(Core.U.Mm(b0[0]))}] v[{Core.U.F(Core.U.Mm(a0[1]))};{Core.U.F(Core.U.Mm(b0[1]))}]");
                            foreach (Parameter prm in fi.Parameters)
                            {
                                if (prm.IsReadOnly || prm.StorageType != StorageType.Double || !prm.Definition.Name.StartsWith("Вырез")) continue;
                                double old = prm.AsDouble();
                                foreach (var mm in new[] { 20.0, 40.0 })
                                {
                                    try { prm.Set(Core.U.Ft(mm)); doc.Regenerate(); Log.Write($"PLATEDIAG   {sw.Definition.Name}=1 {prm.Definition.Name}={mm} -> vol {Vol():0}"); }
                                    catch (Exception ex) { Log.Write($"PLATEDIAG   {prm.Definition.Name}: {ex.Message}"); }
                                }
                                prm.Set(old); doc.Regenerate();
                            }
                        }
                        catch (Exception ex) { Log.Write($"PLATEDIAG switch {sw.Definition.Name}: {ex.Message}"); }
                        sw.Set(o); doc.Regenerate();
                    }
                    // pairs: same letter both 40/80
                    foreach (var k in new[] { "А", "В", "С", "D" })
                    {
                        var p1 = fi.LookupParameter("Вырез " + k + "1"); var p2 = fi.LookupParameter("Вырез " + k + "2");
                        if (p1 == null || p2 == null || p1.IsReadOnly || p2.IsReadOnly) continue;
                        double o1 = p1.AsDouble(), o2 = p2.AsDouble();
                        try { p1.Set(Core.U.Ft(40)); p2.Set(Core.U.Ft(80)); doc.Regenerate(); Log.Write($"PLATEDIAG {k}1=40,{k}2=80 -> vol {Vol():0}"); }
                        catch (Exception ex) { Log.Write($"PLATEDIAG {k} pair: {ex.Message}"); }
                        p1.Set(o1); p2.Set(o2); doc.Regenerate();
                    }
                }
                catch (Exception ex) { Log.Write("PLATEDIAG failed: " + ex.Message); }
            }

            var (mn, mx) = GeoUtil.Extents(fi, f.O, f.U, f.V, f.N);
            double eu = Core.U.Mm(mx[0] - mn[0]), ev = Core.U.Mm(mx[1] - mn[1]);
            if (Math.Abs(eu - widMm) < 0.5 && Math.Abs(ev - lenMm) < 0.5 && Math.Abs(lenMm - widMm) > 0.5)
            {
                pl.Set(Core.U.Ft(widMm)); pw.Set(Core.U.Ft(lenMm));
                doc.Regenerate();
                (mn, mx) = GeoUtil.Extents(fi, f.O, f.U, f.V, f.N);
                Log.Write("Plate: swapped length/width parameters.");
            }
            // thickness must go away from the host face (+N): shift with the host offset if the plate sits in or across the face
            // thickness starts at the host face, or nOffsetMm from it along +N (e.g. a stiffener centred on a beam web, hosted on the web face)
            double hostN = (faceOrigin - f.O).DotProduct(f.N) + Core.U.Ft(nOffsetMm);
            if (Math.Abs(mn[2] - hostN) > Core.U.Ft(0.1))
            {
                var off = fi.get_Parameter(BuiltInParameter.INSTANCE_FREE_HOST_OFFSET_PARAM);
                if (off != null && !off.IsReadOnly)
                {
                    double d = hostN - mn[2];
                    off.Set(off.AsDouble() + d);
                    doc.Regenerate();
                    (mn, mx) = GeoUtil.Extents(fi, f.O, f.U, f.V, f.N);
                    if (Math.Abs(mn[2] - hostN) > Core.U.Ft(0.1)) // offset acts the other way
                    {
                        off.Set(off.AsDouble() - 2 * d);
                        doc.Regenerate();
                        (mn, mx) = GeoUtil.Extents(fi, f.O, f.U, f.V, f.N);
                    }
                    Log.Write($"Plate: host offset {Core.U.F(Core.U.Mm(off.AsDouble()))} mm");
                }
                else Log.Write("Plate: host offset parameter not available.");
                if (Math.Abs(mn[2] - hostN) > Core.U.Ft(0.1)) throw new OokException("Plate could not be placed on the face (thickness side).");
            }
            var move = f.U * (0 - mn[0]) + f.V * (0 - mn[1]);
            if (move.GetLength() > 1e-6) ElementTransformUtils.MoveElement(doc, fi.Id, move);
            doc.Regenerate();
            (mn, mx) = GeoUtil.Extents(fi, f.O, f.U, f.V, f.N);
            Log.Write($"Plate {Ids.Value(fi.Id)} box u[{Core.U.F(Core.U.Mm(mn[0]))};{Core.U.F(Core.U.Mm(mx[0]))}] v[{Core.U.F(Core.U.Mm(mn[1]))};{Core.U.F(Core.U.Mm(mx[1]))}] n[{Core.U.F(Core.U.Mm(mn[2]))};{Core.U.F(Core.U.Mm(mx[2]))}]");
            return fi;
        }

        /// <summary>Bolt set hosted on a plate face with outward normal n at point p; shank goes into the face.
        /// Pavel's Bolts family: washer and nut sit on the host face, the head bears at depth "Длина" (= clamped package thickness).
        /// nominalMm is written to the bolt length for schedules when the family lets us (Рзм.Длина).</summary>
        public static FamilyInstance Bolt(Document doc, Element plate, XYZ p, XYZ n, XYZ refDir, int dMm, double gripMm, double nominalMm)
        {
            var sym = FamilyService.BoltType(doc, dMm);
            var face = GeoUtil.FaceAt(plate, n, p, Core.U.Ft(2)) ?? throw new OokException("Plate face for bolts not found.");
            var loc = p - n * (p - face.Origin).DotProduct(n);
            var fi = doc.Create.NewFamilyInstance(face.Ref, loc, refDir, sym);
            var pl = FindLengthParam(fi, "Длина", "Length", "L");
            if (pl != null) pl.Set(Core.U.Ft(gripMm)); else Log.Write("Bolt: length parameter not found.");
            var pn = fi.LookupParameter("Рзм.Длина");
            if (pn != null && !pn.IsReadOnly && pn.StorageType == StorageType.Double && pn.Id != pl?.Id) pn.Set(Core.U.Ft(nominalMm));
            doc.Regenerate();
            var v = n.CrossProduct(refDir).Normalize();
            var (mn, mx) = GeoUtil.Extents(fi, loc, refDir, v, n);
            // shank must go into the plate: head at grip + k below the face (or, for other families, most of the bolt below the face)
            var kTyp = FamilyService.TypeLength(sym, "k");
            bool wrongSide = kTyp.HasValue ? Math.Abs(-Core.U.Mm(mn[2]) - (gripMm + Core.U.Mm(kTyp.Value))) > 1.0 : mx[2] > -mn[2];
            if (wrongSide && fi.CanFlipWorkPlane)
            {
                fi.IsWorkPlaneFlipped = !fi.IsWorkPlaneFlipped;
                doc.Regenerate();
                (mn, mx) = GeoUtil.Extents(fi, loc, refDir, v, n);
                Log.Write("Bolt: flipped work plane.");
            }
            var move = refDir * -((mn[0] + mx[0]) / 2) + v * -((mn[1] + mx[1]) / 2);
            if (move.GetLength() > Core.U.Ft(0.1)) ElementTransformUtils.MoveElement(doc, fi.Id, move);
            if (kTyp.HasValue)
            {
                double headEnd = -Core.U.Mm(mn[2]), want = gripMm + Core.U.Mm(kTyp.Value);
                if (Math.Abs(headEnd - want) > 1.0)
                    throw new OokException($"Bolt head is not on the far face: bolt reaches {Core.U.F(headEnd)} mm below the plate face, expected {Core.U.F(want)} (grip + head).");
            }
            if (!_boltLogged)
            {
                _boltLogged = true;
                doc.Regenerate();
                try
                {
                    var ps = new List<string>();
                    foreach (Parameter q in fi.Parameters)
                        if (q.Definition != null && q.StorageType == StorageType.Double) ps.Add(q.Definition.Name + "=" + Core.U.F(Core.U.Mm(q.AsDouble())));
                    Log.Write("Bolt params: " + string.Join("; ", ps));
                    int i = 0;
                    foreach (var so in GeoUtil.Solids(fi))
                    {
                        double lo = double.MaxValue, hi = double.MinValue, rmax = 0;
                        foreach (Edge ed in so.Edges)
                            foreach (var q in ed.Tessellate())
                            {
                                var dq = q - loc; double z = dq.DotProduct(n);
                                lo = Math.Min(lo, z); hi = Math.Max(hi, z);
                                rmax = Math.Max(rmax, (dq - n * z).GetLength());
                            }
                        Log.Write($"Bolt solid {i++}: n[{Core.U.F(Core.U.Mm(lo))};{Core.U.F(Core.U.Mm(hi))}] rmax {Core.U.F(Core.U.Mm(rmax))} vol {Core.U.F(so.Volume * 28316.8)} cm3 (0 = host face, + = outside)");
                    }
                }
                catch (Exception ex) { Log.Write("Bolt diag: " + ex.Message); }
            }
            return fi;
        }

        /// <summary>Fillet weld on a host face (outward normal n), running from start along dir for lengthMm,
        /// triangle on the side 'side' (unit vector in the face plane, perpendicular to dir).</summary>
        public static FamilyInstance Weld(Document doc, Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double lengthMm, int legMm, bool site)
        {
            var sym = WeldFamily.Type(doc, site);
            var mid = start + dir * Core.U.Ft(lengthMm / 2);
            var face = GeoUtil.FaceAt(host, n, mid, Core.U.Ft(2)) ?? throw new OokException($"Host face for weld not found on element {Ids.Value(host.Id)}.");
            // family local Y = Z x X = n x dir; choose dir sign so that Y points to 'side'
            var x = dir; var s0 = start;
            if (n.CrossProduct(x).DotProduct(side) < 0) { x = -dir; s0 = start + dir * Core.U.Ft(lengthMm); }
            var loc = s0 - n * (s0 - face.Origin).DotProduct(n);
            var fi = doc.Create.NewFamilyInstance(face.Ref, loc, x, sym);
            fi.LookupParameter("Length")?.Set(Core.U.Ft(lengthMm));
            fi.LookupParameter("Leg")?.Set(legMm);
            return fi;
        }
    }
}
