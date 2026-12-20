using System.Collections.Generic;
using Ook.Steel.Core.UI;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Dimension sketches of the dimensions window (not to scale), 330 x 220 drawing units.
    /// Dimension keys are parameter keys; labels are the letters shown next to the fields. No Revit types here:
    /// tools/SketchSvg renders them for checking without Revit.</summary>
    public static class DimSketches
    {
        /// <summary>П1: front view on the plate, top view.</summary>
        public static IList<(string name, Sketch sketch)> FinPlate(bool Web)
        {
            var col = MemberKind.ColumnI; var bm = MemberKind.BeamI;
            // front: column flange face on the left (web variant: column web, flanges cut), beam to the right
            var f = Sketch.Plain().Mem(0, 0, 45, 220, col).MemLine(25, 0, 25, 220, col, Web)
                .Mem(70, 40, 260, 140, bm).MemLine(70, 47, 330, 47, bm).MemLine(70, 173, 330, 173, bm)
                .Rect(45, 62, 105, 96, Sketch.Plate, true).Solid(45, 62, 2.5, 96, Sketch.Ink);
            foreach (var y in new[] { 80.0, 110, 140 }) f.Dot(125, y, 5, Sketch.Bolt).Dot(125, y, 2, Sketch.Background);
            f.DimV(178, 40, 62, "top", "c", 155).DimV(178, 62, 80, "e1", "e1", 155).DimV(178, 80, 110, "p1", "p1", 132)
             .DimV(178, 110, 140, "p1", "p1", 132).DimV(178, 140, 158, "e1", "e1", 155)
             .DimH(45, 70, 28, "gap", "g", 40).DimH(70, 125, 202, "eb", "eb", 145).DimH(125, 150, 202, "e2", "e2", 160);
            // top: plate beside the beam web, welds both sides at the column
            var t = Sketch.Plain().Mem(25, 10, 20, 200, col).Mem(0, 105, 25, 10, col)
                .Mem(70, 50, 260, 116, bm).Mem(70, 104, 260, 8, bm)
                .Rect(45, 112, 105, 12, Sketch.Plate, true).Weld(45, 112, 6, -6).Weld(45, 124, 6, 6)
                .BoltV(125, 104, 124, 3)
                .DimV(178, 112, 124, "tp", "tp", 152).DimH(45, 70, 36, "gap", "g", 105).Tag(50, 128, 78, 150, "kf", "kf");
            return new List<(string, Sketch)> { ("Front", f), ("Top", t) };
        }
    }
}
