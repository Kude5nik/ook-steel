using Ook.Steel.Core.UI;
// Proposed angle-cleat subtypes П4/П5 (for approval; previews move into the plugin classes once approved).
static class AngleProposals
{
    static Ink3 P => Sketch.Plate; static Ink3 B => Sketch.Bolt; static Ink3 I => Sketch.Ink;
    // Double web angle cleats: outstanding leg on the column face (darker strip), the other leg on the beam web (bolts as dots).
    static Sketch Cleats(Sketch s, double face, double bx, bool welded)
    {
        s = s.Rect(face, 86, 50, 48, P, true).Rect(face, 86, 8, 48, P, true).Dot(bx, 96, 5, B).Dot(bx, 110, 5, B).Dot(bx, 124, 5, B);
        if (welded) return s.Solid(face, 86, 3, 48, I);
        return s.BoltH(face - 9, face + 8, 96).BoltH(face - 9, face + 8, 110).BoltH(face - 9, face + 8, 124);
    }
    // Seat angle below the bottom flange + top angle on the top flange, legs on the column face.
    static Sketch SeatTop(Sketch s, double face, bool welded)
    {
        s = s.Rect(face, 150, 8, 45, P, true).Rect(face + 8, 150, 47, 8, P, true)
             .Rect(face, 25, 8, 45, P, true).Rect(face + 8, 62, 37, 8, P, true)
             .BoltV(face + 35, 159, 143).BoltV(face + 28, 61, 77);
        if (welded) return s.Solid(face, 150, 3, 45, I).Solid(face, 25, 3, 45, I);
        return s.BoltH(face + 8, face - 9, 180).BoltH(face + 8, face - 9, 40);
    }
    public static (string, string, Sketch)[] All => new (string, string, Sketch)[]
    {
        ("P4", "П4. Парные уголки на стенке балки, к полке колонны", Cleats(Sketch.ColumnBeam(120), 110, 145, false)),
        ("P4s", "П4с. Парные уголки, к стенке колонны", Cleats(Sketch.ColumnWebBeam(87), 77, 112, false)),
        ("PT4", "ПТ4. Парные уголки, приварены к трубе", Cleats(Sketch.SquareTubeBeam(120), 110, 145, true)),
        ("P5", "П5. Опорный и верхний уголки, к полке колонны", SeatTop(Sketch.ColumnBeam(120), 110, false)),
        ("P5s", "П5с. Опорный и верхний уголки, к стенке колонны", SeatTop(Sketch.ColumnWebBeam(87), 77, false)),
        ("PT5", "ПТ5. Опорный и верхний уголки, приварены к трубе", SeatTop(Sketch.SquareTubeBeam(120), 110, true)),
    };
    // Plan views (explanation only, not plugin pictures): double cleats on both sides of the beam web.
    public static (string, string, Sketch)[] Plans => new (string, string, Sketch)[]
    {
        ("P4plan", "П4, вид сверху (пояснение): уголки с двух сторон стенки балки",
            Sketch.Plain().Mem(26, 30, 14, 160, MemberKind.ColumnI).Mem(40, 106, 56, 8, MemberKind.ColumnI).Mem(96, 30, 14, 160, MemberKind.ColumnI)
                .Mem(120, 106, 210, 8, MemberKind.BeamI).MemLine(120, 60, 330, 60, MemberKind.BeamI, true).MemLine(120, 160, 330, 160, MemberKind.BeamI, true)
                .Rect(110, 98, 50, 8, P, true).Rect(110, 48, 8, 58, P, true).Rect(110, 114, 50, 8, P, true).Rect(110, 114, 8, 58, P, true)
                .BoltV(145, 98, 122).BoltH(96, 118, 70).BoltH(96, 118, 150)),
        ("PT4plan", "ПТ4, вид сверху (пояснение): швы по перьям уголков",
            Sketch.Plain().Mem(20, 30, 90, 160, MemberKind.ColumnSquareTube).Mem(28, 38, 74, 144, MemberKind.ColumnSquareTube)
                .Mem(120, 106, 210, 8, MemberKind.BeamI).MemLine(120, 60, 330, 60, MemberKind.BeamI, true).MemLine(120, 160, 330, 160, MemberKind.BeamI, true)
                .Rect(110, 98, 50, 8, P, true).Rect(110, 48, 8, 58, P, true).Rect(110, 114, 50, 8, P, true).Rect(110, 114, 8, 58, P, true)
                .BoltV(145, 98, 122).Weld(110, 48, 6, -6).Weld(110, 172, 6, 6)),
    };
}
