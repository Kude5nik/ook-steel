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
                .Rect(110, 62, 30, 8, P, true).BoltV(140, 159, 143).BoltV(128, 62, 77)
                .Weld(110, 159, 6, 6).Weld(110, 62, 6, -6).Solid(110, 159, 3, 40, I)),
        ("JT1", "ЖТ1. Наружные диафрагмы + накладки на болтах",
            Sketch.SquareTubeBeam(120)
                .Rect(26, 61, 180, 9, P, true).Rect(26, 150, 180, 9, P, true)
                .BoltV(160, 61, 77).BoltV(190, 61, 77).BoltV(160, 159, 143).BoltV(190, 159, 143)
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
                .BoltH(186, 170, 55).BoltH(186, 170, 92).BoltH(186, 170, 128).BoltH(186, 170, 165)
                .Weld(170, 70, -6, -6).Weld(170, 150, -6, 6).Weld(186, 70, 6, -6).Weld(186, 150, 6, 6)),
    };
    public static (string, string, Sketch)[] Round => new (string, string, Sketch)[]
    {
        ("JK1", "ЖК1. Наружная диафрагма-кольцо + накладки на болтах",
            Sketch.RoundTubeBeam(120)
                .Rect(26, 61, 180, 9, P, true).Rect(26, 150, 180, 9, P, true)
                .BoltV(160, 61, 77).BoltV(190, 61, 77).BoltV(160, 159, 143).BoltV(190, 159, 143)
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
                .BoltH(186, 170, 55).BoltH(186, 170, 92).BoltH(186, 170, 128).BoltH(186, 170, 165)
                .Weld(170, 70, -6, -6).Weld(170, 150, -6, 6).Weld(186, 70, 6, -6).Weld(186, 150, 6, 6)),
    };
    public static (string, string, Sketch)[] Extra => new (string, string, Sketch)[]
    {
        ("J5", "Ж5. Торцевой фланец с вутом",
            Sketch.ColumnBeam(122).Tri(120, 150, 120, 200, 215, 150, P)
                .Solid(110, 40, 10, 170, P).Rect(110, 40, 10, 170, P)
                .Line(49, 73, 101, 73, P, 4).Line(49, 197, 101, 197, P, 4)
                .Weld(120, 70, 6, -6).Weld(120, 200, 6, 6)
                .BoltH(120, 101, 55).BoltH(120, 101, 92).BoltH(120, 101, 128).BoltH(120, 101, 165).BoltH(120, 101, 188)),
        ("J6", "Ж6. Консоль-коротыш к полке + фланцевый стык",
            Sketch.ColumnBeam(186)
                .Rect(110, 70, 60, 7, P, true).Rect(110, 143, 60, 7, P, true).Rect(110, 77, 60, 66, P, true)
                .Line(49, 73, 101, 73, P, 4).Line(49, 147, 101, 147, P, 4)
                .Solid(170, 40, 8, 140, P).Solid(178, 40, 8, 140, P).Line(178, 40, 178, 180, I, 1)
                .BoltH(186, 170, 55).BoltH(186, 170, 92).BoltH(186, 170, 128).BoltH(186, 170, 165)
                .Weld(110, 70, 6, -6).Weld(110, 150, 6, 6).Weld(170, 70, -6, -6).Weld(170, 150, -6, 6).Weld(186, 70, 6, -6).Weld(186, 150, 6, 6)),
        ("P5", "П5. Опорный и верхний уголки",
            Sketch.ColumnBeam(122)
                .Rect(110, 150, 8, 45, P, true).Rect(118, 150, 47, 8, P, true)
                .Rect(110, 25, 8, 45, P, true).Rect(118, 62, 47, 8, P, true)
                .BoltV(145, 159, 143).BoltV(145, 62, 77)
                .BoltH(118, 101, 180).BoltH(118, 101, 40)),
        ("D1", "Д1. Двусторонний Ж1 (балки с двух сторон)",
            Sketch.BeamColumnBeam(false, 10, 10)
                .Solid(120, 40, 10, 140, P).Solid(200, 40, 10, 140, P)
                .Line(139, 73, 191, 73, P, 4).Line(139, 147, 191, 147, P, 4)
                .Weld(120, 70, -6, -6).Weld(120, 150, -6, 6).Weld(210, 70, 6, -6).Weld(210, 150, 6, 6)
                .BoltH(120, 139, 55).BoltH(120, 139, 92).BoltH(120, 139, 128).BoltH(120, 139, 165)
                .BoltH(210, 191, 55).BoltH(210, 191, 92).BoltH(210, 191, 128).BoltH(210, 191, 165)),
        ("D2", "Д2. Двусторонний П2 к стенке (общие болты)",
            Sketch.BeamColumnBeam(true, -25, -25)
                .Solid(155, 86, 8, 48, P).Solid(167, 86, 8, 48, P)
                .Solid(152, 86, 3, 48, I).Solid(175, 86, 3, 48, I)
                .BoltH(152, 178, 96).BoltH(152, 178, 110).BoltH(152, 178, 124)),
    };
    public static (string, string, Sketch)[] Extra2 => new (string, string, Sketch)[]
    {
        ("P6", "П6. Опорное ребро балки на столик",
            Sketch.ColumnBeam(124)
                .Rect(114, 70, 10, 95, P, true).Solid(124, 77, 3, 66, I)
                .Rect(110, 165, 16, 42, P, true).Weld(110, 207, 6, 6).Weld(110, 165, 6, -6)
                .BoltH(124, 101, 95, 3.5).BoltH(124, 101, 125, 3.5)),
        ("P7", "П7. Торцевой фланец на всю высоту (шарнир)",
            Sketch.ColumnBeam(118)
                .Solid(110, 70, 8, 80, P).Rect(110, 70, 8, 80, P).Solid(118, 77, 3, 66, I)
                .Weld(118, 70, 5, -5).Weld(118, 150, 5, 5)
                .BoltH(118, 101, 92, 3.5).BoltH(118, 101, 110, 3.5).BoltH(118, 101, 128, 3.5)),
        ("J7", "Ж7. Накладки на сварке (сварной Ж4)",
            Sketch.ColumnBeam(122)
                .Line(49, 65, 101, 65, P, 4).Line(49, 155, 101, 155, P, 4)
                .Rect(110, 61, 85, 9, P, true).Rect(110, 150, 85, 9, P, true)
                .Weld(195, 70, 6, -6).Weld(195, 150, 6, 6).Weld(110, 61, 6, -6).Weld(110, 159, 6, 6)
                .Solid(110, 92, 3, 36, I).Rect(110, 92, 45, 36, P, true).Dot(142, 102, 4, B).Dot(142, 118, 4, B)),
    };
}
