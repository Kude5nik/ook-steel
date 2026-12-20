using Ook.Steel.Core.UI;
static class Previews { public static (string,string,Sketch)[] All => new (string,string,Sketch)[] {
  ("EndPlateToFlange","Short end plate to column flange",Sketch.ColumnBeam(118).Solid(110, 86, 8, 48, Sketch.Plate).Rect(110, 86, 8, 48, Sketch.Plate)
            .Line(118, 90, 122, 86, Sketch.Ink, 3).Line(118, 130, 122, 134, Sketch.Ink, 3)
            .Dot(114, 96, 4, Sketch.Bolt).Dot(114, 110, 4, Sketch.Bolt).Dot(114, 124, 4, Sketch.Bolt)),
  ("EndPlateToWeb","Short end plate to column web",Sketch.ColumnWebBeam(85).Solid(77, 86, 8, 48, Sketch.Plate).Rect(77, 86, 8, 48, Sketch.Plate)
            .Dot(81, 96, 4, Sketch.Bolt).Dot(81, 110, 4, Sketch.Bolt).Dot(81, 124, 4, Sketch.Bolt)),
  ("ExtendedEndPlate","Extended end plate to column flange",Sketch.ColumnBeam(122).Solid(110, 40, 10, 140, Sketch.Plate).Rect(110, 40, 10, 140, Sketch.Plate)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Line(120, 70, 126, 64, Sketch.Ink, 3).Line(120, 150, 126, 156, Sketch.Ink, 3)
            .Dot(115, 55, 4, Sketch.Bolt).Dot(115, 92, 4, Sketch.Bolt).Dot(115, 128, 4, Sketch.Bolt).Dot(115, 165, 4, Sketch.Bolt)),
  ("FlushEndPlate","Flush end plate to column flange",Sketch.ColumnBeam(122).Solid(110, 66, 10, 88, Sketch.Plate).Rect(110, 66, 10, 88, Sketch.Plate)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Line(120, 70, 126, 64, Sketch.Ink, 3).Line(120, 150, 126, 156, Sketch.Ink, 3)
            .Dot(115, 92, 4, Sketch.Bolt).Dot(115, 128, 4, Sketch.Bolt)),
  ("FinPlateToFlange","Fin plate to column flange",Sketch.ColumnBeam(120).Rect(110, 86, 50, 48, Sketch.Plate, true).Solid(110, 86, 4, 48, Sketch.Ink)
            .Dot(140, 96, 5, Sketch.Bolt).Dot(140, 110, 5, Sketch.Bolt).Dot(140, 124, 5, Sketch.Bolt)),
  ("FinPlateToWeb","Fin plate to column web",Sketch.ColumnWebBeam(122).Rect(77, 86, 90, 48, Sketch.Plate, true).Solid(73, 86, 4, 48, Sketch.Ink)
            .Dot(146, 96, 5, Sketch.Bolt).Dot(146, 110, 5, Sketch.Bolt).Dot(146, 124, 5, Sketch.Bolt)),
  ("FlangePlates","Flange plates to column flange",Sketch.ColumnBeam(118)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Rect(110, 61, 95, 9, Sketch.Plate, true).Rect(110, 150, 95, 9, Sketch.Plate, true)
            .Line(160, 56, 160, 82, Sketch.Bolt, 3).Line(190, 56, 190, 82, Sketch.Bolt, 3).Line(160, 138, 160, 164, Sketch.Bolt, 3).Line(190, 138, 190, 164, Sketch.Bolt, 3)
            .Rect(110, 92, 45, 36, Sketch.Plate, true).Dot(142, 102, 4, Sketch.Bolt).Dot(142, 118, 4, Sketch.Bolt)),
  ("FlangePlatesToWeb","Flange plates to column web",Sketch.ColumnWebBeam(122)
            .Rect(73, 61, 130, 9, Sketch.Plate, true).Rect(73, 150, 130, 9, Sketch.Plate, true)
            .Line(160, 56, 160, 82, Sketch.Bolt, 3).Line(190, 56, 190, 82, Sketch.Bolt, 3).Line(160, 138, 160, 164, Sketch.Bolt, 3).Line(190, 138, 190, 164, Sketch.Bolt, 3)
            .Rect(73, 92, 80, 36, Sketch.Plate, true).Dot(142, 102, 4, Sketch.Bolt).Dot(142, 118, 4, Sketch.Bolt)),
  ("SeatToFlange","Seat to column flange",Sketch.ColumnBeam(120).Rect(110, 150, 45, 9, Sketch.Plate, true).Rect(110, 159, 30, 40, Sketch.Plate, true)
            .Rect(110, 62, 30, 8, Sketch.Plate, true).Line(140, 139, 140, 165, Sketch.Bolt, 3).Line(128, 52, 128, 82, Sketch.Bolt, 3)),
  ("SeatToWeb","Seat to column web",Sketch.ColumnWebBeam(87).Rect(77, 150, 45, 9, Sketch.Plate, true).Rect(77, 159, 30, 40, Sketch.Plate, true)
            .Rect(77, 62, 30, 8, Sketch.Plate, true).Line(107, 139, 107, 165, Sketch.Bolt, 3).Line(95, 52, 95, 82, Sketch.Bolt, 3)),
  ("WeldedBeam","Welded beam to column flange",Sketch.ColumnBeam(114)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Line(112, 70, 118, 64, Sketch.Ink, 3).Line(112, 150, 118, 156, Sketch.Ink, 3).Line(112, 100, 118, 94, Sketch.Ink, 3)
            .Rect(110, 95, 40, 30, Sketch.Plate, true).Dot(136, 104, 4, Sketch.Bolt).Dot(136, 116, 4, Sketch.Bolt)),
  ("Legend1","Round tube column (colour sample)",Sketch.RoundTubeBeam(120)),
  ("Legend2","Square tube column (colour sample)",Sketch.SquareTubeBeam(120)),
};}
