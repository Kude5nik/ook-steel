using Ook.Steel.Core.UI;
using Ook.Steel.BeamColumn;
static class Previews { public static (string,string,Sketch)[] All => new (string,string,Sketch)[] {
  ("AngleCleatsToFlange","Double angle cleats to column flange",Sketch.ColumnBeam(120).Rect(110, 86, 50, 48, Sketch.Plate, true).Rect(110, 86, 8, 48, Sketch.Plate, true)
            .Dot(145, 96, 5, Sketch.Bolt).Dot(145, 110, 5, Sketch.Bolt).Dot(145, 124, 5, Sketch.Bolt)
            .BoltH(101, 118, 96).BoltH(101, 118, 110).BoltH(101, 118, 124)),
  ("AngleCleatsToWeb","Double angle cleats to column web",Sketch.ColumnWebBeam(87).Rect(77, 86, 50, 48, Sketch.Plate, true).Rect(77, 86, 8, 48, Sketch.Plate, true)
            .Dot(112, 96, 5, Sketch.Bolt).Dot(112, 110, 5, Sketch.Bolt).Dot(112, 124, 5, Sketch.Bolt)
            .BoltH(68, 85, 96).BoltH(68, 85, 110).BoltH(68, 85, 124)),
  ("AngleCleatsToTube","Double angle cleats welded to square tube",Sketch.SquareTubeBeam(120).Rect(110, 86, 50, 48, Sketch.Plate, true).Rect(110, 86, 8, 48, Sketch.Plate, true)
            .Dot(145, 96, 5, Sketch.Bolt).Dot(145, 110, 5, Sketch.Bolt).Dot(145, 124, 5, Sketch.Bolt).Solid(110, 86, 3, 48, Sketch.Ink)),
  ("BearingSeat","Bearing stiffener on seat to column flange",Sketch.ColumnBeam(124)
            .Rect(114, 70, 10, 95, Sketch.Plate, true).Solid(124, 77, 3, 66, Sketch.Ink)
            .Rect(110, 165, 16, 42, Sketch.Plate, true).Weld(110, 207, 6, 6).Weld(110, 165, 6, -6)
            .BoltH(124, 101, 95, 3.5).BoltH(124, 101, 125, 3.5)),
  ("CapEaves","CapEaves",CapSketches.Eaves(0)),
  ("EndPlateToFlange","Short end plate to column flange",Sketch.ColumnBeam(118).Solid(110, 86, 8, 48, Sketch.Plate).Rect(110, 86, 8, 48, Sketch.Plate)
            .Solid(118, 86, 3, 48, Sketch.Ink)
            .BoltH(118, 101, 96, 3.5).BoltH(118, 101, 110, 3.5).BoltH(118, 101, 124, 3.5)),
  ("EndPlateToTube","Short end plate to square tube, blind bolts",Sketch.SquareTubeBeam(118).Solid(110, 86, 8, 48, Sketch.Plate).Rect(110, 86, 8, 48, Sketch.Plate)
            .Solid(118, 86, 3, 48, Sketch.Ink)
            .BoltH(118, 101, 96, 3.5).BoltH(118, 101, 110, 3.5).BoltH(118, 101, 124, 3.5)),
  ("EndPlateToWeb","Short end plate to column web",Sketch.ColumnWebBeam(85).Solid(77, 86, 8, 48, Sketch.Plate).Rect(77, 86, 8, 48, Sketch.Plate)
            .BoltH(85, 73, 96, 3.5).BoltH(85, 73, 110, 3.5).BoltH(85, 73, 124, 3.5)),
  ("EndPlateFullDepthToWeb","Full depth end plate to column web",Sketch.ColumnWebBeam(85)
            .Solid(77, 63, 8, 94, Sketch.Plate).Rect(77, 63, 8, 94, Sketch.Plate).Solid(85, 77, 3, 66, Sketch.Ink)
            .Weld(85, 70, 5, -5).Weld(85, 150, 5, 5)
            .BoltH(85, 73, 92, 3.5).BoltH(85, 73, 110, 3.5).BoltH(85, 73, 128, 3.5)),
  ("EndPlateFullDepth","Full depth end plate to column flange",Sketch.ColumnBeam(118)
            .Solid(110, 63, 8, 94, Sketch.Plate).Rect(110, 63, 8, 94, Sketch.Plate).Solid(118, 77, 3, 66, Sketch.Ink)
            .Weld(118, 70, 5, -5).Weld(118, 150, 5, 5)
            .BoltH(118, 101, 92, 3.5).BoltH(118, 101, 110, 3.5).BoltH(118, 101, 128, 3.5)),
  ("ExtendedEndPlate","Extended end plate to column flange",Sketch.ColumnBeam(122).Solid(110, 40, 10, 140, Sketch.Plate).Rect(110, 40, 10, 140, Sketch.Plate)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Weld(120, 70, 6, -6).Weld(120, 150, 6, 6)
            .BoltH(120, 101, 55).BoltH(120, 101, 92).BoltH(120, 101, 128).BoltH(120, 101, 165)),
  ("FlushEndPlate","Flush end plate to column flange",Sketch.ColumnBeam(122).Solid(110, 66, 10, 88, Sketch.Plate).Rect(110, 66, 10, 88, Sketch.Plate)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Weld(120, 70, 6, -6).Weld(120, 150, 6, 6)
            .BoltH(120, 101, 92).BoltH(120, 101, 128)),
  ("FinPlateToFlange","Fin plate to column flange",Sketch.ColumnBeam(120).Rect(110, 86, 50, 48, Sketch.Plate, true).Solid(110, 86, 4, 48, Sketch.Ink)
            .Dot(140, 96, 5, Sketch.Bolt).Dot(140, 110, 5, Sketch.Bolt).Dot(140, 124, 5, Sketch.Bolt)),
  ("FinPlateToWeb","Fin plate to column web",Sketch.ColumnWebBeam(122).Rect(77, 86, 90, 48, Sketch.Plate, true).Solid(73, 86, 4, 48, Sketch.Ink)
            .Dot(146, 96, 5, Sketch.Bolt).Dot(146, 110, 5, Sketch.Bolt).Dot(146, 124, 5, Sketch.Bolt)),
  ("FinPlateToTube","Fin plate to square tube",Sketch.SquareTubeBeam(120).Rect(110, 86, 50, 48, Sketch.Plate, true).Solid(110, 86, 4, 48, Sketch.Ink)
            .Dot(140, 96, 5, Sketch.Bolt).Dot(140, 110, 5, Sketch.Bolt).Dot(140, 124, 5, Sketch.Bolt)),
  ("FinPlateThroughTube","Through fin plate (square tube)",Sketch.SquareTubeBeam(120).Rect(34, 86, 126, 48, Sketch.Plate, true).Solid(110, 86, 4, 48, Sketch.Ink).Solid(36, 86, 4, 48, Sketch.Ink)
            .Dot(140, 96, 5, Sketch.Bolt).Dot(140, 110, 5, Sketch.Bolt).Dot(140, 124, 5, Sketch.Bolt)),
  ("FlangePlates","Flange plates to column flange",Sketch.ColumnBeam(118)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Rect(110, 61, 95, 9, Sketch.Plate, true).Rect(110, 150, 95, 9, Sketch.Plate, true)
            .BoltV(160, 61, 77).BoltV(190, 61, 77).BoltV(160, 159, 143).BoltV(190, 159, 143)
            .Rect(110, 92, 45, 36, Sketch.Plate, true).Dot(142, 102, 4, Sketch.Bolt).Dot(142, 118, 4, Sketch.Bolt)),
  ("FlangePlatesToWeb","Flange plates to column web",Sketch.ColumnWebBeam(122)
            .Rect(73, 61, 130, 9, Sketch.Plate, true).Rect(73, 150, 130, 9, Sketch.Plate, true)
            .BoltV(160, 61, 77).BoltV(190, 61, 77).BoltV(160, 159, 143).BoltV(190, 159, 143)
            .Rect(73, 92, 80, 36, Sketch.Plate, true).Dot(142, 102, 4, Sketch.Bolt).Dot(142, 118, 4, Sketch.Bolt)),
  ("FlangePlatesWelded","Welded flange plates to column flange",Sketch.ColumnBeam(122)
            .Line(49, 65, 101, 65, Sketch.Plate, 4).Line(49, 155, 101, 155, Sketch.Plate, 4)
            .Rect(110, 61, 85, 9, Sketch.Plate, true).Rect(110, 150, 85, 9, Sketch.Plate, true)
            .Weld(195, 70, 6, -6).Weld(195, 150, 6, 6).Weld(110, 61, 6, -6).Weld(110, 159, 6, 6)
            .Solid(110, 92, 3, 36, Sketch.Ink).Rect(110, 92, 45, 36, Sketch.Plate, true).Dot(142, 102, 4, Sketch.Bolt).Dot(142, 118, 4, Sketch.Bolt)),
  ("ExternalDiaphragms","External diaphragms, bolted flange plates (square tube)",Sketch.SquareTubeBeam(120)
            .Rect(26, 61, 180, 9, Sketch.Plate, true).Rect(26, 150, 180, 9, Sketch.Plate, true)
            .BoltV(160, 61, 77).BoltV(190, 61, 77).BoltV(160, 159, 143).BoltV(190, 159, 143)
            .Solid(110, 92, 3, 36, Sketch.Ink).Rect(110, 92, 40, 36, Sketch.Plate, true).Dot(136, 102, 4, Sketch.Bolt).Dot(136, 118, 4, Sketch.Bolt)),
  ("ExternalRingRound","External ring diaphragms, bolted flange plates (round tube)",Sketch.RoundTubeBeam(120)
            .Rect(26, 61, 180, 9, Sketch.Plate, true).Rect(26, 150, 180, 9, Sketch.Plate, true)
            .BoltV(160, 61, 77).BoltV(190, 61, 77).BoltV(160, 159, 143).BoltV(190, 159, 143)
            .Solid(110, 92, 3, 36, Sketch.Ink).Rect(110, 92, 40, 36, Sketch.Plate, true).Dot(136, 102, 4, Sketch.Bolt).Dot(136, 118, 4, Sketch.Bolt)),
  ("HaunchedEndPlate","Haunched end plate to column flange",Sketch.ColumnBeam(122).Tri(120, 150, 120, 200, 215, 150, Sketch.Plate)
            .Solid(110, 40, 10, 170, Sketch.Plate).Rect(110, 40, 10, 170, Sketch.Plate)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 197, 101, 197, Sketch.Plate, 4)
            .Weld(120, 70, 6, -6).Weld(120, 200, 6, 6)
            .BoltH(120, 101, 55).BoltH(120, 101, 92).BoltH(120, 101, 128).BoltH(120, 101, 165).BoltH(120, 101, 188)),
  ("SeatToFlange","Seat to column flange",Sketch.ColumnBeam(120).Rect(110, 150, 45, 9, Sketch.Plate, true).Rect(110, 159, 30, 40, Sketch.Plate, true)
            .Rect(110, 62, 30, 8, Sketch.Plate, true).BoltV(140, 159, 143).BoltV(128, 62, 77)),
  ("SeatToTube","Seat to square tube",Sketch.SquareTubeBeam(120).Rect(110, 150, 45, 9, Sketch.Plate, true).Rect(110, 159, 30, 40, Sketch.Plate, true)
            .Rect(110, 62, 30, 8, Sketch.Plate, true).BoltV(140, 159, 143).BoltV(128, 62, 77)
            .Weld(110, 159, 6, 6).Weld(110, 62, 6, -6).Solid(110, 159, 3, 40, Sketch.Ink)),
  ("SeatToWeb","Seat to column web",Sketch.ColumnWebBeam(87).Rect(77, 150, 45, 9, Sketch.Plate, true).Rect(77, 159, 30, 40, Sketch.Plate, true)
            .Rect(77, 62, 30, 8, Sketch.Plate, true).BoltV(107, 159, 143).BoltV(95, 62, 77)),
  ("SeatAnglesToFlange","Seat and top angles to column flange",Sketch.ColumnBeam(120).Rect(110, 150, 8, 45, Sketch.Plate, true).Rect(118, 150, 47, 8, Sketch.Plate, true)
            .Rect(110, 25, 8, 45, Sketch.Plate, true).Rect(118, 62, 37, 8, Sketch.Plate, true)
            .BoltV(145, 159, 143).BoltV(138, 61, 77).BoltH(118, 101, 180).BoltH(118, 101, 40)),
  ("SeatAnglesToWeb","Seat and top angles to column web",Sketch.ColumnWebBeam(87).Rect(77, 150, 8, 45, Sketch.Plate, true).Rect(85, 150, 47, 8, Sketch.Plate, true)
            .Rect(77, 25, 8, 45, Sketch.Plate, true).Rect(85, 62, 37, 8, Sketch.Plate, true)
            .BoltV(112, 159, 143).BoltV(105, 61, 77).BoltH(85, 68, 180).BoltH(85, 68, 40)),
  ("SeatAnglesToTube","Seat and top angles welded to square tube",Sketch.SquareTubeBeam(120).Rect(110, 150, 8, 45, Sketch.Plate, true).Rect(118, 150, 47, 8, Sketch.Plate, true)
            .Rect(110, 25, 8, 45, Sketch.Plate, true).Rect(118, 62, 37, 8, Sketch.Plate, true)
            .BoltV(145, 159, 143).BoltV(138, 61, 77).Solid(110, 150, 3, 45, Sketch.Ink).Solid(110, 25, 3, 45, Sketch.Ink)),
  ("StubSplice","Beam stub on column flange, end plate splice",Sketch.ColumnBeam(177)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Rect(110, 77, 55, 66, Sketch.Plate, true, 1).Rect(110, 70, 55, 7, Sketch.Plate, true).Rect(110, 143, 55, 7, Sketch.Plate, true)
            .Solid(165, 56, 6, 108, Sketch.Plate).Rect(165, 56, 6, 108, Sketch.Plate).Solid(171, 56, 6, 108, Sketch.Plate).Rect(171, 56, 6, 108, Sketch.Plate).Line(171, 56, 171, 164, Sketch.Ink, 1)
            .Weld(110, 70, 6, -6).Weld(110, 150, 6, 6).Weld(177, 70, 6, -6).Weld(177, 150, 6, 6)
            .BoltH(165, 177, 63, 3).BoltH(165, 177, 88, 3).BoltH(165, 177, 132, 3).BoltH(165, 177, 157, 3)),
  ("StubSpliceTube","Beam stub on square tube, end plate splice",Sketch.SquareTubeBeam(186)
            .Rect(110, 77, 60, 66, Sketch.Plate, true).Rect(116, 70, 54, 7, Sketch.Plate, true).Rect(116, 143, 54, 7, Sketch.Plate, true)
            .Rect(34, 68, 80, 11, Sketch.Plate, true).Rect(34, 141, 80, 11, Sketch.Plate, true).Solid(114, 70, 3.5, 7, Sketch.Ink).Solid(114, 143, 3.5, 7, Sketch.Ink)   // stub flanges butted to the diaphragm edges
            .Solid(170, 40, 8, 140, Sketch.Plate).Solid(178, 40, 8, 140, Sketch.Plate).Line(178, 40, 178, 180, Sketch.Ink, 1)
            .BoltH(186, 170, 55).BoltH(186, 170, 92).BoltH(186, 170, 128).BoltH(186, 170, 165)
            .Weld(170, 70, -6, -6).Weld(170, 150, -6, 6).Weld(186, 70, 6, -6).Weld(186, 150, 6, 6)),
  ("StubSpliceRound","Beam stub on round tube, end plate splice",Sketch.RoundTubeBeam(186)
            .Rect(110, 77, 60, 66, Sketch.Plate, true).Rect(116, 70, 54, 7, Sketch.Plate, true).Rect(116, 143, 54, 7, Sketch.Plate, true)
            .Rect(34, 68, 80, 11, Sketch.Plate, true).Rect(34, 141, 80, 11, Sketch.Plate, true).Solid(114, 70, 3.5, 7, Sketch.Ink).Solid(114, 143, 3.5, 7, Sketch.Ink)   // stub flanges butted to the diaphragm edges
            .Solid(170, 40, 8, 140, Sketch.Plate).Solid(178, 40, 8, 140, Sketch.Plate).Line(178, 40, 178, 180, Sketch.Ink, 1)
            .BoltH(186, 170, 55).BoltH(186, 170, 92).BoltH(186, 170, 128).BoltH(186, 170, 165)
            .Weld(170, 70, -6, -6).Weld(170, 150, -6, 6).Weld(186, 70, 6, -6).Weld(186, 150, 6, 6)),
  ("ExternalDiaphragmsMulti","Beams on 2–4 sides, external diaphragms, bolted flange plates (square tube)",MultiSketch.Plan(false, MultiSketch.Kind.External)),
  ("WeldedBeamTubeMulti","Beams on 2–4 sides, welded to through diaphragms (square tube)",MultiSketch.Plan(false, MultiSketch.Kind.Through)),
  ("StubSpliceTubeMulti","Beams on 2–4 sides, stubs on through diaphragms, end plate splices (square tube)",MultiSketch.Plan(false, MultiSketch.Kind.Stub)),
  ("ExternalRingRoundMulti","Beams on 2–4 sides, external ring, bolted flange plates (round tube)",MultiSketch.Plan(true, MultiSketch.Kind.External)),
  ("WeldedBeamRoundMulti","Beams on 2–6 sides, welded to through diaphragms (round tube)",MultiSketch.Plan(true, MultiSketch.Kind.Through)),
  ("StubSpliceRoundMulti","Beams on 2–6 sides, stubs on through diaphragms, end plate splices (round tube)",MultiSketch.Plan(true, MultiSketch.Kind.Stub)),
  ("TwoSidedExtended","Two beams, extended end plates on both column flanges",Sketch.BeamColumnBeam(false, 10, 10)
            .Solid(120, 40, 10, 140, Sketch.Plate).Solid(200, 40, 10, 140, Sketch.Plate)
            .Line(139, 73, 191, 73, Sketch.Plate, 4).Line(139, 147, 191, 147, Sketch.Plate, 4)
            .Weld(120, 70, -6, -6).Weld(120, 150, -6, 6).Weld(210, 70, 6, -6).Weld(210, 150, 6, 6)
            .BoltH(120, 139, 55).BoltH(120, 139, 92).BoltH(120, 139, 128).BoltH(120, 139, 165)
            .BoltH(210, 191, 55).BoltH(210, 191, 92).BoltH(210, 191, 128).BoltH(210, 191, 165)),
  ("TwoSidedWebEndPlates","Two beams, end plates on both sides of the column web",Sketch.BeamColumnBeam(true, -25, -25)
            .Solid(155, 86, 8, 48, Sketch.Plate).Solid(167, 86, 8, 48, Sketch.Plate)
            .Solid(152, 86, 3, 48, Sketch.Ink).Solid(175, 86, 3, 48, Sketch.Ink)
            .BoltH(152, 178, 96).BoltH(152, 178, 110).BoltH(152, 178, 124)),
  ("WeldedBeam","Welded beam to column flange",Sketch.ColumnBeam(112.5)
            .Line(49, 73, 101, 73, Sketch.Plate, 4).Line(49, 147, 101, 147, Sketch.Plate, 4)
            .Solid(110, 70, 2.5, 7, Sketch.Ink).Solid(110, 143, 2.5, 7, Sketch.Ink).Solid(110, 82, 2.5, 56, Sketch.Ink)   // flat butt seams: flanges, web
            .Rect(110, 95, 40, 30, Sketch.Plate, true).Dot(136, 104, 4, Sketch.Bolt).Dot(136, 116, 4, Sketch.Bolt)),
  ("WeldedBeamTube","Welded beam, through diaphragms (square tube)",Sketch.SquareTubeBeam(118)
            .Rect(34, 68, 81, 11, Sketch.Plate, true).Rect(34, 141, 81, 11, Sketch.Plate, true)
            .Solid(115, 70, 3.5, 7, Sketch.Ink).Solid(115, 143, 3.5, 7, Sketch.Ink)   // flange butt welds, flat
            .Solid(110, 84, 3, 52, Sketch.Ink).Rect(110, 84, 46, 52, Sketch.Plate, true).Dot(142, 94, 4, Sketch.Bolt).Dot(142, 110, 4, Sketch.Bolt).Dot(142, 126, 4, Sketch.Bolt)),
  ("WeldedBeamRound","Welded beam, through diaphragms (round tube)",Sketch.RoundTubeBeam(118)
            .Rect(34, 68, 81, 11, Sketch.Plate, true).Rect(34, 141, 81, 11, Sketch.Plate, true)
            .Solid(115, 70, 3.5, 7, Sketch.Ink).Solid(115, 143, 3.5, 7, Sketch.Ink)   // flange butt welds, flat
            .Solid(110, 84, 3, 52, Sketch.Ink).Rect(110, 84, 46, 52, Sketch.Plate, true).Dot(142, 94, 4, Sketch.Bolt).Dot(142, 110, 4, Sketch.Bolt).Dot(142, 126, 4, Sketch.Bolt)),
  ("Legend1","Round tube column (colour sample)",Sketch.RoundTubeBeam(120)),
  ("Legend2","Square tube column (colour sample)",Sketch.SquareTubeBeam(120)),
};}
