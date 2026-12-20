using Ook.Steel.Core.UI;
// Proposed subtypes to a square/rectangular tube column (for approval; not in the plugin yet).
static class TubeProposals
{
    static Ink3 P => Sketch.Plate; static Ink3 B => Sketch.Bolt; static Ink3 I => Sketch.Ink;
    public static (string, string, Sketch)[] All => new (string, string, Sketch)[]
    {
        ("PT1", "ПТ1. Ребро к трубе (шарнир)",
            Sketch.SquareTubeBeam(120).Rect(110, 86, 50, 48, P, true).Solid(110, 86, 4, 48, I)
                .Dot(140, 96, 5, B).Dot(140, 110, 5, B).Dot(140, 124, 5, B)),
        ("PT2", "ПТ2. Сквозное ребро через трубу (шарнир)",
            Sketch.SquareTubeBeam(120).Rect(34, 86, 126, 48, P, true).Solid(110, 86, 4, 48, I).Solid(36, 86, 4, 48, I)
                .Dot(140, 96, 5, B).Dot(140, 110, 5, B).Dot(140, 124, 5, B)),
        ("PT3", "ПТ3. Опорный столик (шарнир)",
            Sketch.SquareTubeBeam(120).Rect(110, 150, 45, 9, P, true).Rect(110, 159, 30, 40, P, true)
                .Rect(110, 62, 30, 8, P, true).Line(140, 139, 140, 165, B, 3).Line(128, 52, 128, 82, B, 3)
                .Weld(110, 159, 6, 6).Weld(110, 62, 6, -6).Solid(110, 159, 3, 40, I)),
        ("JT1", "ЖТ1. Наружные диафрагмы + накладки на болтах",
            Sketch.SquareTubeBeam(120)
                .Rect(26, 61, 180, 9, P, true).Rect(26, 150, 180, 9, P, true)
                .Line(160, 56, 160, 82, B, 3).Line(190, 56, 190, 82, B, 3).Line(160, 138, 160, 164, B, 3).Line(190, 138, 190, 164, B, 3)
                .Solid(110, 92, 3, 36, I).Rect(110, 92, 40, 36, P, true).Dot(136, 102, 4, B).Dot(136, 118, 4, B)),
        ("JT2", "ЖТ2. Балка приварена, сквозные диафрагмы",
            Sketch.SquareTubeBeam(118)
                .Rect(34, 70, 82, 7, P, true).Rect(34, 143, 82, 7, P, true)
                .Weld(116, 70, 6, -6).Weld(116, 150, 6, 6)
                .Solid(116, 95, 3, 30, I).Rect(116, 95, 40, 30, P, true).Dot(142, 104, 4, B).Dot(142, 116, 4, B)),
        ("JT3", "ЖТ3. Приварная консоль + фланцевый стык на болтах",
            Sketch.SquareTubeBeam(186)
                .Rect(34, 70, 136, 7, P, true).Rect(34, 143, 136, 7, P, true).Rect(110, 77, 60, 66, P, true)
                .Solid(170, 40, 8, 140, P).Solid(178, 40, 8, 140, P).Line(178, 40, 178, 180, I, 1)
                .Dot(178, 55, 4, B).Dot(178, 92, 4, B).Dot(178, 128, 4, B).Dot(178, 165, 4, B)
                .Weld(170, 70, -6, -6).Weld(170, 150, -6, 6).Weld(186, 70, 6, -6).Weld(186, 150, 6, 6)),
    };
    public static (string, string, Sketch)[] Round => new (string, string, Sketch)[]
    {
        ("JK1", "ЖК1. Наружная диафрагма-кольцо + накладки на болтах",
            Sketch.RoundTubeBeam(120)
                .Rect(26, 61, 180, 9, P, true).Rect(26, 150, 180, 9, P, true)
                .Line(160, 56, 160, 82, B, 3).Line(190, 56, 190, 82, B, 3).Line(160, 138, 160, 164, B, 3).Line(190, 138, 190, 164, B, 3)
                .Solid(110, 92, 3, 36, I).Rect(110, 92, 40, 36, P, true).Dot(136, 102, 4, B).Dot(136, 118, 4, B)),
        ("JK2", "ЖК2. Балка приварена, сквозные диафрагмы",
            Sketch.RoundTubeBeam(118)
                .Rect(34, 70, 82, 7, P, true).Rect(34, 143, 82, 7, P, true)
                .Weld(116, 70, 6, -6).Weld(116, 150, 6, 6)
                .Solid(116, 95, 3, 30, I).Rect(116, 95, 40, 30, P, true).Dot(142, 104, 4, B).Dot(142, 116, 4, B)),
        ("JK3", "ЖК3. Приварная консоль + фланцевый стык на болтах",
            Sketch.RoundTubeBeam(186)
                .Rect(34, 70, 136, 7, P, true).Rect(34, 143, 136, 7, P, true).Rect(110, 77, 60, 66, P, true)
                .Solid(170, 40, 8, 140, P).Solid(178, 40, 8, 140, P).Line(178, 40, 178, 180, I, 1)
                .Dot(178, 55, 4, B).Dot(178, 92, 4, B).Dot(178, 128, 4, B).Dot(178, 165, 4, B)
                .Weld(170, 70, -6, -6).Weld(170, 150, -6, 6).Weld(186, 70, 6, -6).Weld(186, 150, 6, 6)),
    };
    public static (string, string, Sketch)[] Extra => new (string, string, Sketch)[]
    {
        ("J5", "Ж5. Торцевой фланец с вутом",
            Sketch.ColumnBeam(122).Tri(120, 150, 120, 200, 215, 150, P)
                .Solid(110, 40, 10, 170, P).Rect(110, 40, 10, 170, P)
                .Line(49, 73, 101, 73, P, 4).Line(49, 197, 101, 197, P, 4)
                .Weld(120, 70, 6, -6).Weld(120, 200, 6, 6)
                .Dot(115, 55, 4, B).Dot(115, 92, 4, B).Dot(115, 128, 4, B).Dot(115, 165, 4, B).Dot(115, 188, 4, B)),
        ("J6", "Ж6. Консоль-коротыш к полке + фланцевый стык",
            Sketch.ColumnBeam(186)
                .Rect(110, 70, 60, 7, P, true).Rect(110, 143, 60, 7, P, true).Rect(110, 77, 60, 66, P, true)
                .Line(49, 73, 101, 73, P, 4).Line(49, 147, 101, 147, P, 4)
                .Solid(170, 40, 8, 140, P).Solid(178, 40, 8, 140, P).Line(178, 40, 178, 180, I, 1)
                .Dot(178, 55, 4, B).Dot(178, 92, 4, B).Dot(178, 128, 4, B).Dot(178, 165, 4, B)
                .Weld(110, 70, 6, -6).Weld(110, 150, 6, 6).Weld(170, 70, -6, -6).Weld(170, 150, -6, 6).Weld(186, 70, 6, -6).Weld(186, 150, 6, 6)),
        ("P5", "П5. Опорный и верхний уголки",
            Sketch.ColumnBeam(122)
                .Rect(110, 150, 8, 45, P, true).Rect(118, 150, 47, 8, P, true)
                .Rect(110, 25, 8, 45, P, true).Rect(118, 62, 47, 8, P, true)
                .Line(145, 139, 145, 165, B, 3).Line(145, 55, 145, 82, B, 3)
                .Line(96, 180, 126, 180, B, 3).Line(96, 40, 126, 40, B, 3)),
        ("D1", "Д1. Двусторонний Ж1 (балки с двух сторон)",
            Sketch.BeamColumnBeam(false, 10, 10)
                .Solid(120, 40, 10, 140, P).Solid(200, 40, 10, 140, P)
                .Line(139, 73, 191, 73, P, 4).Line(139, 147, 191, 147, P, 4)
                .Weld(120, 70, -6, -6).Weld(120, 150, -6, 6).Weld(210, 70, 6, -6).Weld(210, 150, 6, 6)
                .Dot(125, 55, 4, B).Dot(125, 92, 4, B).Dot(125, 128, 4, B).Dot(125, 165, 4, B)
                .Dot(205, 55, 4, B).Dot(205, 92, 4, B).Dot(205, 128, 4, B).Dot(205, 165, 4, B)),
        ("D2", "Д2. Двусторонний П2 к стенке (общие болты)",
            Sketch.BeamColumnBeam(true, -25, -25)
                .Solid(155, 86, 8, 48, P).Solid(167, 86, 8, 48, P)
                .Solid(152, 86, 3, 48, I).Solid(175, 86, 3, 48, I)
                .Line(146, 96, 184, 96, B, 3).Line(146, 110, 184, 110, B, 3).Line(146, 124, 184, 124, B, 3)),
    };
}
