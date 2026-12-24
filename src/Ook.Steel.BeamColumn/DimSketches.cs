using System;
using System.Collections.Generic;
using System.Linq;
using Ook.Steel.Core.UI;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Dimension sketches of the dimensions window (not to scale), 330 x 220 drawing units.
    /// Dimension keys are parameter keys; labels are the letters shown next to the fields. No Revit types here:
    /// tools/SketchSvg renders them for checking without Revit.</summary>
    public static class DimSketches
    {
        /// <summary>P1 / P1w, H1 (tube = 1), H2 (tube = 2, plate through the tube): front view on the plate, top view;
        /// round: P1 on a round tube (drawn as a tube wall, round tube colour).</summary>
        public static IList<(string name, Sketch sketch)> FinPlate(bool Web, int tube = 0, bool round = false, bool channel = false, bool buttWeb = false)
        {
            var col = round ? MemberKind.ColumnRoundTube : tube > 0 ? MemberKind.ColumnSquareTube : MemberKind.ColumnI; var bm = channel ? MemberKind.BeamChannel : MemberKind.BeamI;
            bool tw = tube > 0 || round; double bx = buttWeb ? 50 : 70;   // beam end; R3: narrow root gap filled by the butt seams
            // front: column flange face on the left (web variant: column web, flanges cut; tube: inner face of the wall dashed), beam to the right
            var f = Sketch.Plain().Mem(0, 0, 45, 220, col).MemLine(tw ? 38 : 25, 0, tw ? 38 : 25, 220, col, Web || tw)
                .Mem(bx, 40, 330 - bx, 140, bm).MemLine(bx, 47, 330, 47, bm, channel).MemLine(bx, 173, 330, 173, bm, channel);
            if (buttWeb) f.Solid(45, 40, 5, 7, Sketch.Ink).Solid(45, 173, 5, 7, Sketch.Ink).Solid(45, 55, 5, 110, Sketch.Ink);
            f.Rect(tube == 2 ? 0 : 45, 62, tube == 2 ? 150 : 105, 96, Sketch.Plate, true).Solid(45, 62, 2.5, 96, Sketch.Ink);
            f.Repeat("rows", 80, 140, 3, true, (s, y) => s.Dot(125, y, 5, Sketch.Bolt).Dot(125, y, 2, Sketch.Background), (s, p, q) => s.DimV(178, p, q, "p1", "p1", 132),
                68, 152, (s, p, q) => s.DimV(178, 62, p, "e1", "e1", 155).DimV(178, q, 158, "e1", "e1", 155));
            f.DimV(178, 40, 62, "top", "c", 155)
             .DimH(bx, 125, 202, "eb", "eb", 145).DimH(125, 150, 202, "e2", "e2", 160);
            if (buttWeb) f.DimHSide(45, bx, 28, "gap", "g", 40); else f.DimH(45, bx, 28, "gap", "g", 40);
            // top: plate beside the beam web, welds both sides at the column
            var t = Sketch.Plain();
            if (tw) t.Mem(38, 10, 7, 200, col).Mem(12, 10, 7, 200, col);   // tube: near and far wall (cut in plan)
            else t.Mem(25, 10, 20, 200, col).Mem(0, 105, 25, 10, col);
            t.Mem(bx, channel ? 38 : 50, 330 - bx, channel ? 74 : 116, bm).Mem(bx, 104, 330 - bx, 8, bm)
                .Rect(tube == 2 ? 0 : 45, 112, tube == 2 ? 150 : 105, 12, Sketch.Plate, true).Weld(45, 124, 6, 6)
                .BoltV(125, 104, 124, 3)
                .DimV(178, 112, 124, "tp", "tp", 152).Tag(50, 128, 78, 150, "kf", "kf");
            if (buttWeb) t.DimHSide(45, bx, 36, "gap", "g", 50); else t.DimH(45, bx, 36, "gap", "g", 105);
            if (buttWeb) t.Solid(45, 104, 5, 8, Sketch.Ink); else t.Weld(45, 112, 6, -6);   // R3: the web is butt welded to the column
            if (tube == 2) t.Weld(12, 112, -6, -6).Weld(12, 124, -6, 6).DimH(0, 12, 190, "pr", "a", 124);
            return new List<(string, Sketch)> { ("Front", f), ("Top", t) };
        }

        // I-beam cross-section seen from the column side (end view), flanges y0..y0+tf and y1-tf..y1, web centred on xc
        static Sketch BeamSection(Sketch s, double xc, double y0, double y1, double bf, double tf = 8, double tw = 8)
        {
            var bm = MemberKind.BeamI;
            return s.Mem(xc - bf / 2, y0, bf, tf, bm).Mem(xc - bf / 2, y1 - tf, bf, tf, bm).Mem(xc - tw / 2, y0 + tf, tw, y1 - y0 - 2 * tf, bm);
        }
        // channel cross-section, web back at x, flanges toward +x, tapered inner faces
        static Sketch ChannelSection(Sketch s, double x, double y0, double y1, double b, double tw = 8)
        {
            var (fill, line) = Sketch.MemberColors(MemberKind.BeamChannel); double r = x + tw, tip = x + b;
            var pts = new[] { x, y0, tip, y0, tip, y0 + 7, r + 5, y0 + 12, r, y0 + 17, r, y1 - 17, r + 5, y1 - 12, tip, y1 - 7, tip, y1, x, y1 };
            s.MemPoly(pts, fill, line);
            return s;
        }
        static Sketch Bolts(Sketch s, double[] xs, double[] ys)
        {
            foreach (var x in xs) foreach (var y in ys) s.Dot(x, y, 5, Sketch.Bolt).Dot(x, y, 2, Sketch.Background);
            return s;
        }

        /// <summary>P2 / P2w / P7: end plate seen from the beam side (on the plate) and from the side.</summary>
        public static IList<(string name, Sketch sketch)> EndPlate(bool web, bool full, bool channel = false, bool tube = false)
        {
            var col = tube ? MemberKind.ColumnSquareTube : MemberKind.ColumnI; var bm = channel ? MemberKind.BeamChannel : MemberKind.BeamI;
            double bt = full ? 30 : 20, bb = full ? 190 : 200; // beam top / bottom
            double yt = full ? 22 : 50, yb = full ? 198 : 170;          // plate top / bottom
            var rows = full ? new[] { 60.0, 110, 160 } : new[] { 70.0, 110, 150 };
            var f = (channel ? ChannelSection(Sketch.Plain(), 152, bt, bb, 63) : BeamSection(Sketch.Plain(), 165, bt, bb, 130)).Rect(115, yt, 100, yb - yt, Sketch.Plate, true);
            f.Repeat("rows", rows[0], rows[2], 3, true, (s, y) => Bolts(s, new[] { 135.0, 195 }, new[] { y }), (s, p, q) => s.DimV(262, p, q, "p1", "p1", 200),
                yt + 10, yb - 10, full ? null : (Action<Sketch, double, double>)((s, p, q) => s.DimV(262, yt, p, "e1", "e1", 215).DimV(262, q, yb, "e1", "e1", 215)));
            double yd = 13;
            f.DimH(115, 135, yd, "e2", "e2", yt).DimH(135, 195, yd, "g", "p2", rows[0]).DimH(195, 215, yd, "e2", "e2", yt);
            if (full) f.DimV(262, yt, bt, "ov", "u", 230).DimV(262, bb, yb, "ov", "u", 230);
            else f.DimV(262, bt, yt, "top", "c", 230);
            var t = (tube ? Sketch.Plain().Mem(0, 0, 50, 220, col).MemLine(40, 0, 40, 220, col, true) : Sketch.Plain().Mem(20, 0, 30, 220, col).MemLine(30, 0, 30, 220, col, web))
                .Mem(60, bt, 270, bb - bt, bm).MemLine(60, bt + 8, 330, bt + 8, bm, channel).MemLine(60, bb - 8, 330, bb - 8, bm, channel)
                .Rect(50, yt, 10, yb - yt, Sketch.Plate, true).Solid(60, full ? bt + 8 : yt, 3, full ? bb - bt - 16 : yb - yt, Sketch.Ink);
            if (full) t.Weld(60, bt, 6, -6).Weld(60, bb, 6, 6);
            t.Repeat("rows", rows[0], rows[2], 3, true, (s, y) => { if (tube) s.Line(16, y, 60, y, Sketch.Bolt, 2.1).Solid(60, y - 7.5, 2.5, 15, Sketch.Bolt).Solid(62.5, y - 5.5, 4, 11, Sketch.Bolt); else s.BoltH(30, 60, y, 3.5); }, null, yt + 10, yb - 10);
            t.DimH(50, 60, 212, "tp", "tp", yb).Tag(62, full ? 178 : yb - 12, 100, full ? 160 : yb - 30, "kf", "kf");
            return new List<(string, Sketch)> { ("On the plate", f), ("Side", t) };
        }

        /// <summary>R1 / R2 / R5: end plate on the column flange; R5 with the haunch under the beam.</summary>
        public static IList<(string name, Sketch sketch)> ExtendedEndPlate(bool flush, bool haunch)
        {
            var col = MemberKind.ColumnI; var bm = MemberKind.BeamI;
            double bt = haunch ? 30 : 50, bb = haunch ? 120 : 170;            // beam top / bottom (end view)
            double pt = flush ? bt - 8 : bt - 30, pb = haunch ? 205 : flush ? bb + 8 : bb + 30;
            var rows = new List<double>();
            if (!flush) rows.Add(bt - 15);
            rows.Add(bt + 8 + 15); rows.Add(bb - 8 - 15);
            if (haunch) { rows.Add(bb + 15); rows.Add(pb - 6 - 22); }
            bool low = !flush && !haunch;   // the part under the beam can be switched off
            var f = BeamSection(Sketch.Plain(), 165, bt, bb, 120).Rect(110, pt, 110, (low ? bb : pb) - pt, Sketch.Plate, true);
            if (low) f.Repeat("below", bb + 14, bb + 16, 1, false, (s, y) => Bolts(s.Rect(110, bb, 110, pb - bb, Sketch.Plate, true), new[] { 135.0, 195 }, new[] { y }));
            if (haunch) f.Rect(105, pb - 14, 120, 8, Sketch.Plate, true).Rect(161, bb, 8, pb - 14 - bb, Sketch.Plate, true);
            Bolts(f, new[] { 135.0, 195 }, rows.ToArray());
            int inner = flush ? 0 : 1;
            f.Repeat("mid", rows[inner], rows[inner + 1], 0, false, (s, y) => Bolts(s, new[] { 135.0, 195 }, new[] { y }));
            f.DimH(110, 135, pt - 10, "e2", "e2", pt).DimH(135, 195, pt - 10, "g", "p2", rows[0]).DimH(195, 220, pt - 10, "e2", "e2", pt);
            double x = 262;
            if (low) f.When("!capS", true, s => s.DimV(x, pt, rows[0], "ex", "ex", 225).DimV(x, rows[0], bt, "mx", "mx", 225));
            else if (!flush) f.DimV(x, pt, rows[0], "ex", "ex", 225).DimV(x, rows[0], bt, "mx", "mx", 225);
            else f.DimV(x, pt, bt, "ex", "ex", 225);
            f.DimV(x, bt + 8, rows[flush ? 0 : 1], "mx", "mx", 225);
            if (haunch) f.DimV(x, rows[rows.Count - 1], pb - 14, "mxH", "mxH", 225).DimV(x, pb - 6, pb, "exH", "exH", 225).DimV(300, bb, pb - 6, "hH", "hH", 230);
            // side: column with stiffeners, plate, beam (and haunch)
            double st = haunch ? 30 : 50, sb = haunch ? 120 : 170;
            var t = Sketch.Plain().Mem(0, 0, 50, 220, col).MemLine(10, 0, 10, 220, col).MemLine(40, 0, 40, 220, col)
                .Mem(60, st, 270, sb - st, bm).MemLine(60, st + 8, 330, st + 8, bm).MemLine(60, sb - 8, 330, sb - 8, bm)
                .Rect(50, pt, 10, (low ? bb : pb) - pt, Sketch.Plate, true)
                .Rect(10, st, 30, 8, Sketch.Plate, true).Weld(60, st, 6, -6).Weld(60, sb, 6, 6);
            if (haunch) t.Tri(60, sb, 60, pb - 14, 230, sb, Sketch.Plate).Rect(10, pb - 14, 30, 8, Sketch.Plate, true).DimH(60, 230, 214, "Lh", "Lh", sb);
            else t.Rect(10, sb - 8, 30, 8, Sketch.Plate, true);
            if (low) t.Repeat("below", bb + 14, bb + 16, 1, false, (s, y) => s.Rect(50, bb, 10, pb - bb, Sketch.Plate, true).BoltH(40, 60, y, 3.5));
            foreach (var y in rows) t.BoltH(40, 60, y, 3.5);   // head on the inner face of the near column flange
            t.Repeat("mid", rows[inner], rows[inner + 1], 0, false, (s, y) => s.BoltH(40, 60, y, 3.5));
            if (low)
            {
                // cap plate flush with the beam top instead of the top stiffener: the column, the end plate and the bolts end below it
                var (none, edge) = (Sketch.Background, Sketch.Background); double last = rows[rows.Count - 1];
                f.When("capS", false, s => s.MemPoly(new[] { 100.0, 0, 230, 0, 230, bt, 100, bt }, none, edge).Line(110, bt, 220, bt, Sketch.Plate, 2));
                f.When("capS&below", false, s => s.DimV(x, last, pb, "ex", "ex", 225).DimV(x, bb, last, "mx", "mx", 225));
                t.When("capS", false, s => s.MemPoly(new[] { -2.0, -2, 75, -2, 75, bt, -2, bt }, none, edge).Rect(0, bt, 50, 8, Sketch.Plate, true));
                t.When("!capS", true, s => s.Tag(30, st, 80, st - 26, "tst", "ts")); t.When("capS", false, s => s.Tag(30, sb - 4, 80, sb + 40, "tst", "ts"));
            }
            else t.Tag(30, st, 80, st - 26, "tst", "ts");
            t.DimH(50, 60, haunch ? 12 : 16, "tp", "tp", pt)
             .Tag(66, st - 4, 140, st - 12, "kff", "kf1").Tag(63, (st + sb) / 2, 110, (st + sb) / 2 + 20, "kfw", "kf2");
            var list = new List<(string, Sketch)> { ("On the plate", f), ("Side", t) };
            return list;
        }

        /// <summary>R6: stub welded to the column flange, beam spliced to it with two extended end plates.</summary>
        public static IList<(string name, Sketch sketch)> StubSplice(bool tube = false, bool round = false)
        {
            if (tube || round) return StubSpliceTube(round);
            var col = MemberKind.ColumnI; var bm = MemberKind.BeamI;
            var front = ExtendedEndPlate(false, false)[0].sketch;
            const double bt = 50, bb = 170, pt = 20, pb = 200;
            var rows = new[] { 35.0, 73, 147, 185 };
            var t = Sketch.Plain().Mem(0, 0, 50, 220, col).MemLine(10, 0, 10, 220, col).MemLine(40, 0, 40, 220, col)
                .Mem(190, bt, 140, bb - bt, bm).MemLine(190, bt + 8, 330, bt + 8, bm).MemLine(190, bb - 8, 330, bb - 8, bm)
                .Rect(50, bt + 8, 120, bb - bt - 16, Sketch.Plate, true, 1)                       // stub web
                .Rect(50, bt, 120, 8, Sketch.Plate, true).Rect(50, bb - 8, 120, 8, Sketch.Plate, true) // stub flanges
                .Rect(170, pt, 10, pb - pt, Sketch.Plate, true).Rect(180, pt, 10, pb - pt, Sketch.Plate, true)
                .Rect(10, bt, 30, 8, Sketch.Plate, true).Rect(10, bb - 8, 30, 8, Sketch.Plate, true)
                .Weld(50, bt, 6, -6).Weld(50, bb, 6, 6).Weld(170, bt, -6, -6).Weld(170, bb, -6, 6).Weld(190, bt, 6, -6).Weld(190, bb, 6, 6);
            foreach (var y in rows) t.BoltH(170, 190, y, 3.5);
            t.DimH(50, 170, 212, "Ls", "Ls", bb).DimH(170, 180, 10, "tp", "tp", pt).DimH(180, 190, 10, "tp", "tp", pt)
             .Tag(30, bt, 25, 28, "tst", "ts").Tag(110, bt + 4, 120, 28, "tfs", "tfs").Tag(110, 100, 120, 120, "tws", "tws")
             .Tag(196, bt - 4, 250, 30, "kff", "kf1").Tag(193, 110, 250, 125, "kfw", "kf2");
            return new List<(string, Sketch)> { ("On the plate", front), ("Side", t) };
        }

        /// <summary>S3: stub on through diaphragms of a square tube, end plate splice.</summary>
        static IList<(string name, Sketch sketch)> StubSpliceTube(bool round)
        {
            var col = round ? MemberKind.ColumnRoundTube : MemberKind.ColumnSquareTube; var bm = MemberKind.BeamI;
            var front = ExtendedEndPlate(false, false)[0].sketch;
            const double bt = 50, bb = 170, pt = 20, pb = 200;
            var rows = new[] { 35.0, 73, 147, 185 };
            var t = Sketch.Plain().Mem(0, 0, 50, 220, col).MemLine(7, 0, 7, 220, col, true).MemLine(43, 0, 43, 220, col, true)
                .Mem(190, bt, 140, bb - bt, bm).MemLine(190, bt + 8, 330, bt + 8, bm).MemLine(190, bb - 8, 330, bb - 8, bm)
                .Rect(50, bt + 8, 120, bb - bt - 16, Sketch.Plate, true, 1)                         // stub web
                .Rect(-1, bt - 3, 64, 14, Sketch.Plate, true).Rect(-1, bb - 11, 64, 14, Sketch.Plate, true) // through diaphragms, centred on the flanges
                .Rect(67, bt, 103, 8, Sketch.Plate, true).Rect(67, bb - 8, 103, 8, Sketch.Plate, true)  // stub flanges
                .Rect(170, pt, 10, pb - pt, Sketch.Plate, true).Rect(180, pt, 10, pb - pt, Sketch.Plate, true)
                .Weld(50, bt - 3, 5, -5).Weld(50, bb + 3, 5, 5).Solid(63, bt, 4, 8, Sketch.Ink).Solid(63, bb - 8, 4, 8, Sketch.Ink)   // flange butt welds, flat
                .Weld(170, bt, -6, -6).Weld(170, bb, -6, 6).Weld(190, bt, 6, -6).Weld(190, bb, 6, 6);
            foreach (var y in rows) t.BoltH(170, 190, y, 3.5);
            OnEnd(t, 0, 50, bt - 3, 14);
            t.DimH(50, 170, 212, "Ls", "Ls", bb).DimH(50, 63, 28, "pr", "a", bt - 3).DimH(63, 67, 196, "root", "g", bb).DimV(80, bt - 3, bt + 11, "td", "td", 63)
             .DimH(170, 180, 10, "tp", "tp", pt).DimH(180, 190, 10, "tp", "tp", pt)
             .Tag(120, bt + 4, 125, 28, "tfs", "tfs").Tag(110, 100, 120, 120, "tws", "tws").Tag(52, bb + 6, 30, 200, "kfd", "kfd")
             .Tag(196, bt - 4, 250, 30, "kff", "kf1").Tag(193, 110, 250, 125, "kfw", "kf2");
            return new List<(string, Sketch)> { ("On the plate", front), ("Side", t), ("Diaphragm", TubeDiaphragmPlan(160, round)) };
        }

        /// <summary>S and C types, tick "Upper diaphragm on the end of the tube": nothing of the tube (l to r) above the plate, whose top is at y.</summary>
        static void OnEnd(Sketch s, double l, double r, double y, double t) =>
            s.When("capD", false, q => (l > 0 ? q.Weld(l, y + t, -5, 5) : q).Weld(r, y + t, 5, 5).MemPoly(new[] { l - 7, -2, r + 7, -2, r + 7, y - 0.8, l - 7, y - 0.8 }, Sketch.Background, Sketch.Background));

        /// <summary>Plan on a through diaphragm of a square tube (S2, S3): projection a all round, corners cut, beam flange to the right.
        /// round (C2, C3): an octagon round the tube.</summary>
        static Sketch TubeDiaphragmPlan(double beamX, bool round = false)
        {
            var col = round ? MemberKind.ColumnRoundTube : MemberKind.ColumnSquareTube; var bm = MemberKind.BeamI;
            if (round)
                return Sketch.Plain().Mem(beamX, 80, 330 - beamX, 60, bm)
                    .Poly(new double[] { 61, 40, 119, 40, 160, 81, 160, 139, 119, 180, 61, 180, 20, 139, 20, 81 }, Sketch.Plate)
                    .MemTube(90, 110, 50, 8, col)
                    .DimH(140, 160, 28, "pr", "a", 40).DimV(190, 160, 180, "pr", "a", 160).Note(76, 113, "d0 × t0");
            return Sketch.Plain().Mem(beamX, 80, 330 - beamX, 60, bm)
                .Poly(new double[] { 40, 40, 140, 40, 160, 60, 160, 160, 140, 180, 40, 180, 20, 160, 20, 60 }, Sketch.Plate)
                .Mem(40, 60, 100, 100, col).Solid(48, 68, 84, 84, Sketch.Background).MemLine(48, 68, 132, 68, col).MemLine(48, 152, 132, 152, col)
                .MemLine(48, 68, 48, 152, col).MemLine(132, 68, 132, 152, col)
                .DimH(140, 160, 28, "pr", "a", 40).DimV(190, 160, 180, "pr", "a", 160).Note(60, 112, "b0 × h0");
        }

        /// <summary>P3 / P3w: stiffened seat under the beam, top restraint plate.</summary>
        public static IList<(string name, Sketch sketch)> Seat(bool web, bool tube = false, bool channel = false, bool round = false)
        {
            if (channel) return ChannelSeat(web, tube, round);
            var col = tube ? MemberKind.ColumnSquareTube : MemberKind.ColumnI; var bm = MemberKind.BeamI;
            var t = Sketch.Plain().Mem(0, 0, 40, 220, col).MemLine(tube ? 33 : 20, 0, tube ? 33 : 20, 220, col, web || tube)
                .Mem(60, 40, 270, 100, bm).MemLine(60, 47, 330, 47, bm).MemLine(60, 133, 330, 133, bm)
                .Rect(40, 140, 110, 10, Sketch.Plate, true)                     // seat plate
                .Tri(40, 150, 40, 205, 140, 150, Sketch.Plate)                     // stiffener
                .Rect(40, 30, 95, 8, Sketch.Plate, true)                           // top plate on the top flange
                .BoltV(110, 150, 133, 3.5).BoltV(110, 30, 47, 3).Weld(40, 140, 6, -6).Weld(40, 150, 6, 6);
            t.DimH(40, 60, 18, "gap", "g", 30).DimH(60, 110, 214, "eb", "eb", 150).DimH(40, 150, 196, "a", "a", 150)
             .DimV(165, 140, 150, "ts", "ts", 150).DimV(20 + 6, 150, 205, "hs", "hs").DimV(165, 30, 38, "tt", "tt", 135)
             .DimH(110, 135, 12, "et", "et", 30).Tag(80, 170, 120, 185, "tst", "tst").Tag(46, 138, 75, 118, "kf", "kf");
            var e = BeamSection(Sketch.Plain(), 165, 40, 140, 140).Rect(105, 140, 120, 10, Sketch.Plate, true).Rect(160, 150, 10, 55, Sketch.Plate, true)
                .Rect(115, 30, 100, 8, Sketch.Plate, true);
            foreach (var x in new[] { 130.0, 200 }) e.BoltV(x, 150, 133, 3.5).BoltV(x, 30, 47, 3);
            e.DimH(130, 200, 18, "g", "p2", 30).DimH(105, 225, 218, "bs", "bs", 150);
            return new List<(string, Sketch)> { ("Side", t), ("From the beam end", e) };
        }

        /// <summary>P3 / P3w / H3 for a channel beam: one bolt line in the flange, stiffener under the web.</summary>
        static IList<(string name, Sketch sketch)> ChannelSeat(bool web, bool tube, bool round)
        {
            var col = round ? MemberKind.ColumnRoundTube : tube ? MemberKind.ColumnSquareTube : MemberKind.ColumnI; var bm = MemberKind.BeamChannel; bool tw = tube || round;
            var t = Sketch.Plain().Mem(0, 0, 40, 220, col).MemLine(tw ? 33 : 20, 0, tw ? 33 : 20, 220, col, web || tw)
                .Mem(60, 40, 270, 100, bm).MemLine(60, 47, 330, 47, bm, true).MemLine(60, 133, 330, 133, bm, true)
                .Rect(40, 140, 145, 10, Sketch.Plate, true).Rect(40, 150, 145, 48, Sketch.Plate, true).Rect(40, 32, 95, 8, Sketch.Plate, true)
                .BoltV(110, 32, 49, 3).Weld(40, 32, 6, -6).Solid(40, 150, 3, 48, Sketch.Ink);
            t.Repeat("ns", 110, 155, 2, true, (s, x) => s.BoltV(x, 150, 133, 3.5), (s, p, q) => s.DimH(p, q, 122, "pb", "p1", 133),
                80, 175, (s, p, q) => s.DimH(60, p, 122, "eb", "eb", 133));
            t.DimH(40, 60, 18, "gap", "g", 32).DimH(40, 185, 215, "a", "a", 198)
             .DimV(200, 140, 150, "ts", "ts", 185).DimV(225, 150, 198, "hs", "hs", 185).DimV(165, 32, 40, "tt", "tt", 135)
             .DimH(110, 135, 12, "et", "et", 30).Tag(43, 185, 75, 178, "kf", "kf");
            var e = ChannelSection(Sketch.Plain(), 120, 40, 140, 90).Rect(108, 140, 107, 10, Sketch.Plate, true).Rect(118, 150, 12, 48, Sketch.Plate, true)
                .Rect(108, 32, 107, 8, Sketch.Plate, true).BoltV(170, 150, 131, 3.5).BoltV(170, 32, 51, 3)
                .Weld(118, 150, -5, 5).Weld(130, 150, 5, 5)
                .DimH(120, 170, 18, "w1", "w1", 30).DimH(108, 215, 215, "bs", "bs", 150).Tag(124, 175, 165, 185, "tst", "tst");
            return new List<(string, Sketch)> { ("Side", t), ("From the beam end", e) };
        }

        /// <summary>P6: beam end bearing stiffener on a thick seat, erection bolts.</summary>
        public static IList<(string name, Sketch sketch)> BearingSeat()
        {
            var col = MemberKind.ColumnI; var bm = MemberKind.BeamI;
            var t = Sketch.Plain().Mem(0, 0, 40, 220, col).MemLine(20, 0, 20, 220, col)
                .Mem(50, 30, 280, 120, bm).MemLine(50, 37, 330, 37, bm).MemLine(50, 143, 330, 143, bm)
                .Rect(40, 30, 10, 135, Sketch.Plate, true)                        // bearing stiffener on the column face, planed end below the beam
                .Rect(40, 165, 30, 40, Sketch.Plate, true)                        // seat
                .BoltH(20, 50, 60, 3.5).BoltH(20, 50, 100, 3.5).Weld(50, 37, 5, 5).Weld(40, 205, 6, 6);
            t.DimH(40, 70, 214, "ts", "ts", 205).DimV(85, 150, 165, "ar", "ar", 50).DimV(85, 165, 205, "hs", "hs", 70)
             .DimV(110, 30, 60, "bt", "c", 50).DimV(110, 60, 100, "bp", "p1", 50).Tag(46, 120, 100, 125, "tr", "tr")
             .Tag(54, 44, 120, 15, "kf", "kf").Tag(42, 208, 34, 186, "kfs", "kfs");
            var e = BeamSection(Sketch.Plain(), 165, 30, 150, 120).Rect(110, 30, 110, 135, Sketch.Plate, true).Rect(100, 165, 130, 40, Sketch.Plate, true);
            Bolts(e, new[] { 135.0, 195 }, new[] { 60.0, 100 });
            e.DimH(135, 195, 50, "g", "p2", 60).DimH(110, 220, 18, "br", "br", 30).DimH(100, 230, 214, "bs", "bs", 205);
            return new List<(string, Sketch)> { ("Side", t), ("From the beam end", e) };
        }

        /// <summary>Tick "Bearing seat" of the end plate joints (R1, R2, R5).</summary>
        public static IList<(string name, Sketch sketch)> WithSeat(IList<(string name, Sketch sketch)> views)
        {
            var col = MemberKind.ColumnI; var bm = MemberKind.BeamI;
            var t = Sketch.Plain().Mem(0, 0, 60, 220, col).MemLine(45, 0, 45, 220, col)
                .Mem(74, 0, 256, 80, bm).MemLine(74, 70, 330, 70, bm).Weld(74, 80, 6, 6)
                .Rect(60, 0, 14, 115, Sketch.Plate, true).BoltH(45, 74, 98)
                .Rect(60, 115, 34, 70, Sketch.Plate, true).Weld(60, 185, 6, 6);
            t.DimH(60, 94, 212, "seT", "ts", 185).DimV(120, 115, 185, "seH", "hs", 94).Tag(63, 188, 30, 205, "seK", "kfs");
            var e = BeamSection(Sketch.Plain(), 165, -40, 80, 120).Rect(105, 0, 120, 115, Sketch.Plate, true).Rect(105, 115, 120, 70, Sketch.Plate, true);
            Bolts(e, new[] { 135.0, 195 }, new[] { 98.0 });
            e.DimH(105, 225, 212, "seB", "bs", 185).DimV(262, 115, 185, "seH", "hs", 225);
            return views.Concat(new[] { ("Bearing seat", t), ("Bearing seat, front", e) }).ToList();
        }

        /// <summary>R3: beam welded to the column flange, erection fin plate.</summary>
        public static IList<(string name, Sketch sketch)> Welded(bool tube = false, bool round = false)
        {
            if (tube || round)
            {
                var tc = round ? MemberKind.ColumnRoundTube : MemberKind.ColumnSquareTube; var tb = MemberKind.BeamI;
                var s = Sketch.Plain().Mem(20, 0, 60, 220, tc).MemLine(27, 0, 27, 220, tc, true).MemLine(73, 0, 73, 220, tc, true)
                    .Mem(99, 50, 231, 120, tb).MemLine(99, 58, 330, 58, tb).MemLine(99, 162, 330, 162, tb)
                    .Rect(8, 47, 87, 14, Sketch.Plate, true).Rect(8, 159, 87, 14, Sketch.Plate, true)   // through diaphragms, centred on the flanges
                    .Weld(20, 47, -5, -5).Weld(80, 47, 5, -5).Weld(20, 173, -5, 5).Weld(80, 173, 5, 5)
                    .Solid(95, 50, 4, 8, Sketch.Ink).Solid(95, 162, 4, 8, Sketch.Ink).Rect(80, 82, 70, 56, Sketch.Plate, false, 1);
                OnEnd(s, 20, 80, 47, 14);
                s.DimH(80, 95, 28, "pr", "a", 47).DimH(95, 99, 196, "root", "g", 170).DimV(120, 47, 61, "td", "td", 95)
                 .Tag(83, 175, 60, 205, "kfd", "kfd");
                var tl = new List<(string, Sketch)> { ("Side", s), ("Diaphragm", TubeDiaphragmPlan(160, round)) };
                foreach (var (n, sk) in FinPlate(false, round ? 0 : 1, round)) tl.Add(("Web fin plate: " + n, sk));
                return tl;
            }
            var col = MemberKind.ColumnI; var bm = MemberKind.BeamI;
            var t = Sketch.Plain().Mem(0, 0, 50, 220, col).MemLine(10, 0, 10, 220, col).MemLine(40, 0, 40, 220, col)
                .Mem(55, 50, 275, 120, bm).MemLine(55, 58, 330, 58, bm).MemLine(55, 162, 330, 162, bm)
                .Rect(10, 50, 30, 8, Sketch.Plate, true).Rect(10, 162, 30, 8, Sketch.Plate, true)
                .Solid(50, 50, 5, 8, Sketch.Ink).Solid(50, 162, 5, 8, Sketch.Ink).Solid(50, 66, 5, 88, Sketch.Ink).Weld(40, 58, -5, 5).Rect(50, 80, 60, 60, Sketch.Plate, false, 1);
            t.DimHSide(50, 55, 30, "gap", "g", 50).Tag(25, 170, 80, 200, "tst", "ts").Tag(37, 61, 30, 112, "kfw", "kf2");
            var list = new List<(string, Sketch)> { ("Side", t) };
            foreach (var (n, sk) in FinPlate(false, buttWeb: true)) list.Add(("Erection plate: " + n, sk));
            return list;
        }

        /// <summary>R4 / R4w / R7: flange plates (bolted or welded to the beam flanges), web on a fin plate.</summary>
        public static IList<(string name, Sketch sketch)> FlangePlates(bool web, bool welded, bool tube = false, bool round = false)
        {
            if (round) return ExternalRing();
            if (tube) return ExternalDiaphragms();
            var col = MemberKind.ColumnI; var bm = MemberKind.BeamI;
            // top view on the top flange plate
            var p = Sketch.Plain().Mem(20, 10, 20, 200, col).Mem(65, 55, 265, 110, bm).Rect(40, 70, 200, 80, Sketch.Plate, true);
            if (welded) p.Solid(160, 70, 80, 2, Sketch.Ink).Solid(160, 148, 80, 2, Sketch.Ink).Solid(238, 70, 2, 80, Sketch.Ink)
                .DimH(160, 240, 196, "fLw", "Lw", 150).Tag(200, 150, 230, 185, "kfb", "kfb");
            else
            {
                Bolts(p, new[] { 120.0, 165, 210 }, new[] { 90.0, 130 });
                p.DimH(65, 120, 196, "feb", "eb", 150).DimH(120, 165, 196, "fp", "p1", 150).DimH(165, 210, 196, "fp", "p1", 150).DimH(210, 240, 196, "fe1", "e1", 150)
                 .DimV(262, 90, 130, "fg", "p2", 215);
            }
            p.DimV(300, 70, 150, "fB", "b", 245).DimH(40, 65, 40, "gap", "g", 70);
            if (web)
            {
                // to the column web: the plate fills the column between the flanges and tapers to the beam outside them
                p = Sketch.Plain().Mem(20, 20, 60, 180, col).Solid(28, 30, 53, 160, Sketch.Background).MemLine(28, 30, 80, 30, col).MemLine(28, 190, 80, 190, col).MemLine(28, 30, 28, 190, col)
                    .Mem(95, 60, 235, 100, bm).Poly(new double[] { 28, 30, 80, 30, 250, 60, 250, 160, 80, 190, 28, 190 }, Sketch.Plate)
                    .Weld(28, 190, 5, -5).Weld(28, 30, 5, 5);
                Bolts(p, new[] { 140.0, 183, 226 }, new[] { 90.0, 130 });
                p.DimH(95, 140, 206, "feb", "eb", 160).DimH(140, 183, 206, "fp", "p1", 160).DimH(183, 226, 206, "fp", "p1", 160).DimH(226, 250, 206, "fe1", "e1", 160)
                 .DimV(270, 90, 130, "fg", "p2", 230).DimV(12, 30, 190, "fB", "b", 25).DimH(28, 95, 12, "gap", "g", 30);
            }
            // side
            var t = Sketch.Plain().Mem(0, 0, 40, 220, col).MemLine(10, 0, 10, 220, col, web)
                .Mem(65, 50, 265, 120, bm).MemLine(65, 58, 330, 58, bm).MemLine(65, 162, 330, 162, bm)
                .Rect(40, 40, 200, 10, Sketch.Plate, true).Rect(40, 170, 200, 10, Sketch.Plate, true)
                .Rect(10, 40, 30, 8, Sketch.Plate, true).Rect(10, 172, 30, 8, Sketch.Plate, true).Weld(40, 40, 6, -6).Weld(40, 180, 6, 6);
            if (!welded) foreach (var x in new[] { 120.0, 165, 210 }) t.BoltV(x, 40, 58, 3).BoltV(x, 180, 162, 3);
            t.DimV(255, 40, 50, "ft", "tf", 240).Tag(25, 180, 70, 205, "tst", "ts").Tag(44, 36, 120, 18, "kfp", "kfp");
            var list = new List<(string, Sketch)> { ("Top", p), ("Side", t) };
            if (!web && !welded)
            {
                var w = Sketch.Plain().Mem(20, 10, 20, 200, col).Mem(65, 65, 265, 90, bm).Poly(new double[] { 40, 30, 50, 30, 240, 65, 240, 155, 50, 190, 40, 190 }, Sketch.Plate);
                Bolts(w, new[] { 120.0, 165, 210 }, new[] { 92.0, 128 });
                w.DimV(300, 65, 155, "fB", "b", 245).DimV(12, 30, 190, "fBc", "bc", 38);
                list.Add(("Wider at the column", w));
            }
            foreach (var (n, sk) in FinPlate(web)) list.Add(("Web fin plate: " + n, sk));
            return list;
        }
    
        /// <summary>S1: external diaphragms round a square tube, front pieces bolted to the beam flanges.</summary>
        static IList<(string name, Sketch sketch)> ExternalDiaphragms()
        {
            var col = MemberKind.ColumnSquareTube; var bm = MemberKind.BeamI;
            // plan on the top diaphragm: one plate round the tube, back corners cut, tapering to the plate width b over the beam flange
            var p = Sketch.Plain().Mem(90, 75, 240, 70, bm)
                .Poly(new double[] { 50, 48, 245, 75, 245, 145, 50, 172, 15, 172, 3, 160, 3, 60, 15, 48 }, Sketch.Plate)
                .Mem(15, 60, 60, 100, col).Solid(21, 66, 48, 88, Sketch.Background)
                .MemLine(21, 66, 69, 66, col).MemLine(21, 154, 69, 154, col).MemLine(21, 66, 21, 154, col).MemLine(69, 66, 69, 154, col);
            Bolts(p, new[] { 135.0, 175, 215 }, new[] { 90.0, 130 });
            p.DimH(75, 90, 196, "gap", "g", 145).DimH(90, 135, 196, "feb", "eb", 145).DimH(135, 175, 196, "fp", "p1", 145).DimH(175, 215, 196, "fp", "p1", 145)
             .DimH(215, 245, 196, "fe1", "e1", 145).DimV(262, 90, 130, "fg", "p2", 215).DimV(300, 75, 145, "fB", "b", 245)
             .DimH(3, 15, 30, "hr", "hr", 60);
            // side: tube, diaphragms round it at the outer faces of the beam flanges, no stiffeners
            var t = Sketch.Plain().Mem(15, 0, 50, 220, col).MemLine(22, 0, 22, 220, col, true).MemLine(58, 0, 58, 220, col, true)
                .Mem(75, 50, 255, 120, bm).MemLine(75, 58, 330, 58, bm).MemLine(75, 162, 330, 162, bm)
                .Rect(3, 40, 237, 10, Sketch.Plate, true).Rect(3, 170, 237, 10, Sketch.Plate, true)
                .Weld(15, 40, -5, -5).Weld(65, 40, 5, -5).Weld(15, 180, -5, 5).Weld(65, 180, 5, 5);
            foreach (var x in new[] { 135.0, 175, 215 }) t.BoltV(x, 40, 58, 3).BoltV(x, 180, 162, 3);
            OnEnd(t, 15, 65, 40, 10);
            t.DimV(255, 40, 50, "ft", "tf", 240).Tag(68, 36, 120, 18, "kfp", "kfp");
            var list = new List<(string, Sketch)> { ("Top", p), ("Side", t) };
            foreach (var (n, sk) in FinPlate(false, 1)) list.Add(("Web fin plate: " + n, sk));
            return list;
        }

        /// <summary>C1: external ring diaphragm round a round tube, running on as the flange plate bolted to the beam flange.</summary>
        static IList<(string name, Sketch sketch)> ExternalRing()
        {
            var col = MemberKind.ColumnRoundTube; var bm = MemberKind.BeamI;
            // plan on the top diaphragm: ring round the tube (octagonal at the back), tapering to the plate width b over the beam flange
            var p = Sketch.Plain().Mem(95, 75, 235, 70, bm)
                .Poly(new double[] { 32.5, 63, 52, 63, 245, 75, 245, 145, 52, 157, 32.5, 157, 5, 129.5, 5, 90.5 }, Sketch.Plate)
                .MemTube(52, 110, 33, 5, col);
            Bolts(p, new[] { 135.0, 175, 215 }, new[] { 90.0, 130 });
            p.DimH(85, 95, 196, "gap", "g", 145).DimH(95, 135, 196, "feb", "eb", 145).DimH(135, 175, 196, "fp", "p1", 145).DimH(175, 215, 196, "fp", "p1", 145)
             .DimH(215, 245, 196, "fe1", "e1", 145).DimV(262, 90, 130, "fg", "p2", 215).DimV(300, 75, 145, "fB", "b", 245)
             .DimH(5, 19, 30, "hr", "hr", 90).Note(40, 113, "d0");
            // side: tube, ring diaphragms round it at the outer faces of the beam flanges, no stiffeners
            var t = Sketch.Plain().Mem(15, 0, 50, 220, col).MemLine(22, 0, 22, 220, col, true).MemLine(58, 0, 58, 220, col, true)
                .Mem(75, 50, 255, 120, bm).MemLine(75, 58, 330, 58, bm).MemLine(75, 162, 330, 162, bm)
                .Rect(3, 40, 237, 10, Sketch.Plate, true).Rect(3, 170, 237, 10, Sketch.Plate, true)
                .Weld(15, 40, -5, -5).Weld(65, 40, 5, -5).Weld(15, 180, -5, 5).Weld(65, 180, 5, 5);
            foreach (var x in new[] { 135.0, 175, 215 }) t.BoltV(x, 40, 58, 3).BoltV(x, 180, 162, 3);
            OnEnd(t, 15, 65, 40, 10);
            t.DimV(255, 40, 50, "ft", "tf", 240).Tag(68, 36, 120, 18, "kfp", "kfp");
            var list = new List<(string, Sketch)> { ("Top", p), ("Side", t) };
            foreach (var (n, sk) in FinPlate(false, 0, true)) list.Add(("Web fin plate: " + n, sk));
            return list;
        }

        /// <summary>P4 / P4w / H4: double angle web cleats, front (on the angles) and top.</summary>
        public static IList<(string name, Sketch sketch)> AngleCleats(bool web, bool tube)
        {
            var col = tube ? MemberKind.ColumnSquareTube : MemberKind.ColumnI; var bm = MemberKind.BeamI;
            var f = Sketch.Plain().Mem(0, 0, 45, 220, col).MemLine(tube ? 38 : 25, 0, tube ? 38 : 25, 220, col, web || tube)
                .Mem(70, 40, 260, 140, bm).MemLine(70, 47, 330, 47, bm).MemLine(70, 173, 330, 173, bm)
                .Rect(45, 62, 75, 96, Sketch.Plate, true).Rect(45, 62, 8, 96, Sketch.Plate, true);
            f.Repeat("rows", 80, 140, 3, true, (s, y) =>
            {
                s.Dot(100, y, 5, Sketch.Bolt).Dot(100, y, 2, Sketch.Background);
                if (!tube) s.BoltH(53, 25, y, 3.5);
            }, (s, p, q) => s.DimV(178, p, q, "p1", "p1", 105), 68, 152, (s, p, q) => s.DimV(178, 62, p, "e1", "e1", 125).DimV(178, q, 158, "e1", "e1", 125));
            if (tube) f.Solid(45, 62, 2.5, 96, Sketch.Ink);
            f.DimV(178, 40, 62, "top", "c", 155)
             .DimH(45, 70, 28, "gap", "g", 40).DimH(45, 100, 202, "wb", "w1", 145).Tag(110, 150, 150, 196, "angle", "L");
            // top: the two angles hug the beam web, legs on the column face
            var t = Sketch.Plain();
            if (tube) t.Mem(38, 10, 7, 200, col).Mem(12, 10, 7, 200, col);
            else if (web) t.Mem(25, 10, 20, 200, col);
            else t.Mem(25, 10, 20, 200, col).Mem(0, 105, 25, 10, col);
            t.Mem(70, 50, 260, 116, bm).Mem(70, 104, 260, 8, bm)
                .Rect(45, 96, 75, 8, Sketch.Plate, true).Rect(45, 29, 8, 75, Sketch.Plate, true)
                .Rect(45, 112, 75, 8, Sketch.Plate, true).Rect(45, 112, 8, 75, Sketch.Plate, true)
                .BoltV(100, 96, 120, 3);
            if (tube) t.Weld(45, 29, 6, -6).Weld(45, 187, 6, 6).Tag(48, 190, 90, 205, "kf", "kf");
            else t.BoltH(53, 25, 62, 3).BoltH(53, 25, 150, 3).DimV(150, 112, 150, "wc", "w2", 60);
            t.DimH(45, 70, 18, "gap", "g", 29).DimH(45, 100, 196, "wb", "w1", 120);
            return new List<(string, Sketch)> { ("Front", f), ("Top", t) };
        }

        /// <summary>P5 / P5w / H5: seat angle under the beam, top angle on the top flange, optional stiffener: side and from the beam end.</summary>
        public static IList<(string name, Sketch sketch)> SeatAngles(bool web, bool tube)
        {
            var col = tube ? MemberKind.ColumnSquareTube : MemberKind.ColumnI; var bm = MemberKind.BeamI;
            double ci = tube ? 33 : 20;   // inner face of the column wall / flange
            var t = Sketch.Plain().Mem(0, 0, 40, 220, col).MemLine(ci, 0, ci, 220, col, web || tube)
                .Mem(60, 40, 270, 100, bm).MemLine(60, 47, 330, 47, bm).MemLine(60, 133, 330, 133, bm)
                .Rect(40, 140, 9, 72, Sketch.Plate, true).Rect(49, 140, 61, 9, Sketch.Plate, true)      // seat angle
                .Tri(49, 149, 49, 205, 104, 149, Sketch.Plate)                                       // stiffener (option)
                .Rect(40, 2, 7, 38, Sketch.Plate, true).Rect(47, 33, 53, 7, Sketch.Plate, true)         // top angle
                .BoltV(90, 133, 149, 3.5).BoltV(80, 47, 33, 3);
            if (tube) t.Solid(40, 140, 2.5, 72, Sketch.Ink).Solid(40, 2, 2.5, 38, Sketch.Ink).Tag(42, 8, 90, 14, "kf", "kf");
            else t.BoltH(49, ci, 185, 3.5).BoltH(47, ci, 15, 3).DimV(250, 140, 185, "wsv", "w2", 55).DimV(250, 15, 40, "wtv", "w4", 55);
            t.DimH(40, 60, 90, "gap", "g").DimH(40, 90, 214, "ws", "w1", 160).DimH(40, 80, 62, "wt", "w3")
             .Tag(44, 200, 120, 205, "seat", "L1").Tag(70, 36, 160, 22, "topAngle", "L2").Tag(70, 170, 170, 182, "tst", "tst");
            if (!tube) t.Tag(52, 152, 170, 160, "kf", "kf");
            // from the beam end: the legs on the column face, bolts into the flanges and into the column
            var e = BeamSection(Sketch.Plain(), 165, 40, 140, 140)
                .Rect(95, 140, 140, 9, Sketch.Plate, true).Rect(95, 149, 140, 61, Sketch.Plate, true).Rect(161, 149, 8, 30, Sketch.Plate, true)
                .Rect(95, 33, 140, 7, Sketch.Plate, true).Rect(95, 2, 140, 31, Sketch.Plate, true);
            foreach (var x in new[] { 130.0, 200 }) e.BoltV(x, 133, 149, 3.5).BoltV(x, 47, 33, 3);
            if (!tube) foreach (var x in new[] { 125.0, 205 }) e.Dot(x, 185, 4.5, Sketch.Bolt).Dot(x, 185, 1.8, Sketch.Background).Dot(x, 15, 4, Sketch.Bolt).Dot(x, 15, 1.6, Sketch.Background);
            e.DimH(130, 200, 118, "g", "p2", 133).DimH(95, 235, 218, "Ls", "b", 210);
            if (!tube) e.DimH(125, 205, 200, "gc", "p2c", 185);
            return new List<(string, Sketch)> { ("Side", t), ("From the beam end", e) };
        }
    }
}
