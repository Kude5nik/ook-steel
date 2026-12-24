using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Ook.Steel.Core;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.BeamColumn
{
    /// <summary>"ComboTest roof": places that the model does not have, made of its sections away from it: a column top with main beams at the flanges or on the
    /// column (level, ridge, one slope through) and a secondary beam at the web.</summary>
    static class RoofTest
    {
        /// <summary>On: main beams lie on the column; Run: one beam that runs over it; A, B: slopes of the two main beams away from the column, degrees; Sec: slope of the secondary beam; Drop: its top below the main beams.</summary>
        struct Case { public bool On, Run, Channel; public double A, B, Sec, Drop; }

        static IEnumerable<Case> Cases()
        {
            yield return new Case { On = true, Run = true };
            yield return new Case { On = true, Run = true, A = 12, Channel = true };
            yield return new Case { On = true };
            foreach (var a in new[] { -5.0, -12, -25 }) yield return new Case { On = true, A = a, B = a, Sec = a < -10 ? 0 : -6 };
            yield return new Case { On = true, A = 10, B = -10 };
            foreach (var a in new[] { -5.0, -12, -25 }) yield return new Case { A = a, B = a, Drop = a < -20 ? 60 : 0 };
            foreach (var a in new[] { 5.0, 12, 25 }) yield return new Case { A = a, B = -a, Drop = a > 6 ? 120 : 0, Channel = a == 12 };
            // valley, one level beam, two slopes of one direction that differ: two cap plates (Pavel 2026-12-25)
            yield return new Case { A = 10, B = 10, Drop = 120 }; yield return new Case { A = -12, Drop = 90 }; yield return new Case { B = -12, Drop = 90 }; yield return new Case { A = 15, B = -6, Drop = 120 };
            foreach (var d in new[] { 0.0, 28, 140 }) yield return new Case { Drop = d };
            yield return new Case { Sec = -8 }; yield return new Case { Sec = 8 }; yield return new Case { Sec = -8, Drop = 100, Channel = true };
        }

        public static IEnumerable<(string name, Func<List<(Element col, Element beam)>> make)> Places(Document doc, List<(Element col, Element beam)> g)
        {
            var col = g[0].col; bool open; try { var cs = Section.Read(col); open = !cs.Box && !cs.Channel; } catch (OokException) { open = false; }
            if (!open) yield break;
            var by = g.Select(x => x.beam).OfType<FamilyInstance>().OrderByDescending(b => U.Mm(Section.Read(b).H)).ToList(); if (by.Count == 0) yield break;
            var main = by[0].Symbol; var sec = by.Last().Symbol; int n = 0;
            var channel = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralFraming).WhereElementIsNotElementType().OfType<FamilyInstance>()
                .FirstOrDefault(b => { try { return Section.Read(b).Channel; } catch (Exception) { return false; } })?.Symbol;
            foreach (var c in Cases())
            {
                int k = n++;
                if (c.Channel && channel == null) continue;
                yield return ($"{(c.On ? c.Run ? "beam over the column" : "two beams on the column" : "beams at the flanges")}, slopes {U.F(c.A)}/{U.F(c.Run ? -c.A : c.B)}, secondary {(c.Channel ? "channel " : "")}{U.F(c.Sec)}°, {U.F(c.Drop)} lower", () => Make(doc, col, main, c.Channel ? channel : sec, c, k));
            }
        }

        static List<(Element, Element)> Make(Document doc, Element from, FamilySymbol main, FamilySymbol sec, Case c, int no)
        {
            var col = doc.GetElement(ElementTransformUtils.CopyElement(doc, from.Id, new XYZ(U.Ft(300000 + 9000 * no), U.Ft(250000), 0)).First()); doc.Regenerate();
            var s = Section.Read(col); var up = XYZ.BasisZ;
            var t = CapCtx.Of(new BeamColumnCtx { Column = col, Up = up, N = s.D, ToFlange = true, Col = s, ColAxisPt = s.Origin, ColFaceTf = U.Mm(s.TfMax) });
            var top = t.Cx + up * U.Ft(t.Top); var level = Place.LevelFor(doc, from, top); var res = new List<(Element, Element)>();
            foreach (var y in new[] { main, sec }) if (!y.IsActive) y.Activate();
            // the beam stands with its top (at: 1) or its underside (at: -1) at the height z over the point u from the column axis
            FamilyInstance Beam(FamilySymbol sym, XYZ x, double slope, double back, int at, double u, double z)
            {
                double tan = Math.Tan(slope * Math.PI / 180); var d = (x + up * tan).Normalize();
                var b = doc.Create.NewFamilyInstance(Line.CreateBound(top - d * U.Ft(back), top + d * U.Ft(3000)), sym, level, StructuralType.Beam);
                foreach (int end in new[] { 0, 1 }) StructuralFramingUtils.DisallowJoinAtEnd(b, end);
                doc.Regenerate();
                var bc = BeamColumnAnalysis.ReadMembers(col, b, true, out var line);
                bc.O = -(line.GetEndPoint(1) - line.GetEndPoint(0)).Normalize(); bc.EndPt = line.GetEndPoint(0); bc.Oh = -x; bc.N = x;
                BeamColumnAnalysis.ReadBeam(doc, bc);
                var ax = GeoUtil.Parallel(x, t.X, 0.99) ? t : CapCtx.Of(new BeamColumnCtx { Column = col, Up = up, N = s.W, Over = true, Col = s, ColAxisPt = s.Origin, ColFaceTf = U.Mm(s.TfMax) });
                var pl = ax.Plane(bc, at > 0 ? bc.yTop : bc.yBot);
                ElementTransformUtils.MoveElement(doc, b.Id, up * U.Ft(z - (pl.Z0 + u * pl.M)) - ax.R * U.Ft(pl.WebR)); doc.Regenerate(); res.Add((col, b)); return b;
            }
            double face = t.CD / 2, over = t.Top;
            if (c.On)
            {
                Beam(main, s.D, c.A, c.Run ? 3000 : 0, -1, 0, over + 10);
                if (!c.Run) Beam(main, -s.D, c.B, 0, -1, 0, over + 10);
            }
            else
            {
                // a ridge or a level roof: the tops meet the column faces at one height; one slope through: they meet on its axis
                bool through = c.A * c.B < 0; Beam(main, s.D, c.A, 0, 1, through ? 0 : face, over - (through ? face * Math.Abs(Math.Tan(c.A * Math.PI / 180)) : 0)); Beam(main, -s.D, c.B, 0, 1, through ? 0 : face, over - (through ? face * Math.Abs(Math.Tan(c.A * Math.PI / 180)) : 0));
            }
            double low = c.On ? 60 + 200 * Math.Max(0, Math.Max(Math.Tan(-c.A * Math.PI / 180), Math.Abs(c.Run || c.A * c.B < 0 ? Math.Tan(c.A * Math.PI / 180) : 0))) : c.Drop + (c.A * c.B < 0 ? face * Math.Abs(Math.Tan(c.A * Math.PI / 180)) : 0);
            Beam(sec, s.W, c.Sec, 0, 1, t.CW / 2, over - low);
            return res;
        }
    }
}
