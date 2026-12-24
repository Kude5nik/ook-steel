using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Self test members for the joints at a column top: a copy of the column away from the model with new beams (the section of the
    /// picked beam) on its top or at its side. One set per subtype, column shape and slope in a test run.</summary>
    internal static class CapTest
    {
        static readonly Dictionary<string, int> _done = new Dictionary<string, int>();
        static int _run = -1, _n;

        /// <param name="slopes">Beam slopes to go through (degrees, + rises away from the column).</param>
        /// <param name="side">The beam frames into the column side with its top at the column top; else it lies on the column.</param>
        /// <param name="drop">Side joints: beam top this much (mm) below the column top.</param>
        /// <param name="web">Side joints: to the web of an I-column.</param>
        public static IList<Element> Make(Document doc, IList<Element> m, string key, double[] slopes, bool tubeOk, bool through, bool two, bool side, double drop = 0, bool web = false, bool channel = false)
        {
            if (_run != SelfTest.RunNo) { _run = SelfTest.RunNo; _done.Clear(); _n = 0; }
            if (!(m[1] is FamilyInstance beam)) return null;
            BeamColumnCtx c;
            try { c = BeamColumnAnalysis.Analyze(doc, new List<Element> { m[0], m[1] }, channel); } catch (OokException) { return null; }
            if ((c.Channel && !channel) || (!tubeOk && (c.Box || c.Round)) || ColumnTop.Fixed(m[0]) != null) return null;
            if (!side && web) web = !c.Box && !c.Round && !c.ToFlange;   // on the column: a beam picked at the web is tried across it
            if (c.Channel) key += " channel"; if (!side && web) key += " across";
            key += c.Round ? " round" : c.Box ? " box" : " I";
            _done.TryGetValue(key, out int k);
            if (k >= slopes.Length) return null;
            double tan = Math.Tan(slopes[k] * Math.PI / 180);
            var shift = new XYZ(U.Ft(200000 + 8000 * (_n % 50)), U.Ft(200000 + 8000 * (_n / 50)), 0); _n++;
            Element col;
            if (Pairs.IsVerticalFraming(m[0]) && m[0] is FamilyInstance old && old.Location is LocationCurve olc)
            {
                // drawn anew: the copy of a column that Revit has mitred with a beam keeps the mitre without its partner and shows broken geometry
                var fresh = doc.Create.NewFamilyInstance(olc.Curve.CreateTransformed(Transform.CreateTranslation(shift)), old.Symbol, Place.LevelFor(doc, m[0], olc.Curve.GetEndPoint(0)), StructuralType.Beam);
                foreach (var bip in new[] { BuiltInParameter.YZ_JUSTIFICATION, BuiltInParameter.Y_JUSTIFICATION, BuiltInParameter.Z_JUSTIFICATION, BuiltInParameter.Y_OFFSET_VALUE, BuiltInParameter.Z_OFFSET_VALUE, BuiltInParameter.STRUCTURAL_BEND_DIR_ANGLE })
                {
                    var from = old.get_Parameter(bip); var to = fresh.get_Parameter(bip); if (from == null || to == null || to.IsReadOnly) continue;
                    if (from.StorageType == StorageType.Integer) to.Set(from.AsInteger()); else to.Set(from.AsDouble());
                }
                col = fresh;
            }
            else col = doc.GetElement(ElementTransformUtils.CopyElement(doc, m[0].Id, shift).First());
            doc.Regenerate();
            var axis = Section.AxisOf(col, out _, out _); var up = axis.Z < 0 ? -axis : axis;
            var x = c.Round ? XYZ.BasisX : web ? c.Col.W : c.Col.D; x = (x - up * x.DotProduct(up)).Normalize();
            var cx = CapCtx.Of(new BeamColumnCtx { Column = col, Up = up, Round = c.Round, Box = c.Box, ColRadius = c.ColRadius, ColFaceTf = c.ColFaceTf, N = x, ToFlange = true,
                Col = c.Round ? null : Section.Read(col), ColAxisPt = c.Round ? GeoUtil.Cylinders(col, up)[0].origin : Section.Read(col).Origin });
            var top = cx.Cx + up * U.Ft(cx.Top);
            var level = Place.LevelFor(doc, m[1], top); var res = new List<Element> { col };
            foreach (int e in two ? new[] { 1, -1 } : new[] { 1 })
            {
                var dir = (x * e + up * tan).Normalize();
                var b = doc.Create.NewFamilyInstance(Line.CreateBound(through ? top - dir * U.Ft(2500) : top, top + dir * U.Ft(2500)), beam.Symbol, level, StructuralType.Beam);
                doc.Regenerate();
                // underside (or top) of the beam over the column axis to 10 mm above the column top (side joints: level with it)
                var bc = BeamColumnAnalysis.ReadMembers(col, b, channel, out var line);
                bc.O = -(line.GetEndPoint(1) - line.GetEndPoint(0)).Normalize(); bc.EndPt = line.GetEndPoint(0); bc.Oh = -x * e;
                BeamColumnAnalysis.ReadBeam(doc, bc);
                var s = cx.Plane(bc, side ? bc.yTop : bc.yBot);
                double want = cx.Top + (side ? (tan > 0 ? -cx.CD / 2 * tan : 0) - drop : 10);
                var move = up * U.Ft(want - s.Z0) - cx.R * U.Ft(s.WebR);
                ElementTransformUtils.MoveElement(doc, b.Id, move); doc.Regenerate();
                res.Add(b);
            }
            _done[key] = k + 1;
            Log.Write($"Cap test members for {key}: slope {U.F(slopes[k])}°, column {Ids.Value(col.Id)}, beam(s) {string.Join(", ", res.Skip(1).Select(b => Ids.Value(b.Id)))}");
            return res;
        }
    }
}
