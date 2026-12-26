using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Ook.Steel.Core;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Sketch = Ook.Steel.Core.UI.Sketch;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Geometry context of a beam framing into a column. Shared by every beam-to-column type.</summary>
    public class BeamColumnCtx
    {
        public Element Column, Beam;
        public Section Col, Bm;     // Col is null for a round (CHS) column
        public int End;             // beam end at the column (0 or 1)
        public XYZ EndPt, O;        // beam end point; O = unit vector along the beam axis toward the column (may slope)
        public XYZ Up;              // column axis, pointing up
        public XYZ Oh;              // O projected on the plane perpendicular to the column (horizontal for a vertical column)
        public XYZ N, F;            // outward normal of the column face the beam frames into (tangent plane for a round column) and a point on it
        public XYZ Pc;              // beam location line where it meets the column face plane
        public XYZ V, Right;        // beam "up" (perpendicular to the beam axis, in the web plane) and right (looking toward the column, horizontal)
        public double SlopeDeg;     // beam slope in the vertical plane, degrees (0 = horizontal)
        public double SkewDeg;      // beam angle in plan to the face normal, degrees (0 = square to the face)
        public bool ToFlange;       // true: flange face (always true for a round column)
        public bool Round;          // round hollow column
        public bool Box;            // square/rectangular hollow column (SHS/RHS): every side is a "flange" face (ToFlange = true)
        public double ColDepthN;    // box: outer size of the tube across the face (along N), mm; round: outer diameter
        public double ColFaceB;     // box: outer width of the tube face the beam frames into (b0), mm; round: outer diameter
        public double ColFy, ColFu; // column steel from its material, MPa (0 = unknown: checks needing it are skipped)
        public string ColMaterial;
        public double ColRadius;    // round column: outer radius (mm)
        public XYZ ColAxisPt;       // point on the column axis (round) or the section origin
        public double ColFaceTf;    // thickness of the column plate/wall the connection is welded to (mm)
        public XYZ ColA;            // direction in the face plane, perpendicular to the column axis (W for a flange, D for the web)
        public double ColAMin, ColAMax, BeamLineOnColA; // usable flat zone of the face along ColA and the beam line position (mm)
        public double ColFlangeInLo, ColFlangeInHi;     // web connection: inner faces of the column flanges along ColA (mm)
        public double ColOutstand;  // web connection: flange tips measured from the web face (mm)
        public double ColR;         // column root radius (mm)
        public double ColWallT;     // the part a weld stands on: ColFaceTf, or one web of a double web (mm)
        public double ColSideT;     // box: thickness of the two walls beside the face (mm)
        public bool Over;           // the beam lies on the column top (caps T1–T5)
        public bool OnSeam;         // box of two channels: the face with the seam
        // beam section in mm, relative to beam location line, along V
        public double hb, tw, tfTop, tfBot, r, yTop, yBot;
        // ---- channel beam (single UPN / UPE / ДСТУ channel, pinned subtypes P1, P2, P7, P3 only) ----
        public bool Channel;
        public double Open;         // channel: side of the flanges along Right (+1 or -1); the flat back of the web is on the other side
        public double RootR, Taper; // channel: root radius (mm), slope of the inner flange faces (0.08 = 8 %)
        public double FlTaper;      // I-beam with tapered flanges: slope of their inner faces (0: parallel); tfTop and tfBot are the thicknesses between web and tip
        public double PlumbK = 1;   // vertical depths of a plumb cut are this much larger (1/cos θ)
        /// <summary>Position along Right (mm from the beam line) w mm from the flat back of a channel toward its flange tips.</summary>
        public double FromBack(double w) => Open * (w - U.Mm(Bm.Outer(-Right * Open)));
        /// <summary>Flange thickness (mm) at position r along Right: tapered flanges are thicker at the web.</summary>
        public double TfAt(bool top, double r) => PlumbK * U.Mm(Bm.FlangeTAt(top ? Bm.D : -Bm.D, U.Ft(r) * Math.Sign(Right.DotProduct(Bm.W))));
        public double WebPos(XYZ n) => U.Mm(n.DotProduct(Bm.W) > 0 ? Bm.Web2 : -Bm.Web1);
        public Dictionary<int, (double e, double m, double h)> BoltDims = new Dictionary<int, (double, double, double)>();
        public List<int> BoltSizes = new List<int>();
        public bool Square => SlopeDeg < 0.5 && SkewDeg < 0.5 && !Round;
        public bool PlumbCut;       // view of a sloped beam cut parallel to the column face (see Plumb)
        /// <summary>Set when this beam is one of several at one level of a tube column (TubeMulti, S1m–C3m): the beam's own
        /// subtype builds only its own parts; the diaphragms shared by all beams are made by TubeMulti.</summary>
        public TubeNode Node;
        /// <summary>TubeMulti, beams of different depth: the bottom of this beam is lifted this much (mm) above the shared bottom
        /// diaphragm; a haunch under the beam (or stub) reaches down to it. 0: none.</summary>
        public double Haunch;
        /// <summary>One-sided rigid tube subtypes: other beams framing into the tube at the same level (found in Analyze).</summary>
        public List<ElementId> SameLevel = new List<ElementId>();
        /// <summary>What the other connections at this column have between its flanges (Between.cs); null: nothing known.</summary>
        public Near Near;
        /// <summary>D1: depth of the deeper of the two beams (mm); the shallower one takes fewer middle bolt rows. 0: one beam.</summary>
        public double DeepH;

        /// <summary>For a sloped beam whose end is cut parallel to the column face: the beam as seen in that vertical cut plane.
        /// Depths are vertical (h/cos θ etc.), V = column axis, O = -N, Pc = beam axis height at the plane atMm from the face.
        /// Code written for a horizontal beam then works unchanged for parts that sit on the cut face (end plates).</summary>
        /// <summary>Copy with another bottom (compression) flange level, e.g. a haunch flange for column web checks.</summary>
        public BeamColumnCtx WithBottom(double yBotMm, double tfBotMm)
        {
            var c = (BeamColumnCtx)MemberwiseClone();
            c.yBot = yBotMm; c.tfBot = tfBotMm; c.hb = yTop - yBotMm;
            return c;
        }

        /// <summary>Copy with the column face plane moved mm out along the beam (R6: the stub end plate takes the place of the column face).</summary>
        public BeamColumnCtx Shifted(double mm)
        {
            var c = (BeamColumnCtx)MemberwiseClone();
            c.Pc = Pc - O * U.Ft(mm / Math.Max(0.1, -O.DotProduct(N)));
            return c;
        }

        /// <summary>Copy whose "column face" stands square to the beam mm along it from Pc (R6 on a sloped beam: the stub end plate).</summary>
        public BeamColumnCtx EndOn(double mm)
        {
            var c = (BeamColumnCtx)MemberwiseClone();
            c.Pc = Pc - O * U.Ft(mm); c.N = -O; c.Oh = O; c.F = c.Pc;
            return c;
        }

        /// <summary>Copy with another section (R6: the welded stub, no root radius).</summary>
        public BeamColumnCtx WithSection(double tf, double tw, double r = 0)
        {
            var c = (BeamColumnCtx)MemberwiseClone();
            c.tfTop = tf; c.tfBot = tf; c.tw = tw; c.r = r; c.FlTaper = 0;
            return c;
        }

        public BeamColumnCtx Plumb(double atMm)
        {
            if (SlopeDeg < 0.5) return this;
            double k = 1 / Math.Cos(SlopeDeg * Math.PI / 180);
            var c = (BeamColumnCtx)MemberwiseClone();
            var pa = Pc - O * U.Ft(atMm / -O.DotProduct(N));
            c.Pc = Pc + Up * (pa - Pc).DotProduct(Up);
            c.O = -N; c.Oh = -N; c.V = Up;
            c.hb = hb * k; c.tfTop = tfTop * k; c.tfBot = tfBot * k; c.r = r * k; c.yTop = yTop * k; c.yBot = yBot * k;
            c.PlumbCut = true; c.PlumbK = k;
            return c;
        }
    }

    public static class BeamColumnAnalysis
    {
        /// <param name="channel">The subtype can take a channel beam; the others refuse it (reason on the greyed card).</param>
        public static BeamColumnCtx Analyze(Document doc, IList<Element> members, bool channel = false)
        {
            var c = ReadMembers(members[0], members[1], channel, out var line);
            double Dist(XYZ p) { var d = p - c.ColAxisPt; return (d - c.Up * d.DotProduct(c.Up)).GetLength(); }
            var e0 = line.GetEndPoint(0); var e1 = line.GetEndPoint(1);
            c.End = Dist(e0) <= Dist(e1) ? 0 : 1;
            c.EndPt = c.End == 0 ? e0 : e1;
            c.O = (c.EndPt - (c.End == 0 ? e1 : e0)).Normalize();
            ReadFace(c, c.EndPt);
            double on = c.O.DotProduct(c.N);
            if (on > -0.2) throw new OokException("The beam does not point at the column face.");
            c.Pc = c.EndPt + c.O * ((c.F - c.EndPt).DotProduct(c.N) / on);
            RunsBeside(c);
            // a beam lengthened by hand (Start / End Extension) reaches farther than its location line
            if ((c.Pc - c.EndPt).DotProduct(c.O) - Pairs.Extension(c.Beam, c.End) > U.Ft(Pairs.ReachMm))
                throw new FixableException($"The beam end is more than {U.F(Pairs.ReachMm)} mm away from the column face.");
            c.BeamLineOnColA = U.Mm((c.Pc - c.ColAxisPt).DotProduct(c.ColA));
            ReadBeam(doc, c);
            // a beam that lies on the column (caps T1–T5) is not a beam framing into its side
            double k = Math.Cos(c.SlopeDeg * Math.PI / 180), beamBot = U.Mm((c.Pc - c.ColAxisPt).DotProduct(c.Up)) + c.yBot / k;
            // a beam that falls away from the column lies on it with its underside over the axis
            beamBot += Math.Max(0, U.Mm((c.ColAxisPt - c.Pc).DotProduct(c.Oh)) * c.O.DotProduct(c.Up) / Math.Max(0.1, c.O.DotProduct(c.Oh)));
            if (ColumnTop.Height(c, c.Up, c.ColAxisPt) < beamBot + 1) throw new OokException("The beam lies on the column top: use the column cap subtypes (T).");
            return c;
        }

        /// <summary>The middle of the beam misses the column face altogether: the beam runs past the column.</summary>
        static void RunsBeside(BeamColumnCtx c)
        {
            if (c.Round) return;   // FaceOf has looked at the distance from the axis
            var right = c.O.CrossProduct(c.Bm.D).Normalize(); double across = right.DotProduct(c.ColA);
            double mid = U.Mm((c.Pc - c.ColAxisPt).DotProduct(c.ColA)) + (Math.Abs(across) < 0.2 ? 0 : U.Mm(c.Bm.Outer(right) - c.Bm.Outer(-right)) / 2 / across);
            var edges = c.Box ? (c.ColAMin - U.Mm(c.Col.CornerR), c.ColAMax + U.Mm(c.Col.CornerR)) : c.ToFlange ? (c.ColAMin, c.ColAMax) : (c.ColFlangeInLo, c.ColFlangeInHi);
            if (mid < edges.Item1 || mid > edges.Item2) throw new NotReadyException("The beam runs beside the column.");
        }

        /// <summary>Column and beam sections and the column axis: the part of the analysis shared by beams framing into the
        /// side of a column and beams lying on its top (CapAnalysis).</summary>
        internal static BeamColumnCtx ReadMembers(Element col, Element beam, bool channel, out Line line)
        {
            line = null;
            if (!(beam.Location is LocationCurve lc) || !(lc.Curve is Line ln)) throw new NotReadyException("The beam must be straight.");
            line = ln;
            var c = new BeamColumnCtx { Column = col, Beam = beam };
            c.Bm = Section.Read(beam);
            if (c.Bm.Pair != null && (c.Bm.Pair.Box || c.Bm.Pair.Parts)) throw new NotReadyException("Beams of two channels are not supported (I, H and single channel beams only).");
            if (c.Bm.Box) throw new NotReadyException("Tube beams are not supported (I or H beams only).");
            if (c.Bm.Channel && !channel) throw new OokException("Channel beam: only P1, P2, P3 and P7 (fin plate, end plates, seat) are available.");
            if (!Pairs.IsColumn(col)) throw new OokException($"Beam as a column: it must be vertical (within {U.F(Pairs.VerticalDeg)}°).");
            var axis = Section.AxisOf(col, out var colOrigin, out _);
            c.Up = axis.Z < 0 ? -axis : axis;
            Aligned(col); Aligned(beam);
            var cyl = GeoUtil.Cylinders(col, c.Up);
            if (cyl.Count == 0 || GeoUtil.FlatSides(col, c.Up))
                try { c.Col = Section.Read(col); c.ColAxisPt = c.Col.Origin; } catch (OokException ex) when (!(ex is NotReadyException)) { throw new OokException("Column: " + ex.Message); }
            else
            {
                c.Round = true;
                c.ColRadius = U.Mm(cyl[0].r);
                var inner = cyl.Where(x => x.r < cyl[0].r - U.Ft(0.5)).Select(x => x.r).DefaultIfEmpty(0).Max();
                c.ColFaceTf = inner > 0 ? U.Mm(cyl[0].r - inner) : c.ColRadius;
                c.ColAxisPt = cyl[0].origin;
                c.ColDepthN = c.ColFaceB = 2 * c.ColRadius;
                (c.ColFy, c.ColFu, c.ColMaterial) = SteelGrade.Of(col);
                Measure.Note(c.Column, "material", () => $"Column material '{c.ColMaterial}': fy={U.F(c.ColFy)} fu={U.F(c.ColFu)}");
            }
            if (c.Col != null && c.Col.Channel) throw new NotReadyException("Single channel columns are not supported. Two channels as one column: model them as one family.");
            Measure.Note(beam, "pair " + Ids.Value(col.Id), () => $"Column {Ids.Value(col.Id)}: {(c.Round ? $"round D={U.F(2 * c.ColRadius)} t={U.F(c.ColFaceTf)}" : c.Col.Box ? $"tube {U.F(U.Mm(c.Col.H))}x{U.F(U.Mm(c.Col.B))}x{U.F(U.Mm(c.Col.WallT))} r={U.F(U.Mm(c.Col.CornerR))}" : c.Col.ToString())}; Beam {Ids.Value(beam.Id)}: {c.Bm}");

            return c;
        }

        /// <summary>yz Justification "Independent" with other values at the start than at the end: the member runs askew to its location line, by
        /// which its section is read. Any justification or offset that is the same at both ends is fine: sizes are measured on the geometry.</summary>
        static void Aligned(Element e)
        {
            if (e.get_Parameter(BuiltInParameter.YZ_JUSTIFICATION)?.AsInteger() != 1) return;
            foreach (var (a, b) in new[] { (BuiltInParameter.START_Y_JUSTIFICATION, BuiltInParameter.END_Y_JUSTIFICATION), (BuiltInParameter.START_Z_JUSTIFICATION, BuiltInParameter.END_Z_JUSTIFICATION) })
                if (e.get_Parameter(a) is Parameter p && e.get_Parameter(b) is Parameter q && p.AsInteger() != q.AsInteger()) throw Askew(e);
            foreach (var (a, b) in new[] { (BuiltInParameter.START_Y_OFFSET_VALUE, BuiltInParameter.END_Y_OFFSET_VALUE), (BuiltInParameter.START_Z_OFFSET_VALUE, BuiltInParameter.END_Z_OFFSET_VALUE) })
                if (e.get_Parameter(a) is Parameter p && e.get_Parameter(b) is Parameter q && Math.Abs(p.AsDouble() - q.AsDouble()) > U.Ft(0.5)) throw Askew(e);
        }
        static OokException Askew(Element e) => new FixableException($"yz Justification is Independent with different values at its ends. Set it to Uniform, or make both ends equal. ID {Ids.Value(e.Id)}");

        /// <summary>Beam slope and the column face the direction c.O points at, with its flat zone. at: a point of the beam line.</summary>
        internal static void ReadFace(BeamColumnCtx c, XYZ at)
        {
            double sinSlope = c.O.DotProduct(c.Up);
            c.SlopeDeg = Math.Asin(Math.Min(1, Math.Abs(sinSlope))) * 180 / Math.PI;
            if (c.SlopeDeg > 45.01) throw new FixableException($"Beam slope {U.F(c.SlopeDeg)}° is more than 45°.", "slope", 45);
            c.Oh = (c.O - c.Up * sinSlope).Normalize();

            c.ColR = c.Round ? 0 : U.Mm(c.Col.R);
            c.ColWallT = 0; c.OnSeam = false;
            try { FaceOf(c, at); } finally { if (c.ColWallT <= 0) c.ColWallT = c.ColFaceTf; }
        }

        static void FaceOf(BeamColumnCtx c, XYZ at)
        {
            if (c.Round)
            {
                // tangent plane where the beam axis (in plan) points at the column
                var toAxis = c.ColAxisPt - at; toAxis -= c.Up * toAxis.DotProduct(c.Up);
                double off = toAxis.CrossProduct(c.Oh).DotProduct(c.Up); // beam line offset from the column centre (signed)
                if (Math.Abs(off) > U.Ft(c.ColRadius * 0.5)) throw new NotReadyException("The beam line passes too far from the round column centre.");
                c.N = -c.Oh;
                c.ColA = c.Up.CrossProduct(c.N).Normalize();
                var axisAtBeam = c.ColAxisPt + c.Up * (at - c.ColAxisPt).DotProduct(c.Up);
                c.F = axisAtBeam + c.N * U.Ft(c.ColRadius);
                c.ToFlange = true; c.SkewDeg = 0;
                c.ColAMin = -0.5 * c.ColRadius; c.ColAMax = 0.5 * c.ColRadius; // plates within ±30° of the tangent point
            }
            else
            {
                if (Math.Abs(c.Col.Axis.DotProduct(c.Up)) < Math.Cos(Math.PI / 180)) throw new OokException("Column axis not recognised.");
                var cands = new[] { c.Col.D, -c.Col.D, c.Col.W, -c.Col.W };
                var nF = cands.OrderByDescending(x => x.DotProduct(-c.Oh)).First();
                c.N = nF;
                c.SkewDeg = Math.Acos(Math.Max(-1, Math.Min(1, nF.DotProduct(-c.Oh)))) * 180 / Math.PI;
                c.ToFlange = GeoUtil.Parallel(nF, c.Col.D, 0.99);
                if (c.Col.Box)
                {
                    // tube wall face: flat zone between the outer corner radii
                    c.Box = true; c.ToFlange = true;
                    bool alongD = GeoUtil.Parallel(nF, c.Col.D, 0.99);
                    XYZ a = alongD ? c.Col.D : c.Col.W, w = alongD ? c.Col.W : c.Col.D;
                    double lo = alongD ? c.Col.DMin : c.Col.WMin, hi = alongD ? c.Col.DMax : c.Col.WMax;
                    double wlo = alongD ? c.Col.WMin : c.Col.DMin, whi = alongD ? c.Col.WMax : c.Col.DMax;
                    c.F = c.Col.Origin + a * (nF.DotProduct(a) > 0 ? hi : lo);
                    c.ColDepthN = U.Mm(hi - lo); c.ColFaceB = U.Mm(whi - wlo);
                    (c.ColFy, c.ColFu, c.ColMaterial) = SteelGrade.Of(c.Column);
                    Measure.Note(c.Column, "material", () => $"Column material '{c.ColMaterial}': fy={U.F(c.ColFy)} fu={U.F(c.ColFu)}");
                    c.ColFaceTf = U.Mm(alongD ? c.Col.WallD : c.Col.WallW); c.ColSideT = U.Mm(alongD ? c.Col.WallW : c.Col.WallD);
                    c.OnSeam = alongD && c.Col.Pair != null;
                    c.ColA = w;
                    c.ColAMin = U.Mm(wlo + c.Col.CornerR); c.ColAMax = U.Mm(whi - c.Col.CornerR);
                }
                else if (c.ToFlange)
                {
                    double pos = nF.DotProduct(c.Col.D) > 0 ? c.Col.DMax : c.Col.DMin;
                    c.F = c.Col.Origin + c.Col.D * pos;
                    c.ColFaceTf = U.Mm(c.Col.FlangeT(nF.DotProduct(c.Col.D) > 0 ? c.Col.D : -c.Col.D));
                    c.ColA = c.Col.W;
                    c.ColAMin = U.Mm(c.Col.WMin); c.ColAMax = U.Mm(c.Col.WMax);
                }
                else
                {
                    bool plus = nF.DotProduct(c.Col.W) > 0;
                    c.F = c.Col.Origin + c.Col.W * (plus ? c.Col.Web2 : c.Col.Web1);
                    c.ColFaceTf = U.Mm(c.Col.Tw); c.ColWallT = U.Mm(c.Col.WebOne);
                    c.ColA = c.Col.D;
                    c.ColFlangeInLo = U.Mm(c.Col.DMin + c.Col.TfMin); c.ColFlangeInHi = U.Mm(c.Col.DMax - c.Col.TfMax);
                    c.ColAMin = c.ColFlangeInLo + c.ColR; c.ColAMax = c.ColFlangeInHi - c.ColR;
                    c.ColOutstand = U.Mm(plus ? c.Col.WMax - c.Col.Web2 : c.Col.Web1 - c.Col.WMin);
                }
            }
        }

        /// <summary>Beam directions and section sizes relative to its location line, and the bolt sizes available.</summary>
        internal static void ReadBeam(Document doc, BeamColumnCtx c)
        {
            c.V = c.Bm.D; // perpendicular to the beam, points up
            c.Right = c.O.CrossProduct(c.V).Normalize();
            if (Math.Abs(c.Right.DotProduct(c.Up)) > Math.Sin(Math.PI / 180) && Math.Abs(c.Right.Z) < Math.Sin(Math.PI / 180) && c.Up.Z < Math.Cos(Math.PI / 180))
                throw new NotReadyException("The column leans sideways to the beam: not supported yet, only a lean along the beam.");
            if (Math.Abs(c.Right.DotProduct(c.Up)) > Math.Sin(Math.PI / 180))
                throw new OokException("The beam is rotated about its own axis (web not vertical): not supported.");
            c.hb = U.Mm(c.Bm.H); c.tw = U.Mm(c.Bm.Tw); c.r = U.Mm(c.Bm.R);
            c.yTop = U.Mm(c.Bm.Outer(c.V)); c.yBot = -U.Mm(c.Bm.Outer(-c.V));
            c.tfTop = U.Mm(c.Bm.FlangeT(c.V)); c.tfBot = U.Mm(c.Bm.FlangeT(-c.V));
            c.FlTaper = c.Bm.Pair != null && c.Bm.Pair.Taper > 0.005 ? c.Bm.Pair.Taper : 0;
            if (c.Bm.Channel)
            {
                c.Channel = true; c.RootR = U.Mm(c.Bm.RootR); c.Taper = c.Bm.Taper;
                c.Open = (c.Bm.BackAtMax ? -1 : 1) * Math.Sign(c.Right.DotProduct(c.Bm.W));
            }
            if (!c.Square) Measure.Note(c.Beam, "slope " + Ids.Value(c.Column.Id), () => $"Slope {U.F(c.SlopeDeg)}°, skew {U.F(c.SkewDeg)}°{(c.Round ? ", round column" : "")}");

            var bf = Measure.Of(c.Beam, "bolt family", () => FamilyService.Find(doc, FamilyService.HoleBolts));
            c.BoltSizes = FamilyService.BoltSizes(doc);
            // a copy each time: a context must not share its table with another one
            c.BoltDims = new Dictionary<int, (double e, double m, double h)>(Measure.Of(c.Beam, "bolt sizes", () => { ReadBolts(c.BoltDims, bf); return c.BoltDims; }));
        }

        static void ReadBolts(Dictionary<int, (double e, double m, double h)> dims, Family bf)
        {
            if (bf != null)
                foreach (var s in FamilyService.Symbols(bf).Where(x => !BlindBolt.Is(x)))
                {
                    var d = FamilyService.TypeLength(s, "d"); if (!d.HasValue) continue;
                    int dm = (int)Math.Round(U.Mm(d.Value));
                    dims[dm] = (U.Mm(FamilyService.TypeLength(s, "e") ?? U.Ft(1.8 * dm)), U.Mm(FamilyService.TypeLength(s, "m") ?? U.Ft(0.8 * dm)), U.Mm(FamilyService.TypeLength(s, "h") ?? U.Ft(0.2 * dm)));
                }
            foreach (var kv in FamilyService.Iso)
                if (!dims.ContainsKey(kv.Key)) dims[kv.Key] = (kv.Value.e, kv.Value.m, kv.Value.h);
        }

        /// <summary>Applicability filter shared by every beam-to-column type: face (flange/web), slope, skew and round columns.
        /// The message is shown on the greyed subtype button.</summary>
        public static void Require(BeamColumnCtx c, bool web, double maxSlopeDeg, double maxSkewDeg, bool roundOk, string flangeTitle, string webTitle, bool tube = false)
        {
            if (c.Round && !roundOk) throw new OokException("Round columns are not supported by this connection.");
            if (c.Box && !tube) throw new OokException("Square tube column: use the subtypes for square tubes (H).");
            if (tube && !c.Box) throw new OokException("This connection is for a square or rectangular tube column.");
            if (web && c.ToFlange) throw new OokException(c.Round ? "Round column: no web." : $"The beam frames into the column flange: use '{flangeTitle}'.");
            if (!web && !c.ToFlange) throw new OokException(webTitle == null ? "The beam frames into the column web: this connection is for a column flange."
                : $"The beam frames into the column web: use '{webTitle}'.");
            if (c.SlopeDeg > maxSlopeDeg + 0.01) throw new FixableException(maxSlopeDeg < 0.6 ? $"Sloped beam ({U.F(c.SlopeDeg)}°): only horizontal beams." : $"Beam slope {U.F(c.SlopeDeg)}° > {U.F(maxSlopeDeg)}°.", "slope", maxSlopeDeg);
            if (c.SkewDeg > maxSkewDeg + 0.01) throw new FixableException(maxSkewDeg < 0.6 ? $"Beam at {U.F(c.SkewDeg)}° in plan: only beams square to the column face." : $"Beam angle in plan {U.F(c.SkewDeg)}° > {U.F(maxSkewDeg)}°.", "skew", maxSkewDeg);
        }

        /// <summary>Applicability of the rigid joints to a round tube column (C1–C3): round column only.</summary>
        public static void RequireRound(BeamColumnCtx c, string title, double maxSlopeDeg = 0.5)
        {
            if (!c.Round) throw new OokException("This connection is for a round tube column.");
            Require(c, false, maxSlopeDeg, 0.5, true, title, null);
        }

        /// <summary>Distance along the beam axis from the face plane crossing (Pc) back to the trimmed beam end, so that the nearest
        /// corner of the (square-cut) beam end is gapMm from the column face, measured along the beam in plan.</summary>
        public static double EndSetback(BeamColumnCtx c, double gapMm)
        {
            var U_ = -c.Oh;
            double un = U_.DotProduct(c.N), on = -c.O.DotProduct(c.N);
            double minO = double.MaxValue;
            foreach (var y in new[] { c.yTop, c.yBot })
                foreach (var z in new[] { U.Mm(c.Bm.Outer(c.Right)), -U.Mm(c.Bm.Outer(-c.Right)) })
                    minO = Math.Min(minO, (c.V * y + c.Right * z).DotProduct(c.N));
            return (gapMm * un - minO) / on;
        }

        /// <summary>Beam axis point at the trimmed end for a gap.</summary>
        public static XYZ BeamEnd(BeamColumnCtx c, double gapMm) => c.Pc - c.O * U.Ft(EndSetback(c, gapMm));

        static Parameter ExtParam(FamilyInstance fi, int end) =>
            fi.get_Parameter(end == 0 ? BuiltInParameter.START_EXTENSION : BuiltInParameter.END_EXTENSION);

        /// <summary>Shortens the beam so its end is 'gap' from the column face. The beam keeps its axis and slope:
        /// we use the end extension parameter, or (if Revit keeps it read-only) move the end of the location line along the axis.</summary>
        public static void TrimBeam(Document doc, BeamColumnCtx c, double gapMm, ConnectionRecord rec)
        {
            var ext = (c.Pc - c.EndPt).DotProduct(c.O) - U.Ft(EndSetback(c, gapMm));
            double longer = U.Mm(ext - Pairs.Extension(c.Beam, c.End));
            if (gapMm >= 0 && longer > 5) // a beam drawn short of the column (sloped beams run into the column first: not reported)
                Flow.Warnings.Add($"Beam {Ids.Value(c.Beam.Id)} lengthened along its axis to reach the column: {U.F(longer)} mm");
            MoveBeamEnd(doc, c, ext, rec);
        }

        /// <summary>Puts the beam end c.End at the distance ext (feet, along c.O) from the end of its location line. The original
        /// state is stored once (RestoreBeam).</summary>
        internal static void MoveBeamEnd(Document doc, BeamColumnCtx c, double ext, ConnectionRecord rec)
        {
            var fi = (FamilyInstance)c.Beam;
            var p = ExtParam(fi, c.End);
            if (!rec.State.ContainsKey("end"))
            {
                rec.State["end"] = c.End.ToString();
                rec.State.Set("join", StructuralFramingUtils.IsJoinAllowedAtEnd(fi, c.End));
                if (p != null) rec.State.Set("ext", p.AsDouble());
                var lc = (LocationCurve)fi.Location;
                var ep = lc.Curve.GetEndPoint(c.End);
                rec.State.Set("ex", ep.X); rec.State.Set("ey", ep.Y); rec.State.Set("ez", ep.Z);
            }
            TakeCopings(doc, c, fi, rec);   // also at a rebuild, when the state is kept from the first build
            if (StructuralFramingUtils.IsJoinAllowedAtEnd(fi, c.End)) { StructuralFramingUtils.DisallowJoinAtEnd(fi, c.End); doc.Regenerate(); }
            p = ExtParam(fi, c.End);
            if (p != null && !p.IsReadOnly)
            {
                p.Set(ext);
                rec.State["mode"] = "ext";
                Log.Write($"Beam trimmed by extension {U.F(U.Mm(ext))} mm");
            }
            else
            {
                if (p != null && Math.Abs(p.AsDouble()) > 1e-9) Log.Write("Extension parameter read-only and not zero: " + U.F(U.Mm(p.AsDouble())));
                var lc = (LocationCurve)fi.Location;
                var a = lc.Curve.GetEndPoint(0); var b = lc.Curve.GetEndPoint(1);
                var newEnd = c.EndPt + c.O * ext;
                lc.Curve = c.End == 0 ? Line.CreateBound(newEnd, b) : Line.CreateBound(a, newEnd);
                rec.State["mode"] = "curve";
                Log.Write($"Beam trimmed by moving the end of its axis {U.F(U.Mm(ext))} mm");
            }
            doc.Regenerate();
        }

        /// <summary>Sloped beam to a column face: the end is cut parallel to the face at cutbackMm. Beam to a flange or wall: coping by the
        /// column. Beam to a column web (coping would also cut it round the column flanges), a deep steep beam whose square end would
        /// come out behind the column, or a refused coping: cut by a plane (void family).</summary>
        public static void TrimBeamPlumb(Document doc, BeamColumnCtx c, double cutbackMm, ConnectionRecord rec)
        {
            double into = c.hb * Math.Tan(c.SlopeDeg * Math.PI / 180) + 20; // nearest corner of the square end inside the column
            double shortMm = U.Mm((c.Pc - c.EndPt).DotProduct(c.O)) - cutbackMm;
            if (shortMm > 5) Flow.Warnings.Add($"Beam {Ids.Value(c.Beam.Id)} lengthened along its axis to reach the column: {U.F(shortMm)} mm");
            TrimBeam(doc, c, -into, rec);
            double depth = c.Round ? 2 * c.ColRadius : c.Box ? c.ColDepthN : U.Mm(c.Col.DMax - c.Col.DMin);
            if (c.ToFlange && into < depth - 10)
                try { CopePlumb(doc, c, cutbackMm, rec); return; }
                catch (Exception ex)
                {
                    Log.Write("Coping of the sloped beam: " + ex.Message + " Cut by a plane instead.");
                    var fi = (FamilyInstance)c.Beam;
                    if (rec.State.B("coped") && fi.GetCopingIds().Contains(c.Column.Id)) fi.RemoveCoping((FamilyInstance)c.Column);
                    rec.State.Set("coped", false);
                    doc.Regenerate();
                }
            if (!Place.CutByPlane(doc, c.Beam, c.Pc + c.N * U.Ft(cutbackMm), -c.N, c.Up, false))
                throw new OokException("Revit could not cut the end of the sloped beam parallel to the column face.");
        }

        /// <summary>The beam, run into the column, is coped by it (as Tools > Coping) at the coping distance cutbackMm. The result is measured.</summary>
        static void CopePlumb(Document doc, BeamColumnCtx c, double cutbackMm, ConnectionRecord rec)
        {
            var fi = (FamilyInstance)c.Beam;
            var col = c.Column as FamilyInstance ?? throw new OokException("The column is not a family instance (coping not possible).");
            var cd = fi.get_Parameter(BuiltInParameter.STRUCTURAL_COPING_DISTANCE);
            if (cd == null || cd.IsReadOnly) throw new OokException("Beam coping distance parameter is not available.");
            if (!rec.State.ContainsKey("cope0")) rec.State.Set("cope0", cd.AsDouble());
            cd.Set(U.Ft(cutbackMm));
            if (!fi.GetCopingIds().Contains(col.Id)) { fi.AddCoping(col); rec.State.Set("coped", true); }
            doc.Regenerate();
            // measure: the beam end must be a plane parallel to the column face at cutbackMm
            var pts = new List<XYZ>();
            foreach (var so in GeoUtil.Solids(fi)) foreach (Edge e in so.Edges) pts.AddRange(e.Tessellate());
            if (pts.Count == 0) throw new OokException("Beam geometry not found.");
            double Dn(XYZ q) => U.Mm((q - c.F).DotProduct(c.N));
            double dmin = pts.Min(Dn);
            var endPts = pts.Where(q => Dn(q) < dmin + 0.5).ToList();
            double span = U.Mm(endPts.Max(q => q.DotProduct(c.Up)) - endPts.Min(q => q.DotProduct(c.Up)));
            double need = 0.95 * c.hb / Math.Cos(c.SlopeDeg * Math.PI / 180);
            Log.Write($"Beam coped by the column, distance {U.F(cutbackMm)}: end at {U.F(dmin)} from the face, vertical extent of the end {U.F(span)} (beam {U.F(need / 0.95)})");
            if (Math.Abs(dmin - cutbackMm) > 0.5 || span < need)
                throw new OokException($"Revit did not cut the beam end parallel to the column face (end at {U.F(dmin)} instead of {U.F(cutbackMm)}).");
        }

        /// <summary>Copings (Revit, Tools > Coping) of this beam by the column and by the other beams at it: the connection cuts the beam itself, and such a cut would
        /// hide a part of the beam from its cutters (a step stayed in the beam end, 2026-12-25). They are taken away and given back with the beam.
        /// Copings by members that only pass (purlins) and those at the other end stay.</summary>
        static void TakeCopings(Document doc, BeamColumnCtx c, FamilyInstance fi, ConnectionRecord rec)
        {
            var ids = new List<ElementId>(); double near = U.Ft(600);
            foreach (var id in fi.GetCopingIds().ToList())
            {
                if (!(doc.GetElement(id) is FamilyInstance by)) continue;
                bool here = id == c.Column.Id; if (here && rec.State.B("coped")) continue;   // our own (CopePlumb)
                if (!here && Pairs.IsBeam(by) && by.Location is LocationCurve lc && lc.Curve is Line l) here = new[] { 0, 1 }.Any(e => OnColumn(l.GetEndPoint(e)));
                if (!here) continue;
                try { fi.RemoveCoping(by); ids.Add(id); } catch (Exception ex) { Log.Write("Coping not removed: " + ex.Message); }
            }
            if (ids.Count == 0) return;
            rec.State["copes"] = string.Join(",", ids.Select(Ids.Value)); doc.Regenerate(); Log.Write($"Beam {Ids.Value(fi.Id)}: coping by {rec.State["copes"]} taken away");
            bool OnColumn(XYZ q) { var d = q - c.ColAxisPt; return (d - c.Up * d.DotProduct(c.Up)).GetLength() < near && q.DistanceTo(c.EndPt) < 2.5 * near; }
        }
        static void GiveCopings(Document doc, FamilyInstance fi, ConnectionRecord rec)
        {
            foreach (var w in rec.State.S("copes").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                try
                {
                    if (!long.TryParse(w, out var v) || !(doc.GetElement(Ids.Make(v)) is FamilyInstance by) || fi.GetCopingIds().Contains(by.Id)) continue;
                    var a = fi.get_BoundingBox(null); var b = by.get_BoundingBox(null); double pad = U.Ft(Pairs.ReachMm);   // a copied connection names the members of the first one
                    if (a == null || b == null || a.Min.X > b.Max.X + pad || b.Min.X > a.Max.X + pad || a.Min.Y > b.Max.Y + pad || b.Min.Y > a.Max.Y + pad || a.Min.Z > b.Max.Z + pad || b.Min.Z > a.Max.Z + pad) continue;
                    fi.AddCoping(by); Log.Write($"Beam {Ids.Value(fi.Id)}: coping by {w} given back");
                }
                catch (Exception ex) { Log.Write("Coping not given back: " + ex.Message); }
        }

        public static void RestoreBeam(Document doc, ConnectionRecord rec) { RestoreEnd(doc, rec); ColumnCopes.Give(doc, rec); }
        static void RestoreEnd(Document doc, ConnectionRecord rec)
        {
            ColumnTop.Release(doc, rec);
            if (!rec.State.ContainsKey("end") || rec.Members.Count < 2) return;
            if (!(doc.GetElement(rec.Members[1]) is FamilyInstance fi)) return;
            int end = rec.State.I("end");
            if (rec.State.B("coped") && doc.GetElement(rec.Members[0]) is FamilyInstance cutter && fi.GetCopingIds().Contains(cutter.Id)) fi.RemoveCoping(cutter);
            rec.State.Set("coped", false);
            if (rec.State.ContainsKey("cope0")) { var cd = fi.get_Parameter(BuiltInParameter.STRUCTURAL_COPING_DISTANCE); if (cd != null && !cd.IsReadOnly) cd.Set(rec.State.D("cope0")); }
            if (rec.State.S("mode") == "curve" && fi.Location is LocationCurve lc)
            {
                var orig = new XYZ(rec.State.D("ex"), rec.State.D("ey"), rec.State.D("ez"));
                var a = lc.Curve.GetEndPoint(0); var b = lc.Curve.GetEndPoint(1);
                lc.Curve = end == 0 ? Line.CreateBound(orig, b) : Line.CreateBound(a, orig);
            }
            else if (rec.State.ContainsKey("ext"))
            {
                var p = ExtParam(fi, end);
                if (p != null && !p.IsReadOnly) p.Set(rec.State.D("ext"));
            }
            if (rec.State.B("join") && !StructuralFramingUtils.IsJoinAllowedAtEnd(fi, end)) StructuralFramingUtils.AllowJoinAtEnd(fi, end);
            doc.Regenerate();
            GiveCopings(doc, fi, rec);
        }

        public static int BoltD(ParamSet p) => int.TryParse(p.S("bolt", "M16").TrimStart('M', 'М'), out var d) ? d : 16;
        public static double Pitch(int d) => Detailing.ThreadPitch(d);
        public static (double e, double m, double h) Dims(BeamColumnCtx c, int d) => c.BoltDims.TryGetValue(d, out var bd) ? bd : (1.8 * d, 0.8 * d, 0.2 * d);
        public static List<string> SizeOptions(BeamColumnCtx c) => (c.BoltSizes.Count > 0 ? c.BoltSizes : new List<int> { 12, 16, 20, 24 }).Select(x => "M" + x).ToList();
        /// <summary>Beam web centre measured from the beam location line along c.Right (mm).</summary>
        // ---- round (CHS) columns: positions on the tube ----
        /// <summary>Round column: how far the tube surface lies behind the tangent face plane at ColA position a (mm).</summary>
        public static double TubeDepth(BeamColumnCtx c, double a)
        {
            if (!c.Round) return 0;
            double R = c.ColRadius; return R - Math.Sqrt(Math.Max(0, R * R - a * a));
        }
        /// <summary>Round column: deepest point of the tube behind the face plane across a strip r1..r2 (along Right, from the beam line).</summary>
        public static double TubeDepthAcross(BeamColumnCtx c, double r1, double r2)
        {
            if (!c.Round) return 0;
            double s = c.Right.DotProduct(c.ColA), a1 = c.BeamLineOnColA + s * r1, a2 = c.BeamLineOnColA + s * r2;
            return Math.Max(TubeDepth(c, a1), TubeDepth(c, a2));
        }
        /// <summary>Round column: a strip r1..r2 (along Right) stays on the tube within ±maxDeg of the tangent point.</summary>
        public static void OnTube(List<Check> L, BeamColumnCtx c, string what, double r1, double r2, double maxDeg = 50)
        {
            double s = c.Right.DotProduct(c.ColA), lim = c.ColRadius * Math.Sin(maxDeg * Math.PI / 180);
            double am = Math.Max(Math.Abs(c.BeamLineOnColA + s * r1), Math.Abs(c.BeamLineOnColA + s * r2));
            L.Add(Check.Rule(am <= lim + 1e-6, Severity.Error, $"{what} on the tube D={U.F(2 * c.ColRadius)}: edge {U.F(am)} from the tube centre line ≤ {U.F(lim)} (±{U.F(maxDeg)}°)"));
        }
        /// <summary>Fit a plate to the column surface (round tube or root radii) with Revit coping. False if Revit refused.</summary>
        public static bool CopeToColumn(Document doc, BeamColumnCtx c, FamilyInstance plate, string what)
        {
            try
            {
                plate.get_Parameter(BuiltInParameter.STRUCTURAL_COPING_DISTANCE)?.Set(0.0);
                plate.AddCoping((FamilyInstance)c.Column); doc.Regenerate(); return true;
            }
            catch (Exception ex) { Log.Write(what + " coping: " + ex.Message); Flow.Warnings.Add($"{what} was not fitted to the column surface."); return false; }
        }
        /// <summary>Round column: fillet weld along the tube where a horizontal plate face (normal n = ±Up, through planePt)
        /// meets the tube, between ColA positions a1..a2. Straight segments tangent to the tube (clear of the column).</summary>
        public static void TubeWeld(Document doc, BeamColumnCtx c, Element host, XYZ planePt, XYZ n, double a1, double a2, int kf, bool site, ConnectionRecord rec)
        {
            double R = c.ColRadius;
            TubeWeldArc(doc, c, host, planePt, n, Math.Asin(Math.Max(-1, Math.Min(1, Math.Min(a1, a2) / R))), Math.Asin(Math.Max(-1, Math.Min(1, Math.Max(a1, a2) / R))), kf, site, rec);
        }
        /// <summary>Round column: as TubeWeld, between angles f1..f2 (radians) round the tube axis, 0 = the tangent point the beam
        /// frames into (c.N), positive toward c.ColA; ±π = the back of the tube. Used for welds all round (diaphragms).</summary>
        /// <summary>Angle (frame of TubeWeldArc) of the middle of a ring weld: the direction of its solid's centroid from the axis.</summary>
        static double ArcMiddle(Element weld, BeamColumnCtx c, XYZ axisPt)
        {
            try
            {
                var so = GeoUtil.Solids(weld).Where(x => x.Volume > 1e-9).ToList();
                if (so.Count == 0) return double.NaN;
                var g = so.Select(x => x.ComputeCentroid() * x.Volume).Aggregate((a, b) => a + b) / so.Sum(x => x.Volume);
                var d = g - axisPt; d -= c.Up * d.DotProduct(c.Up);
                if (d.GetLength() < 1e-6) return double.NaN;
                return Math.Atan2(d.DotProduct(c.ColA), d.DotProduct(c.N));
            }
            catch (Exception ex) { Log.Write("Ring weld middle: " + ex.Message); return double.NaN; }
        }

        public static void TubeWeldArc(Document doc, BeamColumnCtx c, Element host, XYZ planePt, XYZ n, double f1, double f2, int kf, bool site, ConnectionRecord rec)
        {
            double R = c.ColRadius;
            if (f2 - f1 < 1e-4) return;
            // one round weld (family OOK_WeldRing for this tube) when it is loaded; else straight segments tangent to the tube
            {
                var ax0 = c.ColAxisPt + c.Up * (planePt - c.ColAxisPt).DotProduct(c.Up);
                bool fwd = n.DotProduct(c.Up) > 0;   // the family arc runs toward n × start: with n = Up that is increasing angle
                double fs = fwd ? f1 : f2;
                var start = (c.ColA * Math.Sin(fs) + c.N * Math.Cos(fs)).Normalize();
                try
                {
                    var ring = Place.WeldRing(doc, host, ax0, n, start, f2 - f1, R, kf, site);
                    if (ring != null && f2 - f1 < 2 * Math.PI - 1e-3)
                    {
                        // the arc must lie between f1 and f2: the family may run either way round on a face turned down;
                        // check where its middle is and, if it went the other way, start it at the other end
                        doc.Regenerate();
                        double fm = (f1 + f2) / 2, got = ArcMiddle(ring, c, ax0);
                        if (!double.IsNaN(got) && Math.Abs(TubeDiaphragm.Wrap(got - fm)) > Math.Max(0.01, Math.Abs(TubeDiaphragm.Wrap(f2 - f1)) / 2)) // the wrong way round is off by the arc length
                        {
                            doc.Delete(ring.Id);
                            double fs2 = fwd ? f2 : f1;
                            var start2 = (c.ColA * Math.Sin(fs2) + c.N * Math.Cos(fs2)).Normalize();
                            ring = Place.WeldRing(doc, host, ax0, n, start2, f2 - f1, R, kf, site);
                            doc.Regenerate();
                            double got2 = ring == null ? double.NaN : ArcMiddle(ring, c, ax0);
                            Log.Write($"Ring weld turned: middle at {U.F(got * 180 / Math.PI)}°, wanted {U.F(fm * 180 / Math.PI)}°, now {U.F(got2 * 180 / Math.PI)}°");
                        }
                    }
                    if (ring != null) { rec.Parts.Add(ring.Id); return; }
                }
                catch (Exception ex) { Log.Write("Ring weld: " + ex); Flow.Warnings.Add("A weld was not created: " + ex.Message); return; }
            }
            int ns = Math.Max(1, (int)Math.Ceiling(R * (f2 - f1) / 30));
            double df = (f2 - f1) / ns;
            var ax = c.ColAxisPt + c.Up * (planePt - c.ColAxisPt).DotProduct(c.Up);
            for (int i = 0; i < ns; i++)
            {
                double fm = f1 + (i + 0.5) * df;
                var radial = (c.ColA * Math.Sin(fm) + c.N * Math.Cos(fm)).Normalize();
                var tan = (c.ColA * Math.Cos(fm) - c.N * Math.Sin(fm)).Normalize();
                double len = 2 * R * Math.Tan(df / 2);
                var start = ax + radial * U.Ft(R) - tan * U.Ft(len / 2);
                try { rec.Parts.Add(Place.Weld(doc, host, start, tan, n, radial, len, kf, site).Id); }
                catch (Exception ex) { Log.Write("Tube weld: " + ex); Flow.Warnings.Add("A weld was not created: " + ex.Message); return; }
            }
        }

        // ---- square / rectangular tube (SHS/RHS) columns ----
        /// <summary>Tube wall under a plate welded to it (detailing proportions only, no resistance calculation).
        /// tPlate: thickness of the plate that carries the load into the wall.</summary>
        public static void TubeWall(List<Check> L, BeamColumnCtx c, string what, double tPlate, bool through = false)
        {
            double t0 = c.ColFaceTf, b0 = c.ColFaceB;
            L.Add(Check.Rule(b0 <= 35 * t0 + 1e-6, Severity.Warning, $"Tube wall slenderness b0/t0 = {U.F(b0 / t0)} ≤ 35 (EN 1993-1-8 7.5, range of validity; a slender wall bends locally)"));
            // punching shear proportion: needs the steel; plate steel taken as the column steel. No material data: skipped.
            if (c.ColFy > 0 && c.ColFu > 0)
            {
                double lim = 2 * c.ColFu / c.ColFy * t0;
                L.Add(Check.Rule(tPlate <= lim + 1e-6, Severity.Warning, $"{what} thickness {U.F(tPlate)} ≤ 2·t0·fu0/fyp = {U.F(lim)} (punching shear of the tube wall, EN 1993-1-8 Table 7.13; fy {U.F(c.ColFy)}, fu {U.F(c.ColFu)} from the column material)"));
            }
            L.Add(new Check(Severity.Info, through
                ? $"Through plate: slots in both tube walls (t0 = {U.F(t0)}), the reaction is shared by both walls"
                : $"Local bending of the tube wall (t0 = {U.F(t0)}) under the beam reaction is not checked: check it (EN 1993-1-8 7.5) or use the through plate H2"));
        }

        /// <summary>Cuts the column by a part that passes through it (slots for a through plate): Revit coping, else a solid-solid cut.</summary>
        public static bool CutColumn(Document doc, BeamColumnCtx c, FamilyInstance part, string what, bool warn = true)
        {
            if (!(c.Column is FamilyInstance col)) { if (warn) Flow.Warnings.Add($"Slots for the {what} were not created: the column is not a family instance."); return false; }
            // Revit may accept the coping or cut and still leave the column whole: the column volume must go down
            double Vol() => GeoUtil.Solids(col).Sum(so => so.Volume);
            double v0 = Vol(), min = U.Ft(1) * U.Ft(1) * U.Ft(1000); // 1000 mm³
            string why = "";
            try
            {
                col.AddCoping(part); doc.Regenerate();
                if (v0 - Vol() > min) { Log.Write($"{what}: column coped by the part (slots)"); return true; }
                why = "coping made no cut"; col.RemoveCoping(part); doc.Regenerate();
            }
            catch (Exception ex) { why = ex.Message; }
            Log.Write($"{what}: column coping: {why}");
            try
            {
                if (SolidSolidCutUtils.CanElementCutElement(part, col, out var reason))
                {
                    SolidSolidCutUtils.AddCutBetweenSolids(doc, col, part); doc.Regenerate();
                    if (v0 - Vol() > min) { Log.Write($"{what}: column cut by the part (solid-solid cut)"); return true; }
                    why += "; solid cut made no cut";
                    SolidSolidCutUtils.RemoveCutBetweenSolids(doc, col, part); doc.Regenerate();
                }
                else why += "; solid cut: " + reason;
            }
            catch (Exception ex) { why += "; solid cut: " + ex.Message; }
            Log.Write($"{what}: column not cut: {why}");
            if (warn) Flow.Warnings.Add($"Slots in the column for the {what} were not created.");
            return false;
        }

        /// <summary>Removes the column cuts made by CutColumn (before the parts are deleted or rebuilt).</summary>
        public static void UncutColumn(Document doc, ConnectionRecord rec)
        {
            if (rec.Members.Count < 1 || !(doc.GetElement(rec.Members[0]) is FamilyInstance col)) return;
            foreach (var id in rec.Parts)
            {
                if (!(doc.GetElement(id) is FamilyInstance part)) continue;
                try { if (col.GetCopingIds().Contains(id)) col.RemoveCoping(part); } catch (Exception ex) { Log.Write("Uncut (coping): " + ex.Message); }
                try { if (SolidSolidCutUtils.CutExistsBetweenElements(col, part, out _)) SolidSolidCutUtils.RemoveCutBetweenSolids(doc, col, part); } catch (Exception ex) { Log.Write("Uncut (solid): " + ex.Message); }
            }
        }

        public static double WebCenterRight(BeamColumnCtx c) => U.Mm(c.Bm.WebCenter) * c.Right.DotProduct(c.Bm.W);
        /// <summary>Beam flange clearance to the inner faces of the column flanges when the beam end sits between them (web connections), mm.</summary>
        public static double BeamFlangeClearance(BeamColumnCtx c)
        {
            double sR = c.Right.DotProduct(c.ColA);
            double b1 = c.BeamLineOnColA + sR * U.Mm(c.Bm.Outer(c.Right)), b2 = c.BeamLineOnColA - sR * U.Mm(c.Bm.Outer(-c.Right));
            return Math.Min(Math.Min(b1, b2) - c.ColFlangeInLo, c.ColFlangeInHi - Math.Max(b1, b2)) - BuiltUp.ColRootMore(c);
        }

        /// <summary>Next standard bolt length (ISO 4014 series) not shorter than the required length.</summary>
        public static double NominalBoltLength(double req) => Detailing.NominalBoltLength(req);
        /// <summary>Nominal length for a grip with this connection's bolt dimensions (washer + nut + 2 thread pitches).</summary>
        public static double BoltLength(BeamColumnCtx c, int d, double grip) { var dm = Dims(c, d); return Detailing.BoltLength(grip, dm.h, dm.m, d); }
        public static int HoleClearance(int d) => Detailing.HoleClearance(d);

        // ---------- checks shared by all beam-to-column types ----------
        public static void BoltAvailable(List<Check> L, BeamColumnCtx c, int d)
        {
            if (!c.BoltSizes.Contains(d) && c.BoltSizes.Count > 0) L.Add(new Check(Severity.Error, $"Bolt family has no M{d}."));
        }

        /// <summary>A plate on the beam web stays clear of both flanges and their root radii. top: plate top below the beam top; H: plate height.</summary>
        public static void BetweenBeamFlanges(List<Check> L, BeamColumnCtx c, double top, double H)
        {
            double plateBot = c.hb - top - H, botInner = c.tfBot + c.r;
            L.Add(Check.Rule(top >= c.tfTop + c.r - 1e-9, Severity.Error, $"Plate top clears top flange and root radius (≥ {U.F(c.tfTop + c.r)} below beam top)"));
            L.Add(Check.Rule(plateBot >= botInner - 1e-9, Severity.Error, $"Plate bottom clears bottom flange and root radius (plate bottom {U.F(plateBot)} ≥ {U.F(botInner)} above beam bottom)"));
            L.Add(Check.Rule(H >= 0.6 * c.hb - 1e-9, Severity.Warning, $"Plate length {U.F(H)} ≥ 0.6·h = {U.F(0.6 * c.hb)} (needed for nominal torsional restraint of the beam end, SCI P358)"));
        }

        /// <summary>Part placed on the column face between lo and hi (along ColA, mm, welds included) stays on the flange width / flat part of the web.
        /// bolted: a bolted part may stand over the flange edge (its bolts have their own edge check), so only a warning.</summary>
        public static void OnColumnFace(List<Check> L, BeamColumnCtx c, bool web, string what, double lo, double hi, bool bolted = false)
        {
            double room = Math.Min(lo - c.ColAMin, c.ColAMax - hi);
            if (bolted && !web) { L.Add(Check.Width(room, false, $"{what} within the column flange width {U.F(c.ColAMax - c.ColAMin)}: free edge {U.F(room)} ≥ 0", slack: true)); return; }
            L.Add(Check.Rule(room >= -1e-6, bolted && !web ? Severity.Warning : Severity.Error, web
                ? $"{what} on the flat part of the column web (clear of root radii): free {U.F(room)} ≥ 0"
                : $"{what} within the column flange width {U.F(c.ColAMax - c.ColAMin)}: free edge {U.F(room)} ≥ 0"));
        }

        /// <summary>Web connections: the beam end enters between the column flanges. endGap: beam end to the column web (mm).</summary>
        public static void BeamBetweenColumnFlanges(List<Check> L, BeamColumnCtx c, double endGap)
        {
            double clr = BeamFlangeClearance(c);
            L.Add(Check.Rule(clr >= 0, Severity.Error, $"Beam fits between the column flanges: clearance {U.F(clr)} ≥ 0 (otherwise the beam flanges must be coped)"));
            if (clr < 0) return;
            L.Add(Check.Rule(clr >= 5, Severity.Warning, $"Beam flange to column flange clearance {U.F(clr)} ≥ 5 (erection)"));
            double r = c.ColR;
            bool fillet = endGap < r && clr < r && (r - endGap) * (r - endGap) + (r - clr) * (r - clr) > r * r;
            L.Add(Check.Rule(!fillet, Severity.Error, $"Beam flange corner clears the column root radius r = {U.F(r)} (beam end {U.F(endGap)} from the web, {U.F(clr)} from the flange)"));
        }
        public static readonly double[] Thicknesses = { 6, 8, 10, 12, 14, 16, 18, 20, 22, 25, 28, 30, 32, 36, 40 };
        /// <summary>Default bolt (Pavel 2026-12-21: larger plates): M12 up to h 160, M20 up to h 500, M24 above; with clearMm
        /// (free web depth between the flange root radii) one size smaller while two rows at the default edge and pitch do not fit.</summary>
        /// <summary>Info row "Column / beam": section names, not element ids.</summary>
        public static string Members(BeamColumnCtx c) => TypeName(c.Column) + " / " + TypeName(c.Beam);
        public static string TypeName(Element e) => e?.Document.GetElement(e.GetTypeId())?.Name ?? (e == null ? "?" : Ids.Value(e.Id).ToString());

        public static int DefaultBolt(double hb, List<int> avail, double clearMm = double.MaxValue) => DefaultBolt(hb, avail, _ => clearMm);
        /// <summary>room: plate depth available for a bolt size.</summary>
        /// <summary>tight: two rows of the size count as fitting at the smallest usual spacing (the type then draws its rows together), so that a
        /// shallow beam does not fall to a much weaker bolt (Pavel 2026-12-21: M20 from h = 200).</summary>
        public static int DefaultBolt(double hb, List<int> avail, Func<int, double> room, bool tight = false)
        {
            int d = hb <= 160 ? 12 : hb <= 500 ? 20 : 24;
            var steps = new[] { 24, 20, 16, 12 };
            while (d > 12 && (tight ? 2 * TightEdge(d) + TightPitch(d) : 2 * Detailing.DefaultEdge(d) + Detailing.DefaultPitch(d)) > room(d) + 1e-6) d = steps[Array.IndexOf(steps, d) + 1];
            if (avail.Count == 0 || avail.Contains(d)) return d;
            return avail.OrderBy(x => Math.Abs(x - d)).First();
        }
        public static double TightEdge(int d) => U.Ceil5(1.5 * Detailing.D0(d));
        public static double TightPitch(int d) => U.Ceil5(2.5 * Detailing.D0(d));
        /// <summary>Free web depth between the beam flange root radii (mm).</summary>
        public static double ClearWeb(BeamColumnCtx c) => c.hb - c.tfTop - c.tfBot - 2 * c.r;
        /// <summary>Largest depth of a plate on the beam web with its edge e beyond the outer bolts. On the flat back of a channel only the
        /// bolt heads inside must clear the flanges; the plate itself may be as deep as the beam.</summary>
        public static double WebPlateRoom(BeamColumnCtx c, int d, double e) => c.Channel ? Math.Min(c.hb, ClearWeb(c) - Dims(c, d).e + 2 * e) : ClearWeb(c);
        /// <summary>Note shared by all subtypes with a channel beam.</summary>
        public static void ChannelNote(List<Check> L, BeamColumnCtx c)
        {
            if (c.Channel) L.Add(new Check(Severity.Info, "Channel beam: a load in the web plane also twists it (the shear centre lies outside the web); restrain it against twisting (floor, cross beams)"));
        }
        /// <summary>Target depth of plates on the beam web (fin plates, short end plates), as a part of h.</summary>
        public const double WebPlateDepth = 0.75;
    }

    /// <summary>P1: fin plate welded to the column flange, beam web bolted (pinned).</summary>
    public class FinPlateToFlange : FinPlate
    {
        public FinPlateToFlange() : base(false) { }
        public override string Kind => "BeamColumn.FinPlate";
        public override string Title => "Fin plate to column flange";
        public override string Description => "Pinned. Plate welded to the column flange, beam web bolted to it.";
        public override Sketch Preview => Sketch.ColumnBeam(120).Rect(110, 86, 50, 48, Sketch.Plate, true).Solid(110, 86, 4, 48, Sketch.Ink)
            .Dot(140, 96, 5, Sketch.Bolt).Dot(140, 110, 5, Sketch.Bolt).Dot(140, 124, 5, Sketch.Bolt);
    }

    /// <summary>P2: fin plate welded to the column web (between the flanges), beam web bolted (pinned).
    /// By default the plate is extended so the beam and the bolts stay outside the column flanges (SCI P358).</summary>
    public class FinPlateToWeb : FinPlate
    {
        public FinPlateToWeb() : base(true) { }
        public override string Kind => "BeamColumn.FinPlateWeb";
        public override string Title => "Fin plate to column web";
        public override string Description => "Pinned. Extended plate welded to the column web, beam web bolted to it outside the column flanges.";
        public override Sketch Preview => Sketch.ColumnWebBeam(122).Rect(77, 86, 90, 48, Sketch.Plate, true).Solid(73, 86, 4, 48, Sketch.Ink)
            .Dot(146, 96, 5, Sketch.Bolt).Dot(146, 110, 5, Sketch.Bolt).Dot(146, 124, 5, Sketch.Bolt);
    }

    /// <summary>Fin plate beam-to-column, to the column flange or web.</summary>
    public abstract class FinPlate : IConnectionType, IDimViews, IMemberViews
    {
        protected readonly bool Web;
        protected FinPlate(bool web) { Web = web; }
        /// <summary>Web plate of a rigid joint (R4, R7, S1/S2, C1/C2, R3 erection plate): the beam end is held by the flange
        /// connection, so the pinned fin plate length rule (SCI P358, z ≤ tp / 0.15) is information only.</summary>
        public bool InRigidJoint { get; set; }
        /// <summary>0: I-column (or round tube); 1: fin plate welded to a square tube wall (H1); 2: plate through the tube (H2).</summary>
        protected virtual int Tube => 0;
        public abstract string Kind { get; }
        public abstract string Title { get; }
        public abstract string Description { get; }
        public abstract Sketch Preview { get; }
        public IList<(string, BuiltInCategory)> MemberPrompts => new List<(string, BuiltInCategory)>
        { ("Select the column", BuiltInCategory.OST_StructuralColumns), ("Select the beam", BuiltInCategory.OST_StructuralFraming) };

        /// <summary>Channel beams: not with the plate through the tube (H2).</summary>
        public bool ChannelBeams => Tube != 2;
        public Sketch PreviewFor(object ctx) => ChannelBeams && ctx is BeamColumnCtx c && c.Channel ? ChannelSketches.Fin(ChannelSketches.ColOf(Web, c.Box, c.Round)) : Preview;
        public IList<(string name, Sketch sketch)> DimViewsFor(object ctx) =>
            ctx is BeamColumnCtx c && c.Channel ? DimSketches.FinPlate(Web, Tube, c.Round, true) : DimViews;

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members, ChannelBeams);
            if (Tube == 0) BeamColumnAnalysis.Require(c, Web, 45, 45, true, "Fin plate to column flange", "Fin plate to column web");
            else BeamColumnAnalysis.Require(c, false, 45, Tube == 2 ? 0.5 : 45, false, Title, null, true);
            BuiltUp.Gate(Kind, c);
            return c;
        }

        /// <summary>The weld is stronger than the plate, so that the plate yields first (SCI P358: leg 0.8·tp on both sides), as far as the column part allows it.</summary>
        static double PlateLeg(double tp, double wall) => Math.Max(Detailing.DefaultLeg(tp, wall), Math.Min(WeldFamily.MaxLeg, Math.Min(Math.Ceiling(0.8 * tp - 1e-9), Math.Floor(1.2 * Math.Min(tp, wall) + 1e-9))));

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx; var p = new ParamSet();
            int d = BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes, x => BeamColumnAnalysis.WebPlateRoom(c, x, BeamColumnAnalysis.TightEdge(x)), true);
            double d0 = d + BeamColumnAnalysis.HoleClearance(d);
            double tp = BeamColumnAnalysis.Thicknesses.Where(t => t <= 0.5 * d + 1e-9).DefaultIfEmpty(6).Max();
            double e = Detailing.DefaultEdge(d), pitch = Detailing.DefaultPitch(d, Math.Min(tp, c.tw));
            double clear = BeamColumnAnalysis.WebPlateRoom(c, d, e);
            int nmax = (int)Math.Floor((clear - 2 * e) / pitch) + 1;
            int ntarget = (int)Math.Ceiling((BeamColumnAnalysis.WebPlateDepth * c.hb - 2 * e) / pitch - 1e-9) + 1;
            int n = Math.Max(2, Math.Min(nmax, ntarget));
            double e1 = e;   // shallow beam: the rows closer together until the plate fits
            while (n == 2 && 2 * e1 + pitch > (c.Channel ? BeamColumnAnalysis.WebPlateRoom(c, d, e1) : clear) + 1e-6)
                if (pitch - 5 >= BeamColumnAnalysis.TightPitch(d)) pitch -= 5; else if (e1 - 5 >= BeamColumnAnalysis.TightEdge(d)) e1 -= 5; else break;
            double H = 2 * e1 + (n - 1) * pitch;
            p["bolt"] = "M" + d; p.Set("rows", n); p.Set("p1", pitch); p.Set("e1", e1); p.Set("eb", Detailing.DefaultEdge(d, c.tw));
            p.Set("e2", Math.Max(e, Math.Min(100 - 10 - e, Math.Floor(Detailing.MaxEdge(d, tp) / 5) * 5)));   // plate at least 100 wide (gap 10 + eb + e2) while the edge distance stays within its upper limit
            p.Set("gap", Web ? U.Ceil5(c.ColOutstand / Math.Cos(c.SkewDeg * Math.PI / 180) + 10) : 10); if (c.Near != null) { p.Set("fc", CutPays(c, p, tp)); p.Set("gap", Math.Max(p.D("gap"), p.B("fc") ? c.Near.MinGapCut : Math.Max(c.Near.MinGap, c.Near.GoodGap))); } p["tp"] = U.F(tp); p.Set("top", Math.Round((c.hb - H) / 2 * 2) / 2);
            p["side"] = Side(c, null); p.Set("welds", true); p.Set("kf", PlateLeg(tp, c.ColWallT)); p["weldType"] = "Shop";
            if (Tube == 2) p.Set("pr", Math.Max(25, U.Ceil5(p.D("kf") + 5)));
            if (Web && InRigidJoint) { p.Set("ribs", true); Fit(c, p); Evaluate(ctx, p); return p; }   // R4w: a step in the plate where the stiffeners of the main beams are closer together
            if (CanJoinRibs(c)) { p.Set("ribs", true); Fit(c, p); if (Ribs(c, Geom(c, p)) == null) p.Set("ribs", false); }
            if (!p.B("ribs")) Fit(c, p);
            Evaluate(ctx, p);
            return p;
        }

        // ---- P1 at a round tube, beams at a sharp angle in plan (Pavel 2026-12-25): the flange corners are cut and the beams end near the tube ----
        static bool CanCut(BeamColumnCtx c) => c.Round && c.Near != null && c.Near.Corners.Count > 0;
        /// <summary>By default the corners are cut only where the plate would else be too long for a pinned one (z over tp / 0.15).</summary>
        bool CutPays(BeamColumnCtx c, ParamSet p, double tp)
        {
            if (!CanCut(c) || InRigidJoint) return false;
            double Line(double gap) => gap + p.D("eb");
            return Line(Math.Max(c.Near.MinGap, c.Near.GoodGap)) > tp / 0.15 && Line(Math.Max(10, c.Near.MinGapCut)) <= tp / 0.15 && CutRoom(c, p, Math.Max(10, c.Near.MinGapCut)) >= 0;
        }
        /// <summary>The narrowest place between the web with its plate and bolts and the cut line, mm.</summary>
        static double CutRoom(BeamColumnCtx c, ParamSet p, double gap)
        {
            var dm = BeamColumnAnalysis.Dims(c, BoltD(p)); var end = BeamColumnAnalysis.BeamEnd(c, gap) + c.Right * U.Ft(BeamColumnAnalysis.WebCenterRight(c)); double tp = p.D("tp"), res = double.MaxValue;
            foreach (var (q, n) in c.Near.Corners)
            {
                double s = Math.Sign(c.Right.DotProduct(n)); bool plate = (s < 0) == (p.S("side") == "Left");
                double To(double u, double v) => -U.Mm((end - c.Oh * U.Ft(u) + c.Right * U.Ft(s * v) - q).DotProduct(n));
                res = Math.Min(res, Math.Min(To(0, c.tw / 2 + (plate ? tp : 0)), To(p.D("eb") - dm.e / 2, c.tw / 2 + (plate ? tp : 0) + dm.m + dm.h + 8)));
            }
            return res;
        }
        /// <summary>The largest piece cut off a flange: along the beam and across it, mm.</summary>
        static (double along, double across) CutSize(BeamColumnCtx c, double gap)
        {
            var end = BeamColumnAnalysis.BeamEnd(c, gap); double a = 0, w = 0;
            foreach (var (q, n) in c.Near.Corners)
            {
                double s = Math.Sign(c.Right.DotProduct(n)), half = U.Mm(c.Bm.Outer(c.Right * s)), over = U.Mm((end + c.Right * U.Ft(s * half) - q).DotProduct(n)); if (over <= 0) continue;
                w = Math.Max(w, over / Math.Abs(c.Right.DotProduct(n))); a = Math.Max(a, over / Math.Max(0.05, Math.Abs(c.Oh.DotProduct(n))));
            }
            return (a, w);
        }

        // ---- P1w welded to column stiffeners that are already there (Pavel 2026-12-24: "пластина от ребра до ребра") ----
        /// <summary>Column stiffeners of the other connections on this side of the web, the beam square to it.</summary>
        bool CanJoinRibs(BeamColumnCtx c) => Web && !InRigidJoint && Tube == 0 && !c.Round && !c.Box && c.SkewDeg < 0.5 && Between.Plates(c).Any(q => !q.OfBeam);
        /// <summary>Largest distance (mm) from the plate to a stiffener that it is run up to.</summary>
        const double RibReach = 700;
        /// <summary>The same with a stiffener on one side only: the main beams are at another level, a long plate would hold nothing.</summary>
        const double RibReachOne = 150;
        /// <summary>Least height of the plate above and below a stiffener that it goes over with a slot, mm: room for the corner cut and a weld.</summary>
        const double LeastLeg = 60;
        /// <summary>The stiffeners at a plate that takes the heights lo to hi (Pavel 2026-12-26, a secondary beam deeper than the main ones): one that crosses it with
        /// at least LeastLeg of the plate on both sides goes into a slot, so that the plate is welded to the web above and below it; two close together share one
        /// slot. The plate ends at the next one above and below. At: lower and upper face; Cap: the column ends there, no slot. Null: none to use.</summary>
        static (T dn, List<(T lo, T hi)> slots, T up)? Split<T>(double lo, double hi, IEnumerable<T> all, Func<T, (double lo, double hi, bool cap)> at) where T : class
        {
            var ribs = all.OrderBy(r => at(r).lo + at(r).hi).ToList(); double mid = (lo + hi) / 2;
            var mids = ribs.Where(r => !at(r).cap && at(r).lo - lo >= LeastLeg && hi - at(r).hi >= LeastLeg).ToList();
            double reach = mids.Count > 0 ? RibReachOne : RibReach;   // held by the stiffener in the slot already: no long way to the next one
            var up = ribs.FirstOrDefault(r => !mids.Contains(r) && at(r).lo + at(r).hi >= 2 * mid && at(r).lo - hi < reach);
            var dn = ribs.LastOrDefault(r => !mids.Contains(r) && at(r).lo + at(r).hi < 2 * mid && lo - at(r).hi < reach);
            while (up != null && mids.Count > 0 && at(up).lo - at(mids[mids.Count - 1]).hi < LeastLeg) { up = mids[mids.Count - 1]; mids.RemoveAt(mids.Count - 1); }
            while (dn != null && mids.Count > 0 && at(mids[0]).lo - at(dn).hi < LeastLeg) { dn = mids[0]; mids.RemoveAt(0); }
            var slots = new List<(T lo, T hi)>();
            foreach (var r in mids)
                if (slots.Count > 0 && at(r).lo - at(slots[slots.Count - 1].hi).hi < LeastLeg) slots[slots.Count - 1] = (slots[slots.Count - 1].lo, r); else slots.Add((r, r));
            if (slots.Count == 0 && (up == null && dn == null || dn == null && at(up).lo - hi > RibReachOne || up == null && lo - at(dn).hi > RibReachOne)) return null;
            return (dn, slots, up);
        }

        /// <summary>The planned stiffeners at the plate, mm along the column. Lo: top of the one below, Hi: underside of the one above (NaN: none there);
        /// Legs: the heights at the column web, below, between and above the slots.</summary>
        sealed class RibPlaces { public double Lo, Hi; public List<(double lo, double hi)> Legs = new List<(double, double)>(); public bool Slot => Legs.Count > 1; }
        static RibPlaces Ribs(BeamColumnCtx c, Geo g, List<ColumnPlate> all = null)
        {
            var (lo, hi) = AtColumn(c, g); all = all ?? Between.Plates(c).Where(q => !q.OfBeam).ToList();
            if (!(Split(lo, hi, all, q => (q.Lo, q.Hi, q.Cap)) is var (dn, slots, up))) return null;
            var r = new RibPlaces { Lo = dn?.Hi ?? double.NaN, Hi = up?.Lo ?? double.NaN }; double from = dn?.Hi ?? lo;
            foreach (var q in slots) { r.Legs.Add((from, q.lo.Lo)); from = q.hi.Hi; }
            r.Legs.Add((from, up?.Lo ?? hi)); return r;
        }

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var sizes = (c.BoltSizes.Count > 0 ? c.BoltSizes : new List<int> { 12, 16, 20, 24 }).Select(x => "M" + x).ToList();
            return new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = sizes, Sym = "d" },
                new FieldDef("Bolts", "rows", "Number of bolt rows", FieldKind.Number, "") { Sym = "n" },
                new FieldDef("Bolts", "p1", "Pitch") { Sym = "p1" },
                new FieldDef("Bolts", "e1", "Bolt to plate edge (vertical)") { Sym = "e1" },
                new FieldDef("Bolts", "eb", "Bolt to beam end") { Sym = "eb" },
                new FieldDef("Bolts", "e2", "Bolt to plate edge (horizontal)") { Sym = "e2" },
                new FieldDef("Bolts", "info_boltL", "Bolt length", FieldKind.Info),
                new FieldDef("Plate", "tp", "Plate thickness", FieldKind.Choice) { Options = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList(), Sym = "tp" },
                new FieldDef("Plate", "top", "Top below beam top") { Sym = "c" },
                c.Channel ? new FieldDef("Plate", "info_side", "Side of the web", FieldKind.Info) // always the flat back
                    : new FieldDef("Plate", "side", "Side of the web", FieldKind.Choice) { Options = new List<string> { "Right", "Left" } },
                new FieldDef("Plate", "gap", "Gap to column") { Sym = "g" },
                CanCut(c) ? new FieldDef("Plate", "fc", "Cut the flange corners beside the next beam", FieldKind.Bool) : null,
                CanJoinRibs(c) ? new FieldDef("Plate", "ribs", "Plate up to the column stiffeners, welded to them", FieldKind.Bool) : null,
                Tube == 2 ? new FieldDef("Plate", "pr", "Projection beyond the far wall") { Sym = "a" } : null,
                FieldDef.Size("Plate", "info_H", "Plate length", "", "top", "rows", "p1", "e1"),
                FieldDef.Size("Plate", "info_W", "Plate width", "", null, "e2", "eb"),
                new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool),
                new FieldDef("Welds", "kf", "Weld leg") { Sym = "kf" },
                new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } },
            }.Where(f => f != null).ToList();
        }

        public IList<(string name, Sketch sketch)> DimViews => DimSketches.FinPlate(Web, Tube);

        static int BoltD(ParamSet p) => BeamColumnAnalysis.BoltD(p);
        /// <summary>Side of the web for the plate. Channel: always the flat back, where no flange is in the way of the nuts.</summary>
        static string Side(BeamColumnCtx c, ParamSet p) => c.Channel ? (c.Open > 0 ? "Left" : "Right") : p == null ? "Right" : p.S("side");

        /// <summary>R3: the end of a sloped beam is cut parallel to the column face (its flanges and web are welded to it); else square.</summary>
        public bool PlumbEnd { get; set; }
        /// <summary>R3: the beam web is butt welded to the column over this plate as backing, so the plate has no weld on the web side.</summary>
        internal bool ButtWeb;

        /// <summary>Fin plate geometry for any beam direction. The plate lies in the beam web plane: top and bottom edges along the beam, far
        /// edge and bolt line square to it (Pavel 2026-12-22, before: an upright rectangle), its column edge on the column face; the bolt
        /// line is at 'eb' from the beam end. For a horizontal beam square to the face this is the classic fin plate.</summary>
        sealed class Geo
        {
            public LocalFrame F; public double W, H, X0, Bevel, NearX, FarX;
            /// <summary>Beam at an angle in plan: the plate runs up to the column with both its faces and its end is cut along the column (v134).</summary>
            public bool Cut; public Func<double, double> Face = _ => 0;   // x where the plate face z off the beam web ends at the column
            public double He, Tan;   // length of the edge at the column; slope (+: the beam rises away from the column)
            public Func<double, double, XYZ> Low;   // lower end of the vertical line across the plate at x (along Ux from Pw), z off the web face
            public XYZ InCol;   // corner of the rectangle cut off along the column (sloped beam)
            public XYZ Pw, Pend, Nv, Ux; public double Zin;
            public List<XYZ> Bolts = new List<XYZ>();   // on the beam web face (plate inner face)
            public List<XYZ> Outline = new List<XYZ>(); // plate outline on the web face, sampled
        }

        Geo Geom(BeamColumnCtx c, ParamSet p)
        {
            var g = new Geo();
            int n = Math.Max(1, p.I("rows")); double p1 = p.D("p1"), e1 = p.D("e1"), eb = p.D("eb"), e2 = p.D("e2"), gap = p.D("gap"), tp = p.D("tp"), top = p.D("top");
            g.Nv = (c.Right * (Side(c, p) == "Left" ? -1 : 1)).Normalize();
            g.Ux = (-c.Oh).Normalize();
            var Up = c.Up;
            g.Zin = c.WebPos(g.Nv);
            var pw = c.Pc + g.Nv * U.Ft(g.Zin);
            g.Pw = pw + g.Ux * (-(pw - c.F).DotProduct(c.N) / g.Ux.DotProduct(c.N)); // web face line on the column face plane
            if (c.Round)
            {
                double R = c.ColRadius;
                double A(XYZ q) => U.Mm((q - c.ColAxisPt).DotProduct(c.ColA));
                double Dep(double a) => R - Math.Sqrt(Math.Max(0, R * R - a * a)); // tube surface behind the tangent plane
                double a0 = A(g.Pw), a1 = A(g.Pw + g.Nv * U.Ft(tp));
                double dmin = a0 * a1 <= 0 ? 0 : Math.Min(Dep(a0), Dep(a1)), dmax = Math.Max(Dep(a0), Dep(a1));
                g.X0 = -dmin; g.Bevel = dmax - dmin;
            }
            else
            {
                double un = g.Ux.DotProduct(c.N), d1 = tp * g.Nv.DotProduct(c.N);
                g.X0 = -Math.Min(0, d1) / un; g.Bevel = Math.Abs(d1) / un; g.Cut = Tube != 2 && g.Bevel > 0.5;
                double nvn = g.Nv.DotProduct(c.N); if (g.Cut) g.Face = z => -z * nvn / un;
            }
            if (!g.Cut) { double x0 = g.X0; g.Face = _ => x0; }
            // axes of the plate: along the beam and square to it
            double sn = Sloped.Sin(c), cs = Sloped.Cos(c), tan = sn / cs;
            XYZ Al = tan == 0 ? g.Ux : -c.O, Vv = tan == 0 ? Up : c.V;
            if (PlumbEnd && tan != 0)
            {
                // plumb-cut end: eb is kept at the bolt nearest to it
                double vT = c.yTop - top - e1, vB = vT - (n - 1) * p1;
                g.Pend = c.Pc - c.O * U.Ft(gap / cs + Math.Max(vT * tan, vB * tan));
            }
            else g.Pend = BeamColumnAnalysis.BeamEnd(c, gap);
            double X(XYZ q) => U.Mm((q - g.Pw).DotProduct(g.Ux));
            double Uu(XYZ q) => U.Mm((q - g.Pw).DotProduct(Al));
            double Y(XYZ q) => U.Mm((q - g.Pw).DotProduct(Vv));
            for (int i = 0; i < n; i++)
                g.Bolts.Add(g.Pend - c.O * U.Ft(eb) + c.V * U.Ft(c.yTop - top - e1 - i * p1) + g.Nv * U.Ft(g.Zin));
            double xA = g.X0 - (Tube == 2 ? c.ColDepthN + p.D("pr") : g.Cut ? g.Bevel : 0), yA = g.Bolts.Min(Y) - e1, yB = g.Bolts.Max(Y) + e1;
            // whole millimetres (the far edge / the top edge take the rounding; e2, e1 grow by under 1 mm)
            yB = yA + Math.Ceiling(yB - yA - 0.01);
            double AtX(double x, double y) => x / cs + y * tan;   // along the beam, of a point at x (horizontal) and depth y
            double uA = Math.Min(AtX(xA, yA), AtX(xA, yB)) + (g.Cut ? 0 : Sloped.Sliver * Math.Abs(tan));
            g.W = Math.Ceiling(g.Bolts.Max(Uu) + e2 - uA - 0.01); g.H = yB - yA; g.He = g.H / cs; g.Tan = tan;
            g.Low = (x, z) => g.Pw + Al * U.Ft(AtX(x, yA)) + Vv * U.Ft(yA) + g.Nv * U.Ft(z);
            g.NearX = g.Bolts.Min(X) - g.X0; g.FarX = g.Bolts.Max(X) - g.X0;
            g.F = new LocalFrame { O = g.Pw + Al * U.Ft(uA) + Vv * U.Ft(yA), U = Al, V = Vv, N = g.Nv };
            g.InCol = g.F.P(0, tan > 0 ? g.H : 0, tp / 2);
            const int k = 24;
            for (int i = 0; i <= k; i++)
            {
                double t = (double)i / k;
                g.Outline.Add(g.F.P(t * g.W, 0, 0)); g.Outline.Add(g.F.P(t * g.W, g.H, 0));
                g.Outline.Add(g.F.P(0, t * g.H, 0)); g.Outline.Add(g.F.P(g.W, t * g.H, 0));
            }
            return g;
        }

        /// <summary>Free distance from the plate to the beam flange root radii (top, bottom), only where the plate lies over the beam.</summary>
        static (double top, double bot) Margins(BeamColumnCtx c, Geo g)
        {
            // on the flat back of a channel nothing is in the way: the plate only stays within the beam depth
            double topIn = c.Channel ? c.yTop : c.yTop - c.tfTop - c.r, botIn = c.Channel ? c.yBot : c.yBot + c.tfBot + c.r;
            double V(XYZ q) => U.Mm((q - c.Pc).DotProduct(c.V));
            var over = g.Outline.Where(q => (q - g.Pend).DotProduct(-c.O) >= -1e-6).ToList();
            if (over.Count == 0) return (double.MaxValue, double.MaxValue);
            return (over.Min(q => topIn - V(q)), over.Min(q => V(q) - botIn));
        }

        /// <summary>P1w with these values: the heights its plate and welds take between the column flanges.</summary>
        internal static (double lo, double hi) TakesAtWeb(IConnectionType t, BeamColumnCtx c, ParamSet p)
        {
            if (!((t is Capped k ? k.Inner : t) is FinPlate f)) return (0, 0);
            var (lo, hi) = AtColumn(c, f.Geom(c, p)); double w = p.B("ribs") ? 0 : (p.B("welds") ? p.D("kf") : 0) + 2; return (lo - w, hi + w);   // with "ribs" it is welded to the stiffeners themselves
        }

        /// <summary>P1w with "ribs" beside these stiffeners: the heights it takes at the column web, from one to the other. None: the plate stands alone.</summary>
        internal static List<(double lo, double hi)> RibsAtWeb(IConnectionType t, BeamColumnCtx c, ParamSet p, IEnumerable<ColumnPlate> plates) =>
            (t is Capped k ? k.Inner : t) is FinPlate f && Ribs(c, f.Geom(c, p), plates.ToList()) is RibPlaces r ? r.Legs : new List<(double, double)>();

        /// <summary>Level (mm above c.Pc along the column) that the plate and its welds at the column stay below: under the own cap plate and its welds. A plate that
        /// falls away from the column is highest at the column web, or on the far side of a tube (Pavel 2026-12-25). No cap plate: no limit.</summary>
        double Ceiling(BeamColumnCtx c, ParamSet p, Geo g) => InRigidJoint || !Web && Tube != 2 || !p.B("cap") ? double.MaxValue : Capped.Under(c, p) - (p.B("welds") ? p.D("capK") : 0) - 5;
        /// <summary>By how much the plate corner at the column (far side of a tube) stands above that level, mm.</summary>
        double Corner(Geo g, BeamColumnCtx c, double ceil) => ceil == double.MaxValue || g.Tan >= 0 ? 0 : U.Mm((g.F.P(0, g.H, 0) - c.Pc).DotProduct(c.Up)) - ceil;
        /// <summary>From the lower end of the plate edge at x (Geo.Low) up to that level, mm; it may lie above the edge.</summary>
        static double WeldTop(BeamColumnCtx c, Geo g, double ceil, double x) => ceil == double.MaxValue ? ceil : ceil - U.Mm((g.Low(x, 0) - c.Pc).DotProduct(c.Up));

        /// <summary>P1w: lowest and highest point of the plate between the column flanges, mm along the column.</summary>
        static (double lo, double hi) AtColumn(BeamColumnCtx c, Geo g)
        {
            double reach = c.Box || c.Round ? Between.Plates(c).Select(r => r.Out).DefaultIfEmpty(0).Max() : c.ColOutstand;
            double z0 = Between.Z(c, g.Low(g.X0, 0)), z1 = Between.Z(c, g.Low(g.X0 + reach / Math.Max(0.1, g.Ux.DotProduct(c.N)), 0));
            return (Math.Min(z0, z1), Math.Max(z0, z1) + g.He);
        }
        /// <summary>Gap that the plate needs to a column stiffener of a neighbouring connection: both welds.</summary>
        static double Gap(ColumnPlate r, ParamSet p) => p.B("ribs") && !r.OfBeam ? 0 : r.Leg + (p.B("welds") ? p.D("kf") : 0) + 2 + (r.Leans ? Math.Ceiling(Math.Max(Math.Abs(r.M), Math.Abs(r.M2)) * (p.D("tp") + 5)) : 0);   // a leaning plate: the fin plate stands beside the axis

        /// <summary>The bolted part stands outside the column flanges and may go past this stiffener: the plate gets a step there, only the part inside
        /// the column ends at the stiffener (Pavel 2026-12-25: a plate of two bolts at a beam 550 deep). A cap plate may stand out past the flanges.</summary>
        static bool Passes(BeamColumnCtx c, ColumnPlate r, ParamSet p) => p.B("ribs") && !r.OfBeam && !r.Cap && !c.Round && !c.Box && c.SkewDeg < 0.5 && p.D("gap") >= c.ColOutstand + 10 - 1e-6;
        /// <summary>Least height of the plate at the column web, mm (practice: two bolts of the usual size).</summary>
        const double LeastAtWeb = 120;

        /// <summary>P1w beside column stiffeners of another connection: the largest free height between them within the beam depth.</summary>
        static (double, double)? Room(BeamColumnCtx c, ParamSet p)
        {
            var ribs = Between.Plates(c).Where(r => !Passes(c, r, p)).ToList(); if (ribs.Count == 0) return null;
            double z = Between.Z(c, c.Pc), lo = z + c.yBot, hi = z + c.yTop, from = lo; var best = (lo, lo);
            if (!ribs.Any(r => r.Hi + Gap(r, p) > lo && r.Lo - Gap(r, p) < hi)) return null;   // all of them far above or below: the plate stays centred on its beam
            void Take(double a, double b) { if (b - a > best.Item2 - best.Item1) best = (a, b); }
            foreach (var r in ribs.OrderBy(r => r.Z)) { Take(from, Math.Min(hi, r.Lo - Gap(r, p))); from = Math.Max(from, r.Hi + Gap(r, p)); }
            Take(from, hi);
            return best;
        }

        /// <summary>Margins for the default position: a channel also needs its bolt heads clear of the flange roots inside.</summary>
        (double top, double bot) FitMargins(BeamColumnCtx c, Geo g, ParamSet p)
        {
            var (t, b) = Margins(c, g);
            if (t != double.MaxValue && Room(c, p) is ValueTuple<double, double> room)
            {
                var (lo, hi) = AtColumn(c, g); t = Math.Min(t, room.Item2 - hi); b = Math.Min(b, lo - room.Item1);
            }
            if (!c.Channel || t == double.MaxValue) return (t, b);
            double V(XYZ q) => U.Mm((q - c.Pc).DotProduct(c.V));
            double head = BeamColumnAnalysis.Dims(c, BoltD(p)).e / 2;
            return (Math.Min(t, g.Bolts.Min(q => c.yTop - c.tfTop - c.r - V(q)) - head), Math.Min(b, g.Bolts.Min(q => V(q) - c.yBot - c.tfBot - c.r) - head));
        }

        /// <summary>Default plate position for any slope: centre the plate between the flange roots, drop bolt rows until it fits.</summary>
        void Fit(BeamColumnCtx c, ParamSet p)
        {
            for (int it = 0; it < 40; it++)
            {
                var (ft, fb) = FitMargins(c, Geom(c, p), p);
                if (ft == double.MaxValue) return;
                // centre between the flange roots on the 0.5 mm grid of "top": of the two grid values next to the centre,
                // take the one with the larger free margin (rounding to the nearest one could leave -0.1 mm on one side)
                double top0 = p.D("top"), want = top0 + (fb - ft) / 2, best = top0, bestM = Math.Min(ft, fb);
                foreach (var tt in new[] { Math.Floor(want * 2) / 2, Math.Ceiling(want * 2) / 2 })
                {
                    p.Set("top", tt); var (a, b) = FitMargins(c, Geom(c, p), p);
                    if (Math.Min(a, b) > bestM + 1e-9) { bestM = Math.Min(a, b); best = tt; }
                }
                p.Set("top", best);
                if (bestM >= 0) return;
                if (Math.Abs(best - top0) > 1e-9) continue;
                if (p.I("rows") > 2) { p.Set("rows", p.I("rows") - 1); continue; }
                // 2 rows and still too tall (shallow sloped beam, the plate leans with the slope): smaller edge distances,
                // down to the minimum 1.2·d0 (EN 1993-1-8 Table 3.3)
                double eMin = Math.Ceiling(1.2 * Detailing.D0(BoltD(p)));
                if (p.D("e1") - 5 >= eMin) { p.Set("e1", p.D("e1") - 5); continue; }
                if (p.D("e2") - 5 >= Math.Max(eMin, p.D("e1"))) { p.Set("e2", p.D("e2") - 5); continue; }
                return;
            }
        }

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = (BeamColumnCtx)ctx; var L = new List<Check>();
            p["side"] = Side(c, p);
            if (c.Channel) p["info_side"] = "Flat back of the channel";
            int d = BoltD(p);
            int n = p.I("rows"); double p1 = p.D("p1"), e1 = p.D("e1"), eb = p.D("eb"), e2 = p.D("e2"), gap = p.D("gap"), tp = p.D("tp"), kf = p.D("kf");
            var g = Geom(c, p);
            double H = g.H, W = g.W;
            double nut = BeamColumnAnalysis.Dims(c, d).e / 2;
            double grip = tp + c.tw, boltL = BeamColumnAnalysis.BoltLength(c, d, grip);
            p["info_members"] = $"{BeamColumnAnalysis.Members(c)}\nbeam h={U.F(c.hb)}, tw={U.F(c.tw)}"
                + (c.Box ? $"\ntube section {U.F(c.ColDepthN)}×{U.F(c.ColFaceB)}×{U.F(c.ColFaceTf)}" : "")
                + (c.Square ? "" : $"\nslope {U.F(c.SlopeDeg)}°, in plan {U.F(c.SkewDeg)}°{(c.Round ? $", round column D={U.F(2 * c.ColRadius)}" : "")}");
            p["info_plate"] = $"{U.F(tp)} × {U.F(H)} × {U.F(W)}";
            p["info_H"] = U.F(H);
            p["info_W"] = U.F(W);   // from the column face (H2: through the tube) along the beam, whole mm
            p["info_boltL"] = U.F(boltL);
            p.Set("sloped", Sloped.Is(c) || g.Cut);   // both need the cutter
            p.Set("H", H); p.Set("W", W); p.Set("boltL", boltL); p.Set("grip", Math.Round(grip, 2));

            BeamColumnAnalysis.BoltAvailable(L, c, d);
            L.Add(Check.Rule(n >= 2, Severity.Error, $"At least 2 bolts (now {n})").NormIf(n >= 1));
            double tmin = Math.Min(tp, c.tw);
            Detailing.EdgeMin(L, "e1", e1, d); Detailing.EdgeMax(L, "e1", e1, d, tp);
            Detailing.EdgeMin(L, "e2", e2, d); Detailing.EdgeMax(L, "e2", e2, d, tp);
            Detailing.EdgeMin(L, "Bolt to beam end", eb, d); Detailing.EdgeMax(L, "Bolt to beam end", eb, d, c.tw);
            if (n >= 2) Detailing.Pitch(L, "p1", p1, d, false, tmin);
            Detailing.PinnedPlate(L, tp, d);

            // plate and bolts between the beam flanges (only where the plate lies over the beam)
            double topIn = c.yTop - c.tfTop - c.r, botIn = c.yBot + c.tfBot + c.r;
            double V(XYZ q) => U.Mm((q - c.Pc).DotProduct(c.V));
            var (ft, fb) = Margins(c, g);
            if (ft != double.MaxValue && c.Channel)
                L.Add(Check.Rule(Math.Min(ft, fb) >= -1e-6, Severity.Error, $"Plate within the beam depth: free {U.F(Math.Min(ft, fb))} ≥ 0"));
            else if (ft != double.MaxValue)
            {
                L.Add(Check.Rule(ft >= -1e-6, Severity.Error, $"Plate clears the beam top flange and root radius: free {U.F(ft)} ≥ 0"));
                L.Add(Check.Rule(fb >= -1e-6, Severity.Error, $"Plate clears the beam bottom flange and root radius: free {U.F(fb)} ≥ 0"));
            }
            double depth = (n - 1) * p1 + 2 * e1;
            L.Add(Check.Rule(depth >= 0.6 * c.hb - 1e-9, Severity.Warning, $"Plate length {U.F(depth)} ≥ 0.6·h = {U.F(0.6 * c.hb)} (needed for nominal torsional restraint of the beam end, SCI P358)"));
            double nt = g.Bolts.Min(b => topIn - V(b)), nb = g.Bolts.Min(b => V(b) - botIn);
            L.Add(Check.Rule(nt >= nut, Severity.Warning, $"Nut/head clears top flange root: {U.F(nt)} ≥ {U.F(nut)}"));
            L.Add(Check.Rule(nb >= nut, Severity.Warning, $"Nut/head clears bottom flange root: {U.F(nb)} ≥ {U.F(nut)}"));

            if (c.Channel) L.Add(Check.Rule(Math.Min(nt, nb) >= Detailing.D0(d) / 2 - 1e-6, Severity.Error, $"Bolt holes clear the channel flange roots: {U.F(Math.Min(nt, nb))} ≥ d0/2 = {U.F(Detailing.D0(d) / 2)}"));
            BeamColumnAnalysis.ChannelNote(L, c);

            // plate on the column face
            double margin = p.B("welds") ? kf : 0;
            var qa = g.Low(g.Face(0), 0); var qb = g.Low(g.Face(tp), tp);
            double a1 = U.Mm((qa - c.ColAxisPt).DotProduct(c.ColA)), a2 = U.Mm((qb - c.ColAxisPt).DotProduct(c.ColA));
            BeamColumnAnalysis.OnColumnFace(L, c, Web, margin > 0 ? "Plate + welds" : "Plate", Math.Min(a1, a2) - margin, Math.Max(a1, a2) + margin);
            if (g.Bevel > 0.5)
                L.Add(new Check(Severity.Info, c.Round
                    ? $"Plate end on the tube: gap up to {U.F(g.Bevel)} at one side of the plate (fill with the weld or shape the end)"
                    : $"Plate end cut at {U.F(c.SkewDeg)}° along the column face"));
            double ceil = Ceiling(c, p, g);
            if (Corner(g, c, ceil) > 0.5)
            {
                L.Add(new Check(Severity.Info, "The plate corner under the cap plate is cut level"));
                double over = ceil - g.Bolts.Max(b => U.Mm((b - c.Pc).DotProduct(c.Up)));
                L.Add(Check.Rule(over >= 1.2 * Detailing.D0(d) - 1e-6, Severity.Warning, $"Bolts to the cut of the plate corner: {U.F(Math.Round(over, 1))} ≥ 1.2·d0 = {U.F(1.2 * Detailing.D0(d))}"));
                double left = WeldTop(c, g, ceil, g.X0 - (Tube == 2 ? c.ColDepthN + p.D("pr") : 0));
                L.Add(Check.Rule(left >= 60 - 1e-6, Severity.Error, $"Plate edge left under the cap plate {U.F(Math.Round(left, 1))} ≥ 60 (less slope, or no cap plate)"));
            }

            p.Set("slot", false);
            var ribs = Between.Plates(c);
            if (ribs.Any(r => !Passes(c, r, p)))
            {
                var (lo, hi) = AtColumn(c, g);
                double Free(ColumnPlate r) => Math.Max(lo - r.Hi, r.Lo - hi);
                var near = ribs.Where(r => !Passes(c, r, p)).OrderBy(r => Free(r) - Gap(r, p)).First(); double free = Free(near);
                L.Add(Check.Rule(free >= Gap(near, p) - 1e-6, free < 0 ? Severity.Error : Severity.Warning, $"Plate clears the column stiffeners beside it: free {U.F(free)} ≥ {U.F(Gap(near, p))}"));
            }
            bool cut = p.B("fc") && CanCut(c); double minGap = c.Near == null ? 0 : cut ? c.Near.MinGapCut : c.Near.MinGap;
            if (cut)
            {
                double room = CutRoom(c, p, gap); var (along, across) = CutSize(c, gap);
                L.Add(Check.Rule(room >= -1e-6, Severity.Error, $"Web, plate and bolts clear the cut of the flange corners: {U.F(Math.Round(room, 1))} ≥ 0"));
                if (across > 0.5) L.Add(new Check(Severity.Info, $"Flange corners beside the next beam are cut {U.F(Math.Round(along))} × {U.F(Math.Round(across))} mm: check the weakened beam end by calculation"));
            }
            if (minGap > 0) L.Add(Check.Rule(gap >= minGap - 1e-6, Severity.Error, $"Beam end clears the connections beside it: {U.F(gap)} ≥ {U.F(minGap)}"));
            if (!cut && c.Near != null && c.Near.GoodGap > c.Near.MinGap && gap >= c.Near.MinGap - 1e-6) L.Add(Check.Rule(gap >= c.Near.GoodGap - 1e-6, Severity.Warning, $"Room for bolting between the beam flanges: gap to column {U.F(gap)} ≥ {U.F(c.Near.GoodGap)} (practice, not a norm)"));

            if (Web)
            {
                double gapN = gap * g.Ux.DotProduct(c.N); // gap measured square to the column web
                // stiffeners or a cap plate of another connection at the height of the beam: it ends outside the column flanges
                double z0 = Between.Z(c, c.Pc), rise = Math.Tan(c.SlopeDeg * Math.PI / 180) * c.ColOutstand;
                if (gapN < c.ColOutstand + 5 && !InRigidJoint && Between.Plates(c).FirstOrDefault(q => !q.OfBeam && q.Hi > z0 + c.yBot - rise && q.Lo < z0 + c.yTop + rise) is ColumnPlate met)
                    L.Add(new Check(Severity.Error, $"The beam would meet the {(met.Cap ? "cap plate" : "column stiffeners")} of {met.Code}: gap ≥ {U.F(U.Ceil5(c.ColOutstand + 5))}"));
                if (gapN < c.ColOutstand)
                {
                    if (c.SkewDeg > 0.5) L.Add(new Check(Severity.Error, $"A beam at an angle in plan must stay outside the column flanges: gap ≥ {U.F(U.Ceil5(c.ColOutstand / g.Ux.DotProduct(c.N) + 10))}"));
                    else
                    {
                        BeamColumnAnalysis.BeamBetweenColumnFlanges(L, c, gap);
                        if (BeamColumnAnalysis.BeamFlangeClearance(c) < 0) L.Add(new Check(Severity.Info, $"Or increase the gap to {U.F(U.Ceil5(c.ColOutstand + 10))} (extended fin plate)"));
                    }
                    double access = (g.NearX + g.X0) * g.Ux.DotProduct(c.N) - c.ColOutstand;
                    L.Add(Check.Rule(access >= nut + 10, Severity.Warning, $"Bolts outside the column flanges for tightening: {U.F(access)} ≥ {U.F(nut + 10)} (SCI P358: use an extended plate)"));
                }
                else L.Add(Check.Rule(gapN >= c.ColOutstand + 5, Severity.Warning, $"Beam end clears the column flange tips: {U.F(gapN)} ≥ {U.F(c.ColOutstand + 5)}"));
                if (c.SkewDeg > 0.5)
                {
                    // plate between the column flanges: its sides must not hit the flange inner faces up to the flange tips
                    double xo = c.ColOutstand / g.Ux.DotProduct(c.N);
                    var ends = new[] { qa, qb, qa + g.Ux * U.Ft(xo), qb + g.Ux * U.Ft(xo) }.Select(q => U.Mm((q - c.ColAxisPt).DotProduct(c.ColA))).ToList();
                    double free = Math.Min(ends.Min() - c.ColFlangeInLo, c.ColFlangeInHi - ends.Max());
                    L.Add(Check.Rule(free >= 5, Severity.Error, $"Plate clears the column flanges inside: free {U.F(free)} ≥ 5"));
                }
            }
            if (Tube > 0) BeamColumnAnalysis.TubeWall(L, c, "Plate", tp, Tube == 2);
            if (Tube == 2 && p.B("welds"))
                L.Add(Check.Rule(p.D("pr") >= kf - 1e-6, Severity.Error, $"Projection beyond the far wall a = {U.F(p.D("pr"))} ≥ kf = {U.F(kf)} (room for the weld)"));
            double z = g.FarX, weldH = Math.Min(H, WeldTop(c, g, ceil, g.X0 - (Tube == 2 ? c.ColDepthN : 0)));
            if (InRigidJoint)
                L.Add(new Check(Severity.Info, $"Bolt line from the weld z = {U.F(z)}: the beam flanges are connected, the plate only carries shear (the SCI P358 limit z ≤ tp / 0.15 for pinned fin plates does not apply)"));
            if (Web && p.B("ribs") && !c.Round && !c.Box && ribs.Count > 0 && Ribs(c, g) is RibPlaces rb)
            {
                // held by the stiffeners as far as the flange tips: only the part outside them can buckle
                double free = z - c.ColOutstand;
                bool one = double.IsNaN(rb.Lo) || double.IsNaN(rb.Hi); double least = rb.Legs.Min(q => q.hi - q.lo);
                p.Set("slot", rb.Slot);
                if (rb.Slot)
                {
                    L.Add(new Check(Severity.Warning, "The beam is deeper than the main beams, the plate needs a slot over their column stiffener: hard to make. Better another connection: K1 if the main beams may be pinned, or R5 with a haunch for them, so that the stiffener stands below this plate"));
                    L.Add(new Check(Severity.Info, $"Plate welded to the column web above and below the stiffener: {string.Join(" + ", rb.Legs.AsEnumerable().Reverse().Select(q => U.F(Math.Round(q.hi - q.lo, 1))))}"));
                }
                else
                {
                    L.Add(new Check(Severity.Info, one ? "Plate welded to one column stiffener" : $"Plate from stiffener to stiffener, {U.F(Math.Round(least, 1))} long at the column web"));
                    double must = Math.Min(LeastAtWeb, 0.6 * c.hb);
                    L.Add(Check.Rule(least >= must - 1e-6, Severity.Warning, $"Plate length at the column web between the stiffeners {U.F(Math.Round(least, 1))} ≥ {U.F(must)} (practice, not a norm)"));
                    if (least < H - 1) L.Add(new Check(Severity.Info, $"Stepped plate: {U.F(H)} long outside the column flanges, {U.F(Math.Round(least, 1))} at the column web: check the weld at the web by calculation"));
                }
                weldH = least - 40;
                L.Add(Check.Rule(free <= tp / 0.15 + 1e-9, Severity.Warning, $"Bolt line from the column stiffeners z = {U.F(free)} ≤ tp / 0.15 = {U.F(tp / 0.15)}; longer plates need a lateral-torsional buckling check (SCI P358)"));
            }
            else if (!InRigidJoint)
                L.Add(Check.Rule(z <= tp / 0.15 + 1e-9, Severity.Warning, $"Bolt line from the weld z = {U.F(z)} ≤ tp / 0.15 = {U.F(tp / 0.15)}; longer plates need a lateral-torsional buckling check (SCI P358)"));

            if (p.B("welds"))
            {
                Detailing.FilletWeld(L, "Plate-to-column weld", kf, tp, c.ColWallT, weldH);
                if (!ButtWeb) L.Add(Check.Rule(kf < gap, Severity.Warning, $"Weld leg {U.F(kf)} < gap {U.F(gap)} (weld next to the beam web must not hit the beam end)"));
                L.Add(Check.Rule(g.NearX - nut >= kf + 2, Severity.Warning, "Nut/head clears the weld at the column face"));
            }
            return L;
        }

        public void Prepare(Document doc, ParamSet p) { Sloped.Prepare(doc, p); if (p.B("ribs") || p.B("fc")) CutterFamily.Ensure(doc); }

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var c = (BeamColumnCtx)ctx;
            if (p.B("fc") && c.Round && !CanCut(c) && Between.CornersInModel(doc, c) is var near && near.Count > 0) (c.Near = c.Near ?? new Near()).Corners = near;
            Evaluate(c, p);
            int d = BoltD(p);
            double gap = p.D("gap"), tp = p.D("tp");

            if (PlumbEnd && Sloped.Is(c)) BeamColumnAnalysis.TrimBeamPlumb(doc, c, gap, rec);
            else BeamColumnAnalysis.TrimBeam(doc, c, gap, rec);
            if (p.B("fc") && CanCut(c) && CutSize(c, gap).across > 0.5)
                foreach (var (q, n) in c.Near.Corners)
                {
                    if (U.Mm((BeamColumnAnalysis.BeamEnd(c, gap) + c.Right * U.Ft(Math.Sign(c.Right.DotProduct(n)) * U.Mm(c.Bm.Outer(c.Right * Math.Sign(c.Right.DotProduct(n))))) - q).DotProduct(n)) <= 0.5) continue;
                    if (!Place.CutByPlane(doc, c.Beam, q, n, c.Up, false)) Flow.Warnings.Add($"Revit did not cut the flange corners of beam {Ids.Value(c.Beam.Id)}: cut them by hand, or switch the tick off.");
                }
            var g = Geom(c, p);
            var f = g.F;
            Log.Write($"Frame O={Log.P(f.O)} U={f.U} V={f.V} N={f.N} W={U.F(g.W)} H={U.F(g.H)} x0={U.F(g.X0)}");

            var rib = p.B("ribs") && Web && c.SkewDeg < 0.5 ? InRigidJoint ? BetweenPlates(doc, c, g) : InModel(doc, c, g, tp) : null;
            var plate = rib != null ? Tall(doc, c, g, rib, tp, p, rec) : Place.Plate(doc, c.Beam, f, g.W, g.H, tp, g.Bolts[g.Bolts.Count / 2]);
            if (rib == null) rec.Parts.Add(plate.Id);
            doc.Regenerate();
            if (rib == null && !g.Cut) Sloped.PlumbEdge(doc, plate, g.InCol, f.U, g.H, g.Tan);
            if (g.Cut && !Place.CutByPlane(doc, plate, g.Low(g.Face(0), 0) + c.Up * U.Ft(g.He / 2), -c.N, c.Up, false))
                Flow.Warnings.Add("Fin plate: Revit did not cut the end parallel to the column face, cut it by hand.");
            double ceil = rib?.Up == true ? double.MaxValue : Ceiling(c, p, g);
            if (Corner(g, c, ceil) > 0.5 && !Place.CutByPlane(doc, plate, c.Pc + c.Up * U.Ft(ceil) + g.Nv * U.Ft(g.Zin + tp / 2), c.Up, g.Ux, false))
                Flow.Warnings.Add("Fin plate: Revit did not cut the corner under the cap plate, cut it by hand.");
            if (Tube == 2 && !BeamColumnAnalysis.CutColumn(doc, c, plate, "through plate", false))
            {
                // the column family cannot be cut (Pavel 2026-12-21): the plate passes through the walls, slots are shown on the drawing.
                // The self test accepts exactly this overlap (both walls x tp x H).
                rec.State["pen"] = Ids.Value(plate.Id).ToString();
                rec.State.Set("penMax", 2 * c.ColFaceTf * tp * g.He * 1.05 + 50);
                Flow.Warnings.Add("Slots in the tube walls for the through plate are not modelled (the column family cannot be cut): cut them per drawing.");
            }

            foreach (var b in g.Bolts)
                rec.Parts.Add(Place.Bolt(doc, plate, b + g.Nv * U.Ft(tp), g.Nv, f.V, d, p.D("grip"), p.D("boltL")).Id);

            if (p.B("welds"))
            {
                int kf = p.I("kf"); bool site = p.S("weldType") == "Site";
                try
                {
                    // fillet welds on both plate faces along the column edge. Square beam or round column: hosted on the plate.
                    // Beam at an angle in plan: acute side - right triangle inside the corner (root moved along the plate so it does
                    // not cut into the column); obtuse side - hosted on the column face at the plate end.
                    // sloped beam: the weld stops short where a plate edge turns away from it (the leg would stand past the edge)
                    double lo = Math.Max(0, kf * g.Tan), hi = Math.Max(0, -kf * g.Tan), wl = g.He - lo - hi; var Up = c.Up;
var legs = new List<(double from, double len)> { (lo, wl) };   // from the lower end of the plate edge; with a slot over a stiffener one weld above and one below it
                    if (rib != null) { legs = rib.WebWelds(kf * g.Tan); RibWelds(doc, c, g, rib, plate, tp, kf, site, rec); }
                    double Len(double x, double from, double most) => Math.Min(most, WeldTop(c, g, ceil, x) - from);   // below the level cut under a cap plate
                    foreach (var (z, n) in new[] { (0.0, -g.Nv), (tp, g.Nv) })
                    {
                        if (ButtWeb && z == 0) continue;
                        // through plate: the same welds at the far wall, legs pointing away from the tube
                        if (Tube == 2) rec.Parts.Add(Place.Weld(doc, plate, g.Low(g.X0 - c.ColDepthN, z) + Up * U.Ft(hi), Up, n, -g.Ux, Len(g.X0 - c.ColDepthN, hi, wl), kf, site).Id);
                        foreach (var (from, most) in legs)
                        {
                            var root = g.Low(g.Face(z), z) + Up * U.Ft(from); double len = Len(g.Face(z), from, most);
                            if (c.Round)
                            {
                                // plate beside the tube axis (channel): toward the axis the tube bulges out past the plate edge, so the
                                // weld starts there at the highest tube point under its leg
                                double aF = U.Mm((root - c.ColAxisPt).DotProduct(c.ColA)), aT = aF + kf * n.DotProduct(c.ColA);
                                double top = aF * aT <= 0 ? 0 : Math.Min(BeamColumnAnalysis.TubeDepth(c, aF), BeamColumnAnalysis.TubeDepth(c, aT));
                                double behind = -U.Mm((root - c.F).DotProduct(c.N)); // weld root behind the tangent plane
                                if (behind > top) root += g.Ux * U.Ft((behind - top) / g.Ux.DotProduct(c.N));
                            }
                            double nN = n.DotProduct(c.N), uN = g.Ux.DotProduct(c.N);
                            if (c.Round || c.SkewDeg < 0.5)
                                rec.Parts.Add(Place.Weld(doc, plate, root, Up, n, g.Ux, len, kf, site).Id);
                            else if (nN < 0)
                                rec.Parts.Add(Place.Weld(doc, plate, root + g.Ux * U.Ft(-kf * nN / uN), Up, n, g.Ux, len, kf, site).Id);
                            else
                            {
                                var rootF = root - g.Ux * ((root - c.F).DotProduct(c.N) / uN);
                                var along = (n - c.N * nN).Normalize();
                                rec.Parts.Add(Place.Weld(doc, c.Column, rootF, Up, c.N, along, len, kf, site).Id);
                            }
                        }
                    }
                }
                catch (Exception ex) { Log.Write("Welds: " + ex); Flow.Warnings.Add("Welds were not created: " + ex.Message); }
            }
            return plate;
        }

        /// <summary>The stiffeners as they stand in the model. Heights in mm above c.Pc along the column, distances from the column web.</summary>
        sealed class RibCtx
        {
            public bool Up, Dn; public double Lo, Hi, Out;
            /// <summary>Stiffeners that cross the plate, from below: the plate has a slot over them (two close together share one).</summary>
            public List<(RibAt lo, RibAt hi)> Slots = new List<(RibAt, RibAt)>();
            /// <summary>The welds at the column web, from the lower end of the plate edge there: one, or one on each side of a slot.</summary>
            public List<(double from, double len)> WebWelds(double turn)   // turn: the leg times the slope, a weld stops short where a free edge turns away from it
            {
                var l = new List<(double, double)>(); double at = Lo + (Dn ? 20 : Math.Max(0, turn));
                foreach (var (a, b) in Slots) { l.Add((at - Base, a.Lo - 20 - at)); at = b.Hi + 20; }
                l.Add((at - Base, Hi - (Up ? 20 : Math.Max(0, -turn)) - at)); return l;
            }
            /// <summary>Lower end of the plate edge at the web (what Geo.Low gives at x = X0), and the corner cut for the weld of a stiffener to the web.</summary>
            public double Base; public double Snip(bool rib) => rib ? 20 : 0;
            /// <summary>A stiffener that leans across the plate (the main beams are sloped): its face, and how much higher (lower) it is at one plate face than Hi (Lo).</summary>
            public (XYZ p, XYZ n)? UpFace, DnFace;
            /// <summary>How far the stiffener above (below) runs from the plate face at the beam web away from the plate, mm: at a valley another one begins there and rises again.</summary>
            public double UpEnd = double.MaxValue, DnEnd = double.MaxValue, Hi0, Hi1, Lo0, Lo1;
            public double MoreUp => UpFace == null ? 0 : Math.Max(Hi0, Hi1) - Hi; public double MoreDn => DnFace == null ? 0 : Lo - Math.Min(Lo0, Lo1);
            public double HiAt(double z) => UpFace == null ? Hi : z > 0 ? Hi1 : Hi0; public double LoAt(double z) => DnFace == null ? Lo : z > 0 ? Lo1 : Lo0;
        }

        /// <summary>A stiffener in the model where the plate stands: lower and upper face at the inner [0] and outer [1] plate face.</summary>
        sealed class RibAt
        {
            public Element E; public bool Cap; public double[] B = new double[2], T = new double[2]; public XYZ Bn, Tn;
            /// <summary>Outer edge from the column web; how far it runs from the inner plate face away from the plate.</summary>
            public double Out, End;
            public double Lo => Math.Min(B[0], B[1]); public double Hi => Math.Max(T[0], T[1]);
            public bool Leans => Math.Abs(B[0] - B[1]) >= 0.3 || Math.Abs(T[0] - T[1]) >= 0.3;
        }

        /// <summary>R4w: the web plate fills the height between its own two flange plates, which stand on the beam flanges.</summary>
        static RibCtx BetweenPlates(Document doc, BeamColumnCtx c, Geo g)
        {
            double at = U.Mm((c.Pc - g.Pw).DotProduct(c.Up)), reach = c.ColOutstand;
            var r = new RibCtx { Up = true, Dn = true, Lo = at + c.yBot, Hi = at + c.yTop, Out = reach, Base = U.Mm((g.Low(g.X0, 0) - g.Pw).DotProduct(c.Up)) };
            // a stiffener of the main beams that stands in for a flange plate lies a little inside of it: the web plate ends at that stiffener
            const double Near = 60; double top = r.Hi, bot = r.Lo, low = Math.Max(U.Mm((g.Low(g.X0, 0) - g.Pw).DotProduct(c.Up)), U.Mm((g.Low(g.X0 + reach, 0) - g.Pw).DotProduct(c.Up))), high = low + g.He, mid = (low + high) / 2;
            foreach (var (e, _) in Neighbours.Ribs(doc, c.Column.Id))
            {
                var (mn, mx) = GeoUtil.Extents(e, g.Pw, g.Ux, c.Up, g.Nv); if (mn[0] > mx[0]) continue;
                double lo = U.Mm(mn[1]), hi = U.Mm(mx[1]);
                if (hi - lo > 45 || U.Mm(mx[0]) < reach * 0.6 || U.Mm(mn[0]) > reach * 0.4 || U.Mm(mn[2]) > 0 || U.Mm(mx[2]) < 0) continue;   // upright, inclined or on the other side of the web
                // also one further inside, when the main beams are shallower: above or below the bolted part (Pavel's model 2026-12-24)
                if (lo < r.Hi - 0.5 && (hi > top - Near || lo > mid)) { r.Hi = lo; Neighbours.Claim(e); }
                else if (hi > r.Lo + 0.5 && (lo < bot + Near || hi < mid)) { r.Lo = hi; Neighbours.Claim(e); }
            }
            return r;
        }

        /// <summary>Finds the stiffeners (or the cap plate) of other connections above and below the plate; they are claimed, so that this connection is
        /// rebuilt when they go. Null: none, the plate is built on its own.</summary>
        static RibCtx InModel(Document doc, BeamColumnCtx c, Geo g, double tp)
        {
            var o = g.Pw; var r = new RibCtx { Out = c.ColOutstand };
            double H(XYZ q) => U.Mm((q - o).DotProduct(c.Up));
            double reach = c.ColOutstand, a0 = H(g.Low(g.X0, 0)), a1 = H(g.Low(g.X0 + reach, 0)), lo = Math.Min(a0, a1), hi = Math.Max(a0, a1) + g.He;
            r.Base = a0; r.Lo = a0; r.Hi = a0 + g.He;   // a free end follows the edge of the bolted part
            var all = new List<RibAt>();
            foreach (var (e, _) in Neighbours.Ribs(doc, c.Column.Id))
            {
                var (mn, mx) = GeoUtil.Extents(e, o, g.Ux, c.Up, g.Nv);
                if (mn[0] > mx[0] || U.Mm(mx[0]) < reach * 0.6 || U.Mm(mn[0]) > reach * 0.4 || U.Mm(mn[2]) > 0 || U.Mm(mx[2]) < 0) continue;   // other side of the web, or not across the plate
                // heights of its two faces where the plate stands (a stiffener or a cap plate may follow the slope of the main beams)
                var at = new RibAt { E = e, Cap = Neighbours.IsCap(e), Out = U.Mm(mx[0]), End = Math.Max(0, -U.Mm(mn[2])) };
                foreach (var pf in GeoUtil.Solids(e).SelectMany(s => s.Faces.Cast<Face>()).OfType<PlanarFace>())
                {
                    double nu = pf.FaceNormal.DotProduct(c.Up); if (Math.Abs(nu) < 0.8) continue;
                    double Y(double v) => U.Mm((pf.Origin - o - g.Ux * U.Ft(reach / 2) - g.Nv * U.Ft(v)).DotProduct(pf.FaceNormal) / nu);
                    if (nu > 0) { at.T = new[] { Y(0), Y(tp) }; at.Tn = pf.FaceNormal; } else { at.B = new[] { Y(0), Y(tp) }; at.Bn = pf.FaceNormal; }
                }
                if (at.Tn != null && at.Bn != null) all.Add(at);
            }
            if (!(Split(lo, hi, all, q => (q.Lo, q.Hi, q.Cap)) is var (dn, slots, up))) return null;
            (XYZ, XYZ)? Face(double[] y, XYZ n) => Math.Abs(y[0] - y[1]) < 0.3 ? null : ((XYZ, XYZ)?)(o + g.Ux * U.Ft(reach / 2) + c.Up * U.Ft(y[0]), -n);
            if (up != null) { r.Up = true; r.UpEnd = up.End; r.Hi = up.Lo; r.Hi0 = up.B[0]; r.Hi1 = up.B[1]; r.UpFace = Face(up.B, up.Bn); r.Out = Math.Min(r.Out, up.Out); Neighbours.Claim(up.E); }
            if (dn != null) { r.Dn = true; r.DnEnd = dn.End; r.Lo = dn.Hi; r.Lo0 = dn.T[0]; r.Lo1 = dn.T[1]; r.DnFace = Face(dn.T, dn.Tn); r.Out = Math.Min(r.Out, dn.Out); Neighbours.Claim(dn.E); }
            r.Slots = slots; foreach (var (a, b) in slots) { Neighbours.Claim(a.E); Neighbours.Claim(b.E); }
            return r;
        }

        /// <summary>The plate from stiffener to stiffener between the column flanges, cut back to the height of the bolted part outside them.</summary>
        static FamilyInstance Tall(Document doc, BeamColumnCtx c, Geo g, RibCtx r, double tp, ParamSet p, ConnectionRecord rec)
        {
            double rLo = r.Lo - (r.DnFace == null ? 0 : r.MoreDn + 1), rHi = r.Hi + (r.UpFace == null ? 0 : r.MoreUp + 1);   // a leaning stiffener: a little higher, the edge is cut along it
            bool free = !r.Up || !r.Dn;   // one end is not at a stiffener: that end takes the rounding, outward, and lies in one line with the bolted part
            double H = r.UpFace != null || r.DnFace != null || free ? Math.Ceiling(rHi - rLo - 0.01) : Math.Floor(rHi - rLo + 0.01), rest = (rHi - rLo - H) / 2, y0 = rLo + (free ? r.Dn && r.DnFace == null || !r.Dn && r.UpFace != null ? 0 : 2 * rest : r.UpFace != null ? r.DnFace != null ? rest : 0 : r.DnFace != null ? 2 * rest : rest);
            XYZ At(double x, double y) => g.Pw + g.Ux * U.Ft(x) + c.Up * U.Ft(y);
            double X(XYZ q) => U.Mm((q - g.Pw).DotProduct(g.Ux)); double Y(XYZ q) => U.Mm((q - g.Pw).DotProduct(c.Up));
            var far = new[] { g.F.P(g.W, 0, 0), g.F.P(g.W, g.H, 0) }; double W = Math.Ceiling(far.Max(X) - g.X0 - 0.01);
            var al = g.F.U; var up = g.F.V; double cs = al.DotProduct(g.Ux);
            XYZ Edge(double v, double x) { var q = g.F.P(0, v, 0); return q + al * U.Ft((x - X(q)) / cs); }   // on the edge of the bolted part
            // a sloped plate may leave the space between the stiffeners outside the flanges; a free end follows the slope as far as the web
            bool sloped = Math.Abs(g.Tan) > 1e-6, loEdge = sloped && !r.Dn, hiEdge = sloped && !r.Up;
            double yLo = loEdge ? Math.Floor(Math.Min(Y(Edge(0, g.X0)), far.Min(Y))) : far.Min(Y) > y0 - 1 ? y0 : Math.Floor(far.Min(Y));
            double yHi = hiEdge ? Math.Ceiling(Math.Max(Y(Edge(g.H, g.X0)), far.Max(Y))) : far.Max(Y) < y0 + H + 1 ? y0 + H : Math.Ceiling(far.Max(Y));
            var f = new LocalFrame { O = At(g.X0, yLo), U = g.Ux, V = c.Up, N = g.Nv };
            var plate = Place.Plate(doc, c.Beam, f, W, yHi - yLo, tp, g.Bolts[g.Bolts.Count / 2]);
            rec.Parts.Add(plate.Id); doc.Regenerate();
            double xN = Math.Min((r.Slots.Count > 0 ? Math.Max(r.Out, r.Slots.Max(q => Math.Max(q.lo.Out, q.hi.Out))) : r.Out) + 5, X(g.Pend) - 5);
            // outside the flanges: parallel to the beam, at the height of the bolted part; inside: at the stiffeners
            void Cut(XYZ q, XYZ n, XYZ dir, string what) { if (!Place.CutByPlane(doc, plate, q + g.Nv * U.Ft(tp / 2), n, dir, true)) Flow.Warnings.Add($"Fin plate: Revit did not cut the {what} outside the column flanges, cut it by hand."); }
            void Free(XYZ q, XYZ n, string what) { if (!Place.CutByPlane(doc, plate, q + g.Nv * U.Ft(tp / 2), n, al, false)) Flow.Warnings.Add($"Fin plate: Revit did not cut the {what} outside the column flanges, cut it by hand."); }
            var top = Edge(g.H, xN); var bot = Edge(0, xN); double xE = W + g.X0;
            if (hiEdge) Free(top, up, "upper corner"); else if (yHi - Math.Min(Y(top), Y(Edge(g.H, xE))) > 1) Cut(top, up, al, "upper corner");
            if (loEdge) Free(bot, -up, "lower corner"); else if (Math.Max(Y(bot), Y(Edge(0, xE))) - yLo > 1) Cut(bot, -up, al, "lower corner");
            if (!hiEdge && yHi > y0 + H + 0.5) Cut(At(xN, y0 + H), c.Up, -g.Ux, "part above the stiffener");
            if (!loEdge && yLo < y0 - 0.5) Cut(At(xN, y0), -c.Up, -g.Ux, "part below the stiffener");
            // along a leaning stiffener; outside the flanges only where the bolted part goes past it by more than a sliver
            foreach (var (face, past, what) in new[] { (r.UpFace, Math.Max(Y(top), Y(Edge(g.H, xE))) - r.Hi, "upper edge along the stiffener"), (r.DnFace, r.Lo - Math.Min(Y(bot), Y(Edge(0, xE))), "lower edge along the stiffener") })
                if (face is ValueTuple<XYZ, XYZ> q && !(past > 5 ? Place.CutByPlane(doc, plate, q.Item1, q.Item2, g.Ux, false) : Place.CutByPlane(doc, plate, q.Item1 + g.Ux * U.Ft(xN - c.ColOutstand / 2), q.Item2, -g.Ux, true))) Flow.Warnings.Add($"Fin plate: Revit did not cut the {what}, cut it by hand.");
            // corner cuts for the welds of the stiffeners to the web
            if (r.Up && yHi <= y0 + H + 0.5) Place.Chamfer(doc, plate, At(g.X0, yHi), g.Ux, r.Snip(r.Up), r.Snip(r.Up));
            if (r.Dn && yLo >= y0 - 0.5) Place.Chamfer(doc, plate, At(g.X0, yLo), g.Ux, r.Snip(r.Dn), r.Snip(r.Dn));
            // the same corner below (above) a step: a cut across it, the plate family only cuts its outer corners
            void Snip(double y, int s) { var n = (c.Up * s - g.Ux).Normalize(); var dir = (-g.Ux - c.Up * s).Normalize(); if (!Place.CutByPlane(doc, plate, At(g.X0 + 20, y) + g.Nv * U.Ft(tp / 2), n, dir, true)) Log.Write("Corner of the stepped plate not cut"); }
            if (r.Up && yHi > y0 + H + 0.5) Snip(r.UpFace == null ? y0 + H : r.Hi, 1);
            if (r.Dn && yLo < y0 - 0.5) Snip(r.DnFace == null ? y0 : r.Lo, -1);
            foreach (var (a, b) in r.Slots)
            {
                // from the lower face of the (lower) stiffener to the upper face of the (upper) one, square to it when it leans across the plate
                var n = -a.Bn; double h = Math.Max(1, new[] { 0, 1 }.Max(k => (b.T[k] - a.B[k]) * n.DotProduct(c.Up)));
                if (!Place.CutSlot(doc, plate, At(xN, a.B[0]), n, -g.Ux, xN - g.X0, h)) Flow.Warnings.Add("Fin plate: Revit did not cut the slot over the column stiffener, cut it by hand.");
                Snip(a.Lo, 1); Snip(b.Hi, -1);
            }
            Log.Write($"Fin plate between stiffeners: {U.F(H)} high at the web, {r.Slots.Count} slots, {U.F(W)} long, notch at {U.F(xN)}");
            return plate;
        }

        static void RibWelds(Document doc, BeamColumnCtx c, Geo g, RibCtx r, FamilyInstance plate, double tp, int kf, bool site, ConnectionRecord rec)
        {
            double x0 = g.X0 + 20, most = U.Mm((g.Pend - g.Pw).DotProduct(g.Ux)) - 8;
            // top: the weld lies under the stiffener. y0, y1: its face at the two plate faces; end: how far it runs away from the plate
            void Along(bool top, double y0, double y1, bool leans, double end, double o)
            {
                foreach (var (z, n) in new[] { (0.0, -g.Nv), (tp, g.Nv) })
                {
                    // where the stiffener leans toward the weld, the weld moves off it with the tip of its leg
                    double y = z > 0 ? y1 : y0, more = (leans ? y1 - y0 : 0) / tp * (z > 0 ? kf : -Math.Min(kf, end));
                    y += top ? Math.Min(0, more) : Math.Max(0, more);
                    rec.Parts.Add(Place.Weld(doc, plate, g.Pw + g.Ux * U.Ft(x0) + c.Up * U.Ft(y) + g.Nv * U.Ft(z), g.Ux, n, top ? -c.Up : c.Up, Math.Min(o, most) - x0 - 2, kf, site).Id);
                }
            }
            if (r.Up) Along(true, r.HiAt(0), r.HiAt(tp), r.UpFace != null, r.UpEnd, r.Out);
            if (r.Dn) Along(false, r.LoAt(0), r.LoAt(tp), r.DnFace != null, r.DnEnd, r.Out);
            foreach (var (a, b) in r.Slots) { Along(true, a.B[0], a.B[1], a.Leans, a.End, a.Out); Along(false, b.T[0], b.T[1], b.Leans, b.End, b.Out); }
        }

        public void Restore(Document doc, ConnectionRecord rec)
        {
            if (Tube == 2) BeamColumnAnalysis.UncutColumn(doc, rec);
            BeamColumnAnalysis.RestoreBeam(doc, rec);
        }
    }

    /// <summary>H1: fin plate welded to the wall of a square/rectangular tube column, beam web bolted (pinned).</summary>
    public class FinPlateToTube : FinPlate
    {
        public FinPlateToTube() : base(false) { }
        protected override int Tube => 1;
        public override string Kind => "BeamColumn.FinPlateTube";
        public override string Title => "Fin plate to square tube";
        public override string Description => "Pinned. Plate welded to the tube wall, beam web bolted to it. Local bending of the tube wall to be checked.";
        public override Sketch Preview => Sketch.SquareTubeBeam(120).Rect(110, 86, 50, 48, Sketch.Plate, true).Solid(110, 86, 4, 48, Sketch.Ink)
            .Dot(140, 96, 5, Sketch.Bolt).Dot(140, 110, 5, Sketch.Bolt).Dot(140, 124, 5, Sketch.Bolt);
    }

    /// <summary>H2: fin plate passing through slots in both tube walls, welded to both walls on both sides (pinned).</summary>
    public class FinPlateThroughTube : FinPlate
    {
        public FinPlateThroughTube() : base(false) { }
        protected override int Tube => 2;
        public override string Kind => "BeamColumn.FinPlateThrough";
        public override string Title => "Through fin plate (square tube)";
        public override string Description => "Pinned. Plate passes through slots in both tube walls and is welded to both walls; beam web bolted to it.";
        public override Sketch Preview => Sketch.SquareTubeBeam(120).Rect(34, 86, 126, 48, Sketch.Plate, true).Solid(110, 86, 4, 48, Sketch.Ink).Solid(36, 86, 4, 48, Sketch.Ink)
            .Dot(140, 96, 5, Sketch.Bolt).Dot(140, 110, 5, Sketch.Bolt).Dot(140, 124, 5, Sketch.Bolt);
    }
}
