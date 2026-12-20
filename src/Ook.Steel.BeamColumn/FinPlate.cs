using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Structure;
using Ook.Steel.Core;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;
using Sketch = Ook.Steel.Core.UI.Sketch;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Geometry context of a beam framing into a column.</summary>
    public class BeamColumnCtx
    {
        public Element Column, Beam;
        public Section Col, Bm;
        public int End;             // beam end at the column (0 or 1)
        public XYZ EndPt, O;        // beam end point; O = outward unit vector of the beam toward the column
        public XYZ Pc;              // beam location line at the column face
        public XYZ V, Right;        // up (beam depth direction) and right (looking toward the column)
        public bool ToFlange;
        public double ColFaceTf;    // thickness of the column plate the connection is welded to (mm)
        public XYZ ColA;            // column direction in the face plane, perpendicular to the column axis (W for a flange, D for the web)
        public double ColAMin, ColAMax, BeamLineOnColA; // usable flat zone of the face along ColA and the beam line position (mm)
        public double ColFlangeInLo, ColFlangeInHi;     // web connection: inner faces of the column flanges along ColA (mm)
        public double ColOutstand;  // web connection: flange tips measured from the web face (mm)
        public double ColR;         // column root radius (mm)
        // beam section in mm, relative to beam location line, along V
        public double hb, tw, tfTop, tfBot, r, yTop, yBot;
        public double WebPos(XYZ n) => U.Mm(n.DotProduct(Bm.W) > 0 ? Bm.Web2 : -Bm.Web1);
        public Dictionary<int, (double e, double m, double h)> BoltDims = new Dictionary<int, (double, double, double)>();
        public List<int> BoltSizes = new List<int>();
    }

    public static class BeamColumnAnalysis
    {
        public static BeamColumnCtx Analyze(Document doc, IList<Element> members)
        {
            var col = members[0]; var beam = members[1];
            if (!(beam.Location is LocationCurve lc) || !(lc.Curve is Line line)) throw new OokException("The beam must be straight.");
            var c = new BeamColumnCtx { Column = col, Beam = beam };
            c.Col = Section.Read(col);
            c.Bm = Section.Read(beam);
            Log.Write($"Column {Ids.Value(col.Id)}: {c.Col}; Beam {Ids.Value(beam.Id)}: {c.Bm}");

            double Dist(XYZ p) { var d = p - c.Col.Origin; return (d - c.Col.Axis * d.DotProduct(c.Col.Axis)).GetLength(); }
            var e0 = line.GetEndPoint(0); var e1 = line.GetEndPoint(1);
            c.End = Dist(e0) <= Dist(e1) ? 0 : 1;
            c.EndPt = c.End == 0 ? e0 : e1;
            c.O = (c.EndPt - (c.End == 0 ? e1 : e0)).Normalize();

            if (Math.Abs(c.O.DotProduct(c.Col.Axis)) > Math.Sin(Math.PI / 180))
                throw new OokException("The beam must be perpendicular to the column (within 1°).");
            if (GeoUtil.Parallel(c.O, c.Col.D, Math.Cos(Math.PI / 180))) c.ToFlange = true;
            else if (GeoUtil.Parallel(c.O, c.Col.W, Math.Cos(Math.PI / 180))) c.ToFlange = false;
            else throw new OokException("The beam must be parallel to the column flanges or web (skewed connections are not supported yet).");

            var nF = -c.O;
            XYZ F;
            c.ColR = U.Mm(c.Col.R);
            if (c.ToFlange)
            {
                double pos = nF.DotProduct(c.Col.D) > 0 ? c.Col.DMax : c.Col.DMin;
                F = c.Col.Origin + c.Col.D * pos;
                c.ColFaceTf = U.Mm(c.Col.FlangeT(nF.DotProduct(c.Col.D) > 0 ? c.Col.D : -c.Col.D));
                c.ColA = c.Col.W;
                c.ColAMin = U.Mm(c.Col.WMin); c.ColAMax = U.Mm(c.Col.WMax);
            }
            else
            {
                bool plus = nF.DotProduct(c.Col.W) > 0;
                F = c.Col.Origin + c.Col.W * (plus ? c.Col.Web2 : c.Col.Web1);
                c.ColFaceTf = U.Mm(c.Col.Tw);
                c.ColA = c.Col.D;
                c.ColFlangeInLo = U.Mm(c.Col.DMin + c.Col.TfMin); c.ColFlangeInHi = U.Mm(c.Col.DMax - c.Col.TfMax);
                c.ColAMin = c.ColFlangeInLo + c.ColR; c.ColAMax = c.ColFlangeInHi - c.ColR;
                c.ColOutstand = U.Mm(plus ? c.Col.WMax - c.Col.Web2 : c.Col.Web1 - c.Col.WMin);
            }
            c.Pc = c.EndPt + c.O * (F - c.EndPt).DotProduct(c.O);
            if ((c.Pc - c.EndPt).DotProduct(c.O) > U.Ft(1000))
                throw new OokException("The beam end is more than 1 m away from the column face.");
            c.BeamLineOnColA = U.Mm((c.Pc - c.Col.Origin).DotProduct(c.ColA));

            c.V = c.Bm.D; // points up
            c.Right = c.O.CrossProduct(c.V).Normalize();
            c.hb = U.Mm(c.Bm.H); c.tw = U.Mm(c.Bm.Tw); c.r = U.Mm(c.Bm.R);
            c.yTop = U.Mm(c.Bm.Outer(c.V)); c.yBot = -U.Mm(c.Bm.Outer(-c.V));
            c.tfTop = U.Mm(c.Bm.FlangeT(c.V)); c.tfBot = U.Mm(c.Bm.FlangeT(-c.V));

            var bf = FamilyService.Find(doc, FamilyService.BoltNames);
            c.BoltSizes = FamilyService.BoltSizes(doc);
            if (bf != null)
                foreach (var s in FamilyService.Symbols(bf))
                {
                    var d = FamilyService.TypeLength(s, "d"); if (!d.HasValue) continue;
                    int dm = (int)Math.Round(U.Mm(d.Value));
                    c.BoltDims[dm] = (U.Mm(FamilyService.TypeLength(s, "e") ?? U.Ft(1.8 * dm)), U.Mm(FamilyService.TypeLength(s, "m") ?? U.Ft(0.8 * dm)), U.Mm(FamilyService.TypeLength(s, "h") ?? U.Ft(0.2 * dm)));
                }
            foreach (var kv in FamilyService.Iso)
                if (!c.BoltDims.ContainsKey(kv.Key)) c.BoltDims[kv.Key] = (kv.Value.e, kv.Value.m, kv.Value.h);
            return c;
        }

        static Parameter ExtParam(FamilyInstance fi, int end) =>
            fi.get_Parameter(end == 0 ? BuiltInParameter.START_EXTENSION : BuiltInParameter.END_EXTENSION);

        /// <summary>Shortens the beam so its end is 'gap' from the column face. The beam keeps its axis and slope:
        /// we use the end extension parameter, or (if Revit keeps it read-only) move the end of the location line along the axis.</summary>
        public static void TrimBeam(Document doc, BeamColumnCtx c, double gapMm, ConnectionRecord rec)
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
            if (StructuralFramingUtils.IsJoinAllowedAtEnd(fi, c.End)) { StructuralFramingUtils.DisallowJoinAtEnd(fi, c.End); doc.Regenerate(); }
            p = ExtParam(fi, c.End);
            var ext = (c.Pc - c.EndPt).DotProduct(c.O) - U.Ft(gapMm);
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

        public static void RestoreBeam(Document doc, ConnectionRecord rec)
        {
            if (!rec.State.ContainsKey("end") || rec.Members.Count < 2) return;
            if (!(doc.GetElement(rec.Members[1]) is FamilyInstance fi)) return;
            int end = rec.State.I("end");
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
        }

        public static int BoltD(ParamSet p) => int.TryParse(p.S("bolt", "M16").TrimStart('M', 'М'), out var d) ? d : 16;
        public static double Pitch(int d) => d <= 10 ? 1.5 : d <= 12 ? 1.75 : d <= 16 ? 2 : d <= 22 ? 2.5 : d <= 27 ? 3 : 3.5;
        public static (double e, double m, double h) Dims(BeamColumnCtx c, int d) => c.BoltDims.TryGetValue(d, out var bd) ? bd : (1.8 * d, 0.8 * d, 0.2 * d);
        public static List<string> SizeOptions(BeamColumnCtx c) => (c.BoltSizes.Count > 0 ? c.BoltSizes : new List<int> { 12, 16, 20, 24 }).Select(x => "M" + x).ToList();
        /// <summary>Beam web centre measured from the beam location line along c.Right (mm).</summary>
        public static double WebCenterRight(BeamColumnCtx c) => U.Mm(c.Bm.WebCenter) * c.Right.DotProduct(c.Bm.W);
        /// <summary>Beam flange clearance to the inner faces of the column flanges when the beam end sits between them (web connections), mm.</summary>
        public static double BeamFlangeClearance(BeamColumnCtx c)
        {
            double sR = c.Right.DotProduct(c.ColA);
            double b1 = c.BeamLineOnColA + sR * U.Mm(c.Bm.Outer(c.Right)), b2 = c.BeamLineOnColA - sR * U.Mm(c.Bm.Outer(-c.Right));
            return Math.Min(Math.Min(b1, b2) - c.ColFlangeInLo, c.ColFlangeInHi - Math.Max(b1, b2));
        }

        /// <summary>Next standard bolt length (ISO 4014 series) not shorter than the required length.</summary>
        public static double NominalBoltLength(double req)
        {
            double[] series = { 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80, 90, 100, 110, 120, 130, 140, 150, 160, 180, 200, 220, 240, 260, 280, 300 };
            foreach (var x in series) if (x >= req - 1e-6) return x;
            return Math.Ceiling(req / 20) * 20;
        }

        public static int HoleClearance(int d) => d <= 14 ? 1 : d <= 24 ? 2 : 3; // EN 1090-2 normal holes
        public static readonly double[] Thicknesses = { 6, 8, 10, 12, 14, 16, 18, 20, 22, 25, 28, 30, 32, 36, 40 };
        public static int DefaultBolt(double hb, List<int> avail)
        {
            int d = hb <= 180 ? 12 : hb <= 300 ? 16 : hb <= 500 ? 20 : 24;
            if (avail.Count == 0 || avail.Contains(d)) return d;
            return avail.OrderBy(x => Math.Abs(x - d)).First();
        }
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
    public abstract class FinPlate : IConnectionType
    {
        protected readonly bool Web;
        protected FinPlate(bool web) { Web = web; }
        public abstract string Kind { get; }
        public abstract string Title { get; }
        public abstract string Description { get; }
        public abstract Sketch Preview { get; }
        public IList<(string, BuiltInCategory)> MemberPrompts => new List<(string, BuiltInCategory)>
        { ("Select the column", BuiltInCategory.OST_StructuralColumns), ("Select the beam", BuiltInCategory.OST_StructuralFraming) };

        public object Analyze(Document doc, IList<Element> members)
        {
            var c = BeamColumnAnalysis.Analyze(doc, members);
            if (Web && c.ToFlange) throw new OokException("The beam frames into the column flange: use 'Fin plate to column flange'.");
            if (!Web && !c.ToFlange) throw new OokException("The beam frames into the column web: use 'Fin plate to column web'.");
            return c;
        }

        public ParamSet Defaults(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx; var p = new ParamSet();
            int d = BeamColumnAnalysis.DefaultBolt(c.hb, c.BoltSizes);
            double d0 = d + BeamColumnAnalysis.HoleClearance(d);
            double e = U.Ceil5(2 * d0), pitch = U.Ceil5(3 * d0);
            double tp = BeamColumnAnalysis.Thicknesses.Where(t => t <= 0.5 * d + 1e-9).DefaultIfEmpty(6).Max();
            double clear = c.hb - c.tfTop - c.tfBot - 2 * c.r;
            int nmax = (int)Math.Floor((clear - 2 * e) / pitch) + 1;
            int ntarget = (int)Math.Ceiling((0.6 * c.hb - 2 * e) / pitch - 1e-9) + 1;
            int n = Math.Max(2, Math.Min(nmax, ntarget));
            double H = 2 * e + (n - 1) * pitch;
            p["bolt"] = "M" + d; p.Set("rows", n); p.Set("p1", pitch); p.Set("e1", e); p.Set("eb", e); p.Set("e2", e);
            p.Set("gap", Web ? U.Ceil5(c.ColOutstand + 10) : 10); p["tp"] = U.F(tp); p.Set("top", Math.Round((c.hb - H) / 2 * 2) / 2);
            p["side"] = "Right"; p.Set("welds", true); p.Set("kf", Math.Max(5, Math.Ceiling(0.8 * tp - 1e-9))); p["weldType"] = "Shop";
            Evaluate(ctx, p);
            return p;
        }

        public List<FieldDef> Fields(Document doc, object ctx)
        {
            var c = (BeamColumnCtx)ctx;
            var sizes = (c.BoltSizes.Count > 0 ? c.BoltSizes : new List<int> { 12, 16, 20, 24 }).Select(x => "M" + x).ToList();
            return new List<FieldDef>
            {
                new FieldDef("Members", "info_members", "Column / beam", FieldKind.Info),
                new FieldDef("Bolts", "bolt", "Bolt size", FieldKind.Choice) { Options = sizes },
                new FieldDef("Bolts", "rows", "Number of bolt rows", FieldKind.Number, ""),
                new FieldDef("Bolts", "p1", "Bolt pitch p1"),
                new FieldDef("Bolts", "e1", "Plate end distance e1 (top/bottom)"),
                new FieldDef("Bolts", "eb", "Bolt to beam end"),
                new FieldDef("Bolts", "e2", "Bolt to plate edge e2"),
                new FieldDef("Bolts", "info_boltL", "Bolt length", FieldKind.Info),
                new FieldDef("Plate", "tp", "Plate thickness", FieldKind.Choice) { Options = BeamColumnAnalysis.Thicknesses.Select(U.F).ToList() },
                new FieldDef("Plate", "top", "Plate top below beam top"),
                new FieldDef("Plate", "side", "Plate side of the web (looking at the column)", FieldKind.Choice) { Options = new List<string> { "Right", "Left" } },
                new FieldDef("Plate", "gap", "Gap beam end to column"),
                new FieldDef("Plate", "info_plate", "Plate t × height × width", FieldKind.Info),
                new FieldDef("Welds", "welds", "Build welds", FieldKind.Bool),
                new FieldDef("Welds", "kf", "Weld leg (both sides of the plate)"),
                new FieldDef("Welds", "weldType", "Weld type", FieldKind.Choice) { Options = new List<string> { "Shop", "Site" } },
            };
        }

        static int BoltD(ParamSet p) => BeamColumnAnalysis.BoltD(p);

        public List<Check> Evaluate(object ctx, ParamSet p)
        {
            var c = (BeamColumnCtx)ctx; var L = new List<Check>();
            int d = BoltD(p); double d0 = d + BeamColumnAnalysis.HoleClearance(d);
            int n = p.I("rows"); double p1 = p.D("p1"), e1 = p.D("e1"), eb = p.D("eb"), e2 = p.D("e2"), gap = p.D("gap"), tp = p.D("tp"), top = p.D("top"), kf = p.D("kf");
            double H = 2 * e1 + (n - 1) * p1, W = gap + eb + e2;
            var dims = c.BoltDims.TryGetValue(d, out var bd) ? bd : (1.8 * d, 0.8 * d, 0.2 * d);
            double nut = dims.Item1 / 2;
            double grip = tp + c.tw, boltL = BeamColumnAnalysis.NominalBoltLength(grip + dims.Item3 + dims.Item2 + 2 * Pitch(d));
            p["info_members"] = $"{Ids.Value(c.Column.Id)} / {Ids.Value(c.Beam.Id)}\nbeam h={U.F(c.hb)}, tw={U.F(c.tw)}";
            p["info_plate"] = $"{U.F(tp)} × {U.F(H)} × {U.F(W)}";
            p["info_boltL"] = $"{U.F(boltL)} (grip {U.F(grip)})";
            p.Set("H", H); p.Set("W", W); p.Set("boltL", boltL); p.Set("grip", Math.Round(grip, 2));

            if (!c.BoltSizes.Contains(d) && c.BoltSizes.Count > 0) L.Add(new Check(Severity.Error, $"Bolt family has no M{d}."));
            L.Add(Check.Rule(n >= 2, Severity.Error, $"At least 2 bolts (now {n})"));
            L.Add(Check.Rule(e1 >= 1.2 * d0, Severity.Error, $"e1 = {U.F(e1)} ≥ 1.2·d0 = {U.F(1.2 * d0)} (EN 1993-1-8 Tab. 3.3)"));
            L.Add(Check.Rule(e2 >= 1.2 * d0, Severity.Error, $"e2 = {U.F(e2)} ≥ 1.2·d0 = {U.F(1.2 * d0)}"));
            L.Add(Check.Rule(eb >= 1.2 * d0, Severity.Error, $"Bolt to beam end {U.F(eb)} ≥ 1.2·d0 = {U.F(1.2 * d0)}"));
            if (n >= 2) L.Add(Check.Rule(p1 >= 2.2 * d0, Severity.Error, $"p1 = {U.F(p1)} ≥ 2.2·d0 = {U.F(2.2 * d0)}"));
            double tmin = Math.Min(tp, c.tw);
            L.Add(Check.Rule(Math.Max(e1, e2) <= 4 * tp + 40, Severity.Warning, $"Plate edge distances ≤ 4t + 40 = {U.F(4 * tp + 40)}"));
            L.Add(Check.Rule(eb <= 4 * c.tw + 40, Severity.Warning, $"Beam end distance ≤ 4tw + 40 = {U.F(4 * c.tw + 40)}"));
            if (n >= 2) L.Add(Check.Rule(p1 <= Math.Min(14 * tmin, 200), Severity.Warning, $"p1 ≤ min(14t; 200) = {U.F(Math.Min(14 * tmin, 200))}"));
            L.Add(Check.Rule(tp <= 0.5 * d + 1e-9, Severity.Warning, $"Plate t = {U.F(tp)} ≤ 0.5d = {U.F(0.5 * d)} (rotation capacity of a pinned joint)"));
            L.Add(Check.Rule(H >= 0.6 * c.hb - 1e-9, Severity.Warning, $"Plate height {U.F(H)} ≥ 0.6·h = {U.F(0.6 * c.hb)} (torsional restraint)"));

            double topInner = c.hb - c.tfTop - c.r, plateTop = c.hb - top, plateBot = plateTop - H, botInner = c.tfBot + c.r; // from beam bottom
            L.Add(Check.Rule(top >= c.tfTop + c.r - 1e-9, Severity.Error, $"Plate top clears top flange and root radius (≥ {U.F(c.tfTop + c.r)} below beam top)"));
            L.Add(Check.Rule(plateBot >= botInner - 1e-9, Severity.Error, $"Plate bottom clears bottom flange and root radius (plate bottom {U.F(plateBot)} ≥ {U.F(botInner)} above beam bottom)"));
            double bTop = plateTop - e1, bBot = plateTop - e1 - (n - 1) * p1;
            L.Add(Check.Rule(topInner - bTop >= nut, Severity.Warning, $"Nut/head clears top flange root: {U.F(topInner - bTop)} ≥ {U.F(nut)}"));
            L.Add(Check.Rule(bBot - botInner >= nut, Severity.Warning, $"Nut/head clears bottom flange root: {U.F(bBot - botInner)} ≥ {U.F(nut)}"));

            // plate on the column flange
            var side = p.S("side") == "Left" ? -1 : 1;
            var nvec = c.Right * side;
            double zin = c.WebPos(nvec);
            double sgn = nvec.DotProduct(c.ColA); // ±1, no units
            double w1 = c.BeamLineOnColA + sgn * zin, w2 = c.BeamLineOnColA + sgn * (zin + tp);
            double margin = p.B("welds") ? kf : 0;
            double lo = Math.Min(w1, w2) - margin, hi = Math.Max(w1, w2) + margin;
            double room = Math.Min(lo - c.ColAMin, c.ColAMax - hi);
            L.Add(Check.Rule(room >= -1e-6, Severity.Error, Web
                ? $"Plate{(margin > 0 ? " + welds" : "")} on the flat part of the column web (clear of root radii): free {U.F(room)} ≥ 0"
                : $"Plate{(margin > 0 ? " + welds" : "")} within the column flange width {U.F(c.ColAMax - c.ColAMin)}: free edge {U.F(room)} ≥ 0"));

            if (Web)
            {
                double sR = c.Right.DotProduct(c.ColA); // ±1
                double b1 = c.BeamLineOnColA + sR * U.Mm(c.Bm.Outer(c.Right)), b2 = c.BeamLineOnColA - sR * U.Mm(c.Bm.Outer(-c.Right));
                double clr = Math.Min(Math.Min(b1, b2) - c.ColFlangeInLo, c.ColFlangeInHi - Math.Max(b1, b2));
                if (gap < c.ColOutstand)
                {
                    L.Add(Check.Rule(clr >= 0, Severity.Error, $"Beam end enters between the column flanges: beam flange clearance {U.F(clr)} ≥ 0 (otherwise increase the gap to {U.F(U.Ceil5(c.ColOutstand + 10))} or cope the beam)"));
                    if (clr >= 0) L.Add(Check.Rule(clr >= 5, Severity.Warning, $"Beam flange to column flange clearance {U.F(clr)} ≥ 5 (erection)"));
                    if (clr >= 0 && gap < c.ColR) L.Add(Check.Rule(clr >= c.ColR, Severity.Warning, $"Beam flange corner clears the column root radius r = {U.F(c.ColR)}"));
                    double access = gap + eb - c.ColOutstand;
                    L.Add(Check.Rule(access >= nut + 10, Severity.Warning, $"Bolts outside the column flanges for tightening: {U.F(access)} ≥ {U.F(nut + 10)} (SCI P358: use an extended plate)"));
                }
                else L.Add(Check.Rule(gap >= c.ColOutstand + 5, Severity.Warning, $"Beam end clears the column flange tips: gap {U.F(gap)} ≥ {U.F(c.ColOutstand + 5)}"));
            }
            double z = gap + eb;
            L.Add(Check.Rule(z <= tp / 0.15 + 1e-9, Severity.Warning, $"Bolt line from the weld z = {U.F(z)} ≤ tp / 0.15 = {U.F(tp / 0.15)}; longer plates need a lateral-torsional buckling check (SCI P358)"));

            if (p.B("welds"))
            {
                double a = 0.7 * kf;
                L.Add(Check.Rule(kf >= WeldFamily.MinLeg && kf <= WeldFamily.MaxLeg && Math.Abs(kf - Math.Round(kf)) < 1e-9, Severity.Error, $"Weld leg is a whole number {WeldFamily.MinLeg}…{WeldFamily.MaxLeg} mm"));
                L.Add(Check.Rule(a >= 3 - 1e-9, Severity.Error, $"Weld throat a = 0.7·kf = {U.F(a)} ≥ 3 mm (EN 1993-1-8 4.5.2)"));
                double tminW = Math.Min(tp, c.ColFaceTf);
                L.Add(Check.Rule(kf <= 1.2 * tminW + 1e-9, Severity.Error, $"kf = {U.F(kf)} ≤ 1.2·t min = {U.F(1.2 * tminW)} (DBN V.2.6-198)"));
                L.Add(Check.Rule(H >= Math.Max(30, 6 * a), Severity.Error, $"Weld length {U.F(H)} ≥ max(30; 6a) = {U.F(Math.Max(30, 6 * a))}"));
                L.Add(Check.Rule(kf < gap, Severity.Warning, $"Weld leg {U.F(kf)} < gap {U.F(gap)} (weld next to the beam web must not hit the beam end)"));
                L.Add(Check.Rule(gap + eb - nut >= kf + 2, Severity.Warning, "Nut/head clears the weld at the column face"));
                L.Add(new Check(Severity.Info, "Minimum leg by DBN table (thicker element) is not checked yet"));
            }
            return L;
        }

        static double Pitch(int d) => BeamColumnAnalysis.Pitch(d);

        public void Prepare(Document doc, ParamSet p)
        {
            if (p.B("welds")) WeldFamily.Ensure(doc);
            using (var t = new Transaction(doc, "Load Ook families"))
            {
                t.Start(); FamilyService.EnsurePlate(doc); FamilyService.EnsureBolts(doc); t.Commit();
            }
        }

        public Element Build(Document doc, object ctx, ParamSet p, ConnectionRecord rec)
        {
            var c = (BeamColumnCtx)ctx;
            Evaluate(c, p);
            int d = BoltD(p); int n = p.I("rows");
            double p1 = p.D("p1"), e1 = p.D("e1"), eb = p.D("eb"), gap = p.D("gap"), tp = p.D("tp"), top = p.D("top"), H = p.D("H"), W = p.D("W");

            BeamColumnAnalysis.TrimBeam(doc, c, gap, rec);

            var side = p.S("side") == "Left" ? -1 : 1;
            var nvec = (c.Right * side).Normalize();
            double zin = c.WebPos(nvec);
            double yPlateBot = c.yTop - top - H;
            var f = new LocalFrame { O = c.Pc + c.V * U.Ft(yPlateBot) + nvec * U.Ft(zin), U = -c.O, V = c.V, N = nvec };
            Log.Write($"Frame O={Log.P(f.O)} U={f.U} V={f.V} N={f.N}");

            var plate = Place.Plate(doc, c.Beam, f, W, H, tp, f.P(gap + eb, H / 2, 0));
            rec.Parts.Add(plate.Id);
            doc.Regenerate();

            for (int i = 0; i < n; i++)
            {
                var pt = f.P(gap + eb, H - e1 - i * p1, tp);
                var b = Place.Bolt(doc, plate, pt, nvec, c.V, d, p.D("grip"), p.D("boltL"));
                rec.Parts.Add(b.Id);
            }

            if (p.B("welds"))
            {
                int kf = p.I("kf"); bool site = p.S("weldType") == "Site";
                var nF = -c.O;
                try
                {
                    rec.Parts.Add(Place.Weld(doc, c.Column, f.P(0, 0, 0), c.V, nF, -nvec, H, kf, site).Id);
                    rec.Parts.Add(Place.Weld(doc, c.Column, f.P(0, 0, tp), c.V, nF, nvec, H, kf, site).Id);
                }
                catch (Exception ex) { Log.Write("Welds: " + ex); Flow.Warnings.Add("Welds were not created: " + ex.Message); }
            }
            return plate;
        }

        public void Restore(Document doc, ConnectionRecord rec) => BeamColumnAnalysis.RestoreBeam(doc, rec);
    }
}
