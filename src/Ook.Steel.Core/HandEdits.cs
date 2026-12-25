using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Corrections that the user makes by hand on the parts of a built connection (Pavel 2026-12-24): moved, turned, resized, deleted or copied parts.
    /// Every build stores where its parts stand; the difference to the present state is the correction. It is kept in the frame of the column, so
    /// it can be repeated on another connection of the same type: the parts are made in the same order everywhere.
    /// </summary>
    public static class HandEdits
    {
        /// <summary>State keys: the parts as they were built; the corrections that the user has accepted.</summary>
        public const string BuiltKey = "fp0", HandKey = "hand";
        const double MoveTol = 0.3, TurnTol = 0.1, ValueTol = 0.0005;    // mm, degrees, internal units (0.15 mm)
        /// <summary>A copied part counts as added to the connection when it stands this close to one of its parts, mm.</summary>
        const double NearMm = 1000;
        /// <summary>How exactly the parts of two connections of one type stand at the same place, mm.</summary>
        const double PlaceTol = 3;

        /// <summary>One part: k = its place in the building order; for an added part, the part it is a copy of.</summary>
        public class Edit
        {
            public int K; public bool Added, Deleted, Mirrored;
            /// <summary>Shift in mm and turn (axis times degrees), in the frame of the column.</summary>
            public XYZ Move = XYZ.Zero, Turn = XYZ.Zero;
            /// <summary>Where the part was built, mm from the middle of all parts, in the frame of the column: finds the same part in another connection.</summary>
            public XYZ At = XYZ.Zero;
            public long Type;
            public SortedDictionary<string, double> Values = new SortedDictionary<string, double>(StringComparer.Ordinal);
            public bool Any => Added || Deleted || Mirrored || Moved || Type != 0 || Values.Count > 0;
            public bool Moved => Move.GetLength() > MoveTol || Turn.GetLength() > TurnTol;
        }

        /// <summary>The corrections of one connection; Count: how many parts it was built of.</summary>
        public class Set
        {
            public int Count; public List<Edit> Edits = new List<Edit>();
            public bool Any => Edits.Count > 0;

            /// <summary>The same corrections seen in a frame that is turned by deg about the column.</summary>
            public Set Rotated(double deg) => new Set
            {
                Count = Count,
                Edits = Edits.Select(e => new Edit { K = e.K, Added = e.Added, Deleted = e.Deleted, Mirrored = e.Mirrored, Type = e.Type, Values = e.Values, Move = Spin(e.Move, deg), Turn = Spin(e.Turn, deg), At = Spin(e.At, deg) }).ToList()
            };

            public string Serialize()
            {
                if (!Any) return "";
                string V(XYZ v) => N(v.X) + "," + N(v.Y) + "," + N(v.Z);
                return "#" + Count + "|" + string.Join("|", Edits.Select(e => string.Join(":", new[] { (e.Added ? "+" : "") + e.K, e.Deleted ? "D" : e.Mirrored ? "X" : "", V(e.Move), V(e.Turn), e.Type.ToString(CultureInfo.InvariantCulture),
                    string.Join("^", e.Values.Select(kv => Uri.EscapeDataString(kv.Key) + "~" + N(kv.Value))), V(e.At) })));
            }

            public static Set Parse(string s)
            {
                var res = new Set(); if (string.IsNullOrEmpty(s) || s[0] != '#') return res;
                var all = s.Split('|'); int.TryParse(all[0].Substring(1), out res.Count);
                XYZ V(string t) { var a = t.Split(','); return new XYZ(D(a[0]), D(a[1]), D(a[2])); }
                foreach (var t in all.Skip(1))
                {
                    var a = t.Split(':'); if (a.Length < 7) continue;
                    var e = new Edit { Added = a[0].StartsWith("+", StringComparison.Ordinal), K = int.Parse(a[0].TrimStart('+'), CultureInfo.InvariantCulture), Deleted = a[1] == "D", Mirrored = a[1] == "X", Move = V(a[2]), Turn = V(a[3]), Type = long.Parse(a[4], CultureInfo.InvariantCulture), At = V(a[6]) };
                    foreach (var v in a[5].Split(new[] { '^' }, StringSplitOptions.RemoveEmptyEntries)) { int i = v.IndexOf('~'); e.Values[Uri.UnescapeDataString(v.Substring(0, i))] = D(v.Substring(i + 1)); }
                    res.Edits.Add(e);
                }
                return res;
            }

            /// <summary>Equal within what can be seen in the model.</summary>
            public bool Same(Set o)
            {
                if (Edits.Count != o.Edits.Count) return false; if (!Any) return true;
                if (Count != o.Count) return false;
                var left = o.Edits.ToList();
                foreach (var e in Edits)
                {
                    int i = left.FindIndex(x => x.Added == e.Added && x.Deleted == e.Deleted && x.Mirrored == e.Mirrored && (e.Added || x.At.DistanceTo(e.At) < PlaceTol) && x.Type == e.Type && (e.Added ? (x.At + x.Move).DistanceTo(e.At + e.Move) : x.Move.DistanceTo(e.Move)) < 1 && x.Turn.DistanceTo(e.Turn) < 0.3
                        && x.Values.Count == e.Values.Count && e.Values.All(kv => x.Values.TryGetValue(kv.Key, out var v) && Math.Abs(v - kv.Value) < 0.002));
                    if (i < 0) return false; left.RemoveAt(i);
                }
                return true;
            }
        }

        static string N(double v) { var s = Math.Round(v, 6).ToString("0.######", CultureInfo.InvariantCulture); return s == "-0" ? "0" : s; }
        static double D(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        static XYZ Spin(XYZ v, double deg) { double a = deg * Math.PI / 180, c = Math.Cos(a), s = Math.Sin(a); return new XYZ(v.X * c - v.Y * s, v.X * s + v.Y * c, v.Z); }

        // ---------------- frames and poses ----------------
        /// <summary>Frame of a column: Z along it (upwards), X along a main direction of its section, origin on its axis.</summary>
        internal static Transform Frame(Element column)
        {
            var z = Section.AxisOf(column, out var o, out _); if (z.Z < -0.01 || Math.Abs(z.Z) <= 0.01 && z.X + z.Y < 0) z = -z;
            var x = XYZ.BasisX;
            if (column is FamilyInstance fi) { var t = fi.GetTransform(); x = new[] { t.BasisX, t.BasisY, t.BasisZ }.First(b => Math.Abs(b.Normalize().DotProduct(z)) < 0.7); }
            x = (x - z * x.DotProduct(z)).Normalize();
            var res = Transform.Identity; res.Origin = o; res.BasisX = x; res.BasisY = z.CrossProduct(x).Normalize(); res.BasisZ = z; return res;
        }

        class Pose
        {
            public ElementId Id; public long Type; public XYZ O, X, Y; public bool Flip; public SortedDictionary<string, double> Values = new SortedDictionary<string, double>(StringComparer.Ordinal);
            public XYZ Z => X.CrossProduct(Y);
        }

        static Pose PoseOf(Element e)
        {
            var p = new Pose { Id = e.Id, Type = Ids.Value(e.GetTypeId()), X = XYZ.BasisX, Y = XYZ.BasisY };
            if (e is FamilyInstance fi)
            {
                var t = fi.GetTransform(); p.O = t.Origin; p.X = t.BasisX.Normalize(); p.Y = t.BasisY.Normalize(); p.Flip = t.BasisX.CrossProduct(t.BasisY).DotProduct(t.BasisZ) < 0;
                // sizes and ticks of the family; Revit's own parameters (offsets, phases, marks) and our marks do not count
                foreach (Parameter q in fi.Parameters)
                {
                    if (Ids.Value(q.Id) <= 0 || q.IsReadOnly || q.Definition.Name.StartsWith("Ook ", StringComparison.Ordinal)) continue;
                    if (q.IsShared && (q.GUID == ShopParams.MetresGuid || q.GUID == ShopParams.LengthGuid && !Probe.IsPlate(fi))) continue;   // written for the schedules
                    if (q.StorageType == StorageType.Double)
                    {
                        var what = q.Definition.GetDataType(); if (what == SpecTypeId.Length || what == SpecTypeId.Angle) p.Values[q.Definition.Name] = q.AsDouble();
                    }
                    else if (q.StorageType == StorageType.Integer && !q.IsShared) p.Values[q.Definition.Name] = q.AsInteger();
                }
                // parts drawn along a line (angles, weld lines): the line can be made longer
                if (fi.Location is LocationCurve lc && lc.Curve is Line line) { p.O = line.GetEndPoint(0); p.Values[LineKey] = line.Length; }
            }
            else if (e.get_BoundingBox(null) is BoundingBoxXYZ bb) p.O = (bb.Min + bb.Max) / 2;
            else p.O = XYZ.Zero;
            return p;
        }

        const string LineKey = "@line";

        /// <summary>Middle of all parts as they were built.</summary>
        static XYZ Middle(List<Pose> built) => built.Aggregate(XYZ.Zero, (s, p) => s + p.O) / built.Count;
        static XYZ Local(Transform frame, XYZ v) { var d = frame.Inverse.OfVector(v); return new XYZ(U.Mm(d.X), U.Mm(d.Y), U.Mm(d.Z)); }

        /// <summary>Middle of a member's location line: tells whether the member was moved as a whole.</summary>
        static XYZ Anchor(Element m) => m?.Location is LocationCurve lc ? lc.Curve.Evaluate(0.5, true) : m?.Location is LocationPoint lp ? lp.Point : XYZ.Zero;

        static string Sections(Document doc, ConnectionRecord rec) => string.Join(",", rec.Members.Select(m => doc.GetElement(m) is Element e ? Ids.Value(e.GetTypeId()).ToString(CultureInfo.InvariantCulture) : "0"));
        /// <summary>A member has got another section since the build: parts that stand on its faces have moved with them, that is no correction by hand.</summary>
        static bool OtherSection(Document doc, ConnectionRecord rec)
        {
            var b = rec.State.S(BuiltKey).Split('|').Select(x => x.Split(':')).FirstOrDefault(a => a[0] == "B");
            return b != null && b.Length > 2 && b[2] != Sections(doc, rec);
        }

        /// <summary>Stores how the parts stand after a build (inside its transaction).</summary>
        internal static void Stamp(Document doc, ConnectionRecord rec)
        {
            rec.State.Remove(HandKey); rec.State.Remove(BuiltKey);
            try
            {
                doc.Regenerate();
                string V(XYZ v) => N(v.X) + "," + N(v.Y) + "," + N(v.Z);
                var f = Frame(doc.GetElement(rec.Members[0]));
                var l = new List<string> { "F:" + V(f.Origin) + ":" + V(f.BasisX) + ":" + V(f.BasisY), "B:" + V(Anchor(doc.GetElement(rec.Members.Last()))) + ":" + Sections(doc, rec) };
                foreach (var id in rec.Parts.Distinct())
                {
                    var e = doc.GetElement(id); if (e == null || rec.Members.Contains(id)) continue;
                    var p = PoseOf(e);
                    l.Add(string.Join(":", Ids.Value(id).ToString(CultureInfo.InvariantCulture), p.Type.ToString(CultureInfo.InvariantCulture), V(p.O), V(p.X), V(p.Y), p.Flip ? "1" : "0", string.Join("^", p.Values.Select(kv => Uri.EscapeDataString(kv.Key) + "~" + N(kv.Value)))));
                }
                rec.State[BuiltKey] = string.Join("|", l);
            }
            catch (Exception ex) { Log.Write("Hand edits, stamp: " + ex); }   // without it only the notice of hand corrections is missing
        }

        /// <summary>The stored places as they are for a copy of the connection that stands elsewhere.</summary>
        internal static string MovedStamp(string stamp, Transform x, Func<ElementId, ElementId> other)
        {
            XYZ P(string t) { var a = t.Split(','); return new XYZ(D(a[0]), D(a[1]), D(a[2])); }
            string V(XYZ v) => N(v.X) + "," + N(v.Y) + "," + N(v.Z);
            return string.Join("|", stamp.Split('|').Select(part =>
            {
                var a = part.Split(':');
                if (a[0] == "F") { a[1] = V(x.OfPoint(P(a[1]))); a[2] = V(x.OfVector(P(a[2]))); a[3] = V(x.OfVector(P(a[3]))); }
                else if (a[0] == "B") a[1] = V(x.OfPoint(P(a[1])));
                else if (a.Length > 4) { a[0] = Ids.Value(other(Ids.Make(long.Parse(a[0], CultureInfo.InvariantCulture)))).ToString(CultureInfo.InvariantCulture); a[2] = V(x.OfPoint(P(a[2]))); a[3] = V(x.OfVector(P(a[3]))); a[4] = V(x.OfVector(P(a[4]))); }
                return string.Join(":", a);
            }));
        }

        static bool Read(ConnectionRecord rec, out Transform frame, out XYZ beam, out List<Pose> built)
        {
            frame = null; beam = null; built = new List<Pose>();
            var s = rec.State.S(BuiltKey); if (s == "") return false;
            XYZ V(string t) { var a = t.Split(','); return new XYZ(D(a[0]), D(a[1]), D(a[2])); }
            foreach (var part in s.Split('|'))
            {
                var a = part.Split(':');
                if (a[0] == "F") { frame = Transform.Identity; frame.Origin = V(a[1]); frame.BasisX = V(a[2]); frame.BasisY = V(a[3]); frame.BasisZ = frame.BasisX.CrossProduct(frame.BasisY); continue; }
                if (a[0] == "B") { beam = V(a[1]); continue; }
                var p = new Pose { Id = Ids.Make(long.Parse(a[0], CultureInfo.InvariantCulture)), Type = long.Parse(a[1], CultureInfo.InvariantCulture), O = V(a[2]), X = V(a[3]), Y = V(a[4]), Flip = a[5] == "1" };
                foreach (var v in a[6].Split(new[] { '^' }, StringSplitOptions.RemoveEmptyEntries)) { int i = v.IndexOf('~'); p.Values[Uri.UnescapeDataString(v.Substring(0, i))] = D(v.Substring(i + 1)); }
                built.Add(p);
            }
            return frame != null && beam != null && built.Count > 0;
        }

        /// <summary>Turn from one orientation to another as axis times degrees.</summary>
        static XYZ TurnOf(Pose from, Pose to)
        {
            XYZ[] a = { from.X, from.Y, from.Z }, b = { to.X, to.Y, to.Z };
            double M(int i, int j) => Enumerable.Range(0, 3).Sum(k => b[k][i] * a[k][j]);
            double cos = Math.Max(-1, Math.Min(1, (M(0, 0) + M(1, 1) + M(2, 2) - 1) / 2)), ang = Math.Acos(cos) * 180 / Math.PI;
            if (ang < TurnTol / 2) return XYZ.Zero;
            var ax = new XYZ(M(2, 1) - M(1, 2), M(0, 2) - M(2, 0), M(1, 0) - M(0, 1));
            if (ang > 179)
            {
                // half a turn: the axis is the longest column of R + 1
                ax = Enumerable.Range(0, 3).Select(j => new XYZ(M(0, j) + (j == 0 ? 1 : 0), M(1, j) + (j == 1 ? 1 : 0), M(2, j) + (j == 2 ? 1 : 0))).OrderByDescending(v => v.GetLength()).First();
                var first = new[] { ax.Z, ax.X, ax.Y }.First(c => Math.Abs(c) > 0.3 * ax.GetLength() / 2); if (first < 0) ax = -ax;   // one sign for both senses
            }
            return ax.Normalize() * ang;
        }

        static Pose Moved(Pose p, Transform t) => new Pose { Id = p.Id, Type = p.Type, O = t.OfPoint(p.O), X = t.OfVector(p.X), Y = t.OfVector(p.Y), Flip = p.Flip, Values = p.Values };

        static Edit Compare(Pose was, Pose now, Transform frame, int k)
        {
            var e = new Edit { K = k, Mirrored = was.Flip != now.Flip };
            var inv = frame.Inverse; e.Move = Local(frame, now.O - was.O); if (e.Move.GetLength() <= MoveTol) e.Move = XYZ.Zero;
            var r = TurnOf(was, now); e.Turn = r.GetLength() <= TurnTol ? XYZ.Zero : inv.OfVector(r);
            if (was.Type != now.Type) e.Type = now.Type;
            foreach (var kv in now.Values) if (was.Values.TryGetValue(kv.Key, out var v) && Math.Abs(v - kv.Value) > ValueTol) e.Values[kv.Key] = kv.Value;
            return e;
        }

        /// <summary>What was changed by hand since the build; null for a connection built before this was stored, or without its members.</summary>
        public static Set Diff(Document doc, ConnectionRecord rec)
        {
            var column = rec.Members.Count > 0 ? doc.GetElement(rec.Members[0]) : null; var last = rec.Members.Count > 0 ? doc.GetElement(rec.Members.Last()) : null;
            if (column == null || last == null || !Read(rec, out var was, out var beam, out var built)) return null;
            if (OtherSection(doc, rec)) return Accepted(rec);
            var now = Frame(column); var poses = built.Select(p => doc.GetElement(p.Id) is Element e ? PoseOf(e) : null).ToList();
            // the parts may have followed the column or the beam: that is no correction; the reading with the fewest changed parts counts
            var readings = new[] { Transform.Identity, now.Multiply(was.Inverse), Transform.CreateTranslation(Anchor(last) - beam) };
            (List<Edit> edits, Transform t) best = (null, null);
            foreach (var t in readings)
            {
                var l = new List<Edit>();
                for (int k = 0; k < built.Count; k++) l.Add(poses[k] == null ? new Edit { K = k, Deleted = true } : Compare(Moved(built[k], t), poses[k], now, k));
                l = l.Where(e => e.Any).ToList();
                if (best.edits == null || l.Count < best.edits.Count) best = (l, t);
                if (l.Count == 0) break;
            }
            var res = new Set { Count = built.Count, Edits = best.edits };
            foreach (var id in Extra(doc, rec, built))
            {
                var p = PoseOf(doc.GetElement(id)); int k = SourceOf(built, p); if (k < 0) continue;
                var e = Compare(Moved(built[k], best.t), p, now, k); e.Added = true; res.Edits.Add(e);
            }
            var mid = Middle(built); foreach (var e in res.Edits) e.At = Local(was, built[e.K].O - mid);
            return res;
        }

        /// <summary>The part that an added one repeats: the same type (else the same family is not known here), the most equal sizes, the nearest.</summary>
        static int SourceOf(List<Pose> built, Pose p)
        {
            var same = Enumerable.Range(0, built.Count).Where(k => built[k].Type == p.Type).ToList();
            if (same.Count == 0) same = Enumerable.Range(0, built.Count).Where(k => p.Values.Count > 0 && p.Values.Keys.SequenceEqual(built[k].Values.Keys)).ToList();
            return same.Count == 0 ? -1 : same.OrderBy(k => p.Values.Count(kv => !built[k].Values.TryGetValue(kv.Key, out var v) || Math.Abs(v - kv.Value) > ValueTol)).ThenBy(k => Math.Round(built[k].O.DistanceTo(p.O), 2)).First();
        }

        /// <summary>Parts that joined the connection after its build: accepted ones, and copies of single parts beside it.</summary>
        static List<ElementId> Extra(Document doc, ConnectionRecord rec, List<Pose> built)
        {
            var known = new HashSet<ElementId>(built.Select(p => p.Id)); known.UnionWith(rec.Members);
            var res = rec.Parts.Where(id => !known.Contains(id)).ToList();
            if (rec.Copies.Count > 0 && !IsWhole(rec))
                res.AddRange(rec.Copies.Where(id => doc.GetElement(id) is FamilyInstance fi && built.Any(p => p.O.DistanceTo(fi.GetTransform().Origin) < U.Ft(NearMm))));
            return res.Where(id => doc.GetElement(id) is FamilyInstance).Distinct().ToList();
        }

        /// <summary>The copies are a whole connection (Revit's Copy on everything), not single parts added to this one.</summary>
        static bool IsWhole(ConnectionRecord rec) => rec.Copies.Count >= Math.Max(3, rec.Parts.Count / 2);

        /// <summary>Is this element of the connection's id a part of it (built, or added beside it by hand)? False: it belongs to a copy.</summary>
        internal static bool IsPart(Document doc, ConnectionRecord rec, ElementId id) =>
            rec.Parts.Contains(id) || rec.Copies.Contains(id) && Read(rec, out _, out _, out var built) && Extra(doc, rec, built).Contains(id);

        public static Set Accepted(ConnectionRecord rec) => Set.Parse(rec.State.S(HandKey));

        /// <summary>Corrected by hand since the last build or the last "finished".</summary>
        public static bool Pending(Document doc, ConnectionRecord rec)
        {
            try { var d = Diff(doc, rec); return d != null && !d.Same(Accepted(rec)); }
            catch (Exception ex) { Log.Write("Hand edits: " + ex.Message); return false; }
        }

        /// <summary>Right after a build nothing can have been changed by hand: a part that does not stand where it was built has slid on its host when Revit
        /// finished the change. It goes back (own transaction).</summary>
        internal static void PutBack(Document doc, ConnectionRecord rec)
        {
            try
            {
                if (!Read(rec, out _, out _, out var built)) return;
                var off = built.Select(p => (p, e: doc.GetElement(p.Id) as FamilyInstance)).Where(x => x.e != null).Select(x => (x.e, way: x.p.O - PoseOf(x.e).O)).Where(x => x.way.GetLength() > U.Ft(MoveTol)).ToList();
                if (off.Count == 0) return;
                Log.Write($"After the build {off.Count} part(s) stand elsewhere, up to {U.F(U.Mm(off.Max(x => x.way.GetLength())))} mm: put back");
                using (var t = new Transaction(doc, "Ook: parts to their places"))
                {
                    Flow.Begin(t);
                    foreach (var (e, _) in off)
                    {
                        // a part on a plate that has just been moved has gone with it
                        doc.Regenerate(); var way = built.First(p => p.Id == e.Id).O - PoseOf(e).O; if (way.GetLength() > U.Ft(MoveTol)) ElementTransformUtils.MoveElement(doc, e.Id, way);
                    }
                    Flow.Commit(t);
                }
                double left = off.Max(x => U.Mm((built.First(p => p.Id == x.e.Id).O - PoseOf(x.e).O).GetLength())); if (left > 1) { Log.Write($"Still {U.F(left)} mm off"); Flow.Warnings.Add("Revit has moved parts of this connection along the member: look at them and rebuild the connection."); }
            }
            catch (Exception ex) { Log.Write("Parts to their places: " + ex); }
        }

        /// <summary>A plate was deleted by hand: its welds (Pavel 2026-12-24) and bolts (2026-12-25) go with it. One belongs to it when it stands at the
        /// deleted plate and no longer joins two parts: a bolt through three parts stays when one of them is deleted.</summary>
        internal static void DropLoose(Document doc, ConnectionRecord rec)
        {
            if (!Read(rec, out _, out _, out var built)) return;
            double Size(Pose p) { var l = p.Values.Values.Where(v => v > U.Ft(20)).OrderByDescending(v => v).Take(2).ToList(); return l.Count == 0 ? U.Ft(200) : Math.Sqrt(l.Sum(v => v * v)); }
            var names = Accepted(rec).Edits.Where(e => e.Deleted).Select(e => e.K).ToList();   // deleted earlier, settled then
            var gone = built.Where((p, k) => doc.GetElement(p.Id) == null && !names.Contains(k) && (!(doc.GetElement(Ids.Make(p.Type)) is FamilySymbol s) || !WeldName(s))).ToList();
            if (gone.Count == 0) return;
            var left = rec.Members.Concat(rec.Parts).Select(doc.GetElement).Where(e => e != null && !Probe.IsBolt(e) && !Probe.IsWeld(e)).Select(e => e.Id).Distinct().ToList(); var drop = new List<ElementId>();
            foreach (var w in rec.Parts.Select(doc.GetElement).Where(e => e != null && Probe.IsWeld(e)).OfType<FamilyInstance>())
            {
                var o = w.GetTransform().Origin; if (!gone.Any(p => p.O.DistanceTo(o) < Size(p) + U.Ft(30))) continue;
                bool host = w.Host != null && left.Contains(w.Host.Id);
                if (!host || Marks.Other(doc, w, left.Where(i => i != w.Host.Id).ToList()) == null) drop.Add(w.Id);
            }
            int welds = drop.Count;
            // a bolt cuts its hole in every part it passes: that tells what it joins
            foreach (var b in rec.Parts.Select(doc.GetElement).OfType<FamilyInstance>().Where(e => Families.FamilyService.HoleBolts.Contains(e.Symbol.FamilyName)))
            {
                var o = b.GetTransform().Origin; if (!gone.Any(p => p.O.DistanceTo(o) < Size(p) + U.Ft(30))) continue;
                if (InstanceVoidCutUtils.GetElementsBeingCut(b).Count(i => doc.GetElement(i) != null) < 2) drop.Add(b.Id);
            }
            if (drop.Count == 0) return;
            doc.Delete(drop); rec.Parts = rec.Parts.Where(id => !drop.Contains(id)).ToList(); Log.Write($"Hand edits: {welds} weld(s) and {drop.Count - welds} bolt(s) of deleted plates removed");
        }
        static bool WeldName(FamilySymbol s) => s.FamilyName.IndexOf("Weld", StringComparison.OrdinalIgnoreCase) >= 0 || s.FamilyName.IndexOf("Bolt", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>Takes the present state of the parts as wanted (inside a transaction).</summary>
        internal static void Accept(Document doc, ConnectionRecord rec)
        {
            if (!Read(rec, out _, out _, out var built)) return;
            rec.Parts = rec.Parts.Concat(Extra(doc, rec, built)).Distinct().Where(id => doc.GetElement(id) != null).ToList();
            if (rec.Parts.All(rec.Members.Contains)) throw new NothingLeftException();
            foreach (var n in BoltHoles.Cut(doc, rec)) Log.Write("Hand edits: " + n);   // bolts that were added
            rec.Copies.Clear();
            rec.State[HandKey] = Diff(doc, rec).Serialize();
            // deleted parts are wanted now; the status is taken again from the parts as they stand
            rec.State[Status.PartsKey] = rec.Parts.Count.ToString(CultureInfo.InvariantCulture);
            try { doc.Regenerate(); Status.Store(doc, rec, Status.Recheck(doc, rec)); } catch (Exception ex) { Log.Write("Hand edits, status: " + ex); }
            ConnectionStore.Save(doc, rec, doc.GetElement(rec.Parts.First(id => !rec.Members.Contains(id))));
        }

        /// <summary>Repeats corrections on a connection as it was built (inside a transaction; the caller rolls back when this throws).</summary>
        internal static void Apply(Document doc, ConnectionRecord rec, Set set)
        {
            if (!set.Any) return;
            if (!Read(rec, out _, out _, out var built) || built.Count != set.Count) throw new OokException("The connection here is made of other parts, the corrections made by hand do not fit it.");
            if (set.Edits.Any(e => e.Mirrored)) throw new OokException("A part was mirrored by hand: this cannot be repeated at other places.");
            doc.Regenerate();
            var frame = Frame(doc.GetElement(rec.Members[0])); var start = built.Select(p => doc.GetElement(p.Id) is Element e ? PoseOf(e) : null).ToList();
            if (start.Any(p => p == null)) throw new OokException("A part of this connection is missing.");
            // the same part is the one at the same place: connections turned about the column may be made in another order
            var mid = Middle(built); var at = built.Select(p => Local(frame, p.O - mid)).ToList(); var used = new HashSet<int>();
            int Find(Edit e)
            {
                bool Fits(int k) => at[k].DistanceTo(e.At) < PlaceTol && (e.Added || !used.Contains(k));
                int k0 = Fits(e.K) ? e.K : Enumerable.Range(0, at.Count).Where(Fits).DefaultIfEmpty(-1).First();
                if (k0 < 0) throw new OokException("The connection here is made of other parts, the corrections made by hand do not fit it.");
                if (!e.Added) used.Add(k0); return k0;
            }
            var gone = new List<ElementId>();
            foreach (var e in set.Edits.OrderByDescending(e => e.Added).ThenBy(e => e.K))
            {
                var from = start[Find(e)]; var el = doc.GetElement(from.Id);
                if (e.Deleted) { gone.Add(from.Id); continue; }
                var shift = frame.OfVector(new XYZ(U.Ft(e.Move.X), U.Ft(e.Move.Y), U.Ft(e.Move.Z)));
                if (e.Added)
                {
                    var made = ElementTransformUtils.CopyElement(doc, from.Id, shift); doc.Regenerate();
                    el = made.Select(doc.GetElement).OfType<FamilyInstance>().FirstOrDefault(x => x.GetTypeId() == doc.GetElement(from.Id).GetTypeId()) ?? throw new OokException("Revit did not copy a part that was added by hand.");
                    rec.Parts.Add(el.Id);
                }
                if (e.Type != 0) { var t = Ids.Make(e.Type); if (doc.GetElement(t) == null) throw new OokException("The type of a part that was changed by hand is no longer in the project."); el.ChangeTypeId(t); }
                foreach (var kv in e.Values.Where(v => v.Key != LineKey))
                {
                    var q = el.LookupParameter(kv.Key); if (q == null || q.IsReadOnly) throw new OokException("A size that was changed by hand cannot be set here.");
                    if (q.StorageType == StorageType.Integer) q.Set((int)Math.Round(kv.Value)); else q.Set(kv.Value);
                }
                doc.Regenerate();
                var goal = from.O + shift; var way = goal - PoseOf(el).O;
                if (way.GetLength() > U.Ft(MoveTol / 2)) { ElementTransformUtils.MoveElement(doc, el.Id, way); doc.Regenerate(); }
                if (e.Turn.GetLength() > TurnTol)
                {
                    var ax = frame.OfVector(e.Turn).Normalize();
                    ElementTransformUtils.RotateElement(doc, el.Id, Line.CreateUnbound(goal, ax), e.Turn.GetLength() * Math.PI / 180); doc.Regenerate();
                }
                if (e.Values.TryGetValue(LineKey, out var len) && el.Location is LocationCurve lc && lc.Curve is Line ln) { lc.Curve = Line.CreateBound(ln.GetEndPoint(0), ln.GetEndPoint(0) + ln.Direction * len); doc.Regenerate(); }
            }
            if (gone.Count > 0) doc.Delete(gone.Where(id => doc.GetElement(id) != null).ToList());
            doc.Regenerate();
            rec.Parts = rec.Parts.Where(id => doc.GetElement(id) != null).ToList();
            Accept(doc, rec);
            // Revit may leave a hosted part where it was without a word
            if (!Accepted(rec).Same(set)) { Log.Write("Hand edits wanted " + set.Serialize() + "\n got " + rec.State.S(HandKey)); throw new OokException("Revit did not repeat the corrections made by hand exactly at this place."); }
        }

        /// <summary>"2 moved, 1 deleted" for the questions.</summary>
        public static string Describe(IEnumerable<Set> sets)
        {
            var all = sets.Where(s => s != null).SelectMany(s => s.Edits).ToList(); var l = new List<string>();
            void Say(string what, int n) { if (n > 0) l.Add(Lang.T(what) + ": " + n); }
            Say("parts moved or turned", all.Count(e => !e.Added && !e.Deleted && (e.Moved || e.Mirrored)));
            Say("parts resized", all.Count(e => !e.Added && !e.Deleted && !e.Moved && !e.Mirrored));
            Say("parts deleted", all.Count(e => e.Deleted)); Say("parts added", all.Count(e => e.Added));
            return string.Join(", ", l);
        }
    }
}
