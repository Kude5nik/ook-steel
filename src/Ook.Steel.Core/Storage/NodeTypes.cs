using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.Core.Storage
{
    /// <summary>
    /// Types of whole nodes (Pavel 2026-12-24): "K2-1", "K2-2", "R6-1", like the types of a Revit family. A type is made by itself when a node with new
    /// sizes is built: the sections of the column and the beams, how the beams meet it, the values of every connection and the corrections made by hand.
    /// Every connection knows its node and the type of the node. A template is only a set of values of one connection type; this is the whole node.
    /// </summary>
    public class NodeType
    {
        /// <summary>One beam seen from the column: angle in plan from the main direction of its section, slope, height above the lowest beam and
        /// offset beside the column axis (of the middle of the section). Thru: the beam runs on over the column. Side: where the back of a channel looks.</summary>
        public class Beam { public long Type; public double Az, Slope, Dz, Off; public bool Thru; public int Side; }
        /// <summary>One connection of the node.</summary>
        public class Slot { public string Kind; public List<Beam> Beams = new List<Beam>(); public ParamSet Values = new ParamSet(); public HandEdits.Set Hand = new HandEdits.Set(); }

        public string Name, Code; public long Column;
        public List<Slot> Slots = new List<Slot>();
        public ElementId StorageId = ElementId.InvalidElementId;
        public bool ByHand => Slots.Any(s => s.Hand.Any);
        public IEnumerable<Beam> Beams => Slots.SelectMany(s => s.Beams);

        static string N(double v) => U.F(Math.Round(v, 2));
        internal string Serialize()
        {
            var p = new ParamSet { ["column"] = Column.ToString(CultureInfo.InvariantCulture), ["n"] = Slots.Count.ToString(CultureInfo.InvariantCulture) };
            for (int i = 0; i < Slots.Count; i++)
            {
                var s = Slots[i]; string k = "s" + i + ".";
                p[k + "kind"] = s.Kind; p[k + "hand"] = s.Hand.Serialize();
                p[k + "beams"] = string.Join("|", s.Beams.Select(b => string.Join(";", b.Type.ToString(CultureInfo.InvariantCulture), N(b.Az), N(b.Slope), N(b.Dz), N(b.Off), b.Thru ? "1" : "0", b.Side.ToString(CultureInfo.InvariantCulture))));
                foreach (var kv in s.Values) p[k + "v." + kv.Key] = kv.Value;
            }
            return p.Serialize();
        }
        internal static NodeType Parse(string name, string code, string data)
        {
            var p = ParamSet.Parse(data); var t = new NodeType { Name = name, Code = code, Column = long.Parse(p.S("column", "0"), CultureInfo.InvariantCulture) };
            double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);
            for (int i = 0; i < p.I("n"); i++)
            {
                string k = "s" + i + "."; var s = new Slot { Kind = p.S(k + "kind"), Hand = HandEdits.Set.Parse(p.S(k + "hand")) };
                foreach (var b in p.S(k + "beams").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(';')))
                    s.Beams.Add(new Beam { Type = long.Parse(b[0], CultureInfo.InvariantCulture), Az = D(b[1]), Slope = D(b[2]), Dz = D(b[3]), Off = D(b[4]), Thru = b[5] == "1", Side = int.Parse(b[6], CultureInfo.InvariantCulture) });
                foreach (var kv in p.Where(kv => kv.Key.StartsWith(k + "v.", StringComparison.Ordinal))) s.Values[kv.Key.Substring(k.Length + 2)] = kv.Value;
                t.Slots.Add(s);
            }
            return t;
        }
    }

    /// <summary>A node in the model: its connections in the order of the type.</summary>
    public class Node
    {
        public string Id, Type; public double Rot; public List<ConnectionRecord> Recs = new List<ConnectionRecord>();
    }

    /// <summary>A type that suits the selected members, and where.</summary>
    public class ReadyType
    {
        public NodeType Type; public int Count; public string Why, Sizes;
        /// <summary>Requirements of the norms that it does not meet here: it was built with "Build anyway".</summary>
        public List<string> Norms = new List<string>();
        /// <summary>For each place: turn of the type about the column (degrees) and the members of every connection, column first.</summary>
        public List<(double rot, List<IList<Element>> members)> Places = new List<(double, List<IList<Element>>)>();
    }

    public static class NodeTypes
    {
        // keys in the values of a connection: they go with it when it is rebuilt
        public const string TypeKey = "_nt", NodeKey = "_node", SlotKey = "_slot", CodeKey = "_code", RotKey = "_rot", InfoKey = "_info";
        static readonly string[] Keys = { TypeKey, NodeKey, SlotKey, CodeKey, RotKey };
        static readonly Guid SchemaGuid = new Guid("c27d5a0e-41b6-4d6f-9a35-7e1f0b8c62d4");
        const double AngleTol = 0.5, PlaceTol = 1;   // degrees, mm

        /// <summary>The self test turns the types on for its own check; elsewhere it builds without them (Flow.Quiet).</summary>
        public static bool Testing;
        internal static bool Off => Flow.Quiet && !Testing;

        // ---------------- storage ----------------
        static Schema GetSchema()
        {
            var s = Schema.Lookup(SchemaGuid); if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("OokSteelNodeType"); b.SetReadAccessLevel(AccessLevel.Public); b.SetWriteAccessLevel(AccessLevel.Public);
            b.SetDocumentation("Ook steel node type");
            foreach (var f in new[] { "Name", "Code", "Data" }) b.AddSimpleField(f, typeof(string));
            return b.Finish();
        }

        public static List<NodeType> All(Document doc)
        {
            var res = new List<NodeType>(); var sc = Schema.Lookup(SchemaGuid); if (sc == null) return res;
            foreach (var e in new FilteredElementCollector(doc).OfClass(typeof(DataStorage)).WherePasses(new ExtensibleStorageFilter(SchemaGuid)))
                try
                {
                    var ent = e.GetEntity(sc); if (!ent.IsValid()) continue;
                    var t = NodeType.Parse(ent.Get<string>("Name"), ent.Get<string>("Code"), ent.Get<string>("Data")); t.StorageId = e.Id; res.Add(t);
                }
                catch (Exception ex) { Log.Write("Node type " + Ids.Value(e.Id) + ": " + ex.Message); }
            return res.OrderBy(t => t.Name, NaturalComparer.Instance).ToList();
        }

        public static NodeType Find(Document doc, string name) => string.IsNullOrEmpty(name) ? null : All(doc).FirstOrDefault(t => t.Name == name);

        static void Save(Document doc, NodeType t)
        {
            var ds = t.StorageId != ElementId.InvalidElementId ? doc.GetElement(t.StorageId) as DataStorage : null; ds = ds ?? DataStorage.Create(doc);
            var ent = new Entity(GetSchema()); ent.Set("Name", t.Name); ent.Set("Code", t.Code ?? ""); ent.Set("Data", t.Serialize());
            ds.SetEntity(ent); t.StorageId = ds.Id;
        }

        static string NextName(Document doc, IEnumerable<NodeType> types, string code)
        {
            var taken = new HashSet<string>(types.Select(t => t.Name).Concat(Templates.All(doc).Select(t => t.Name)));
            for (int i = 1; ; i++) if (!taken.Contains(code + "-" + i)) return code + "-" + i;
        }
        public static string NextName(Document doc, string code) => NextName(doc, All(doc), code);
        /// <summary>Named by the plugin, not by the user.</summary>
        static bool AutoName(NodeType t) => System.Text.RegularExpressions.Regex.IsMatch(t.Name, "^" + System.Text.RegularExpressions.Regex.Escape(t.Code ?? "") + "-\\d+$");

        /// <summary>Renames a type and tells its nodes (own transaction).</summary>
        public static void Rename(Document doc, string from, string to)
        {
            var types = All(doc); var t = types.FirstOrDefault(x => x.Name == from); if (t == null) return;
            if (types.Any(x => x.Name == to) || Templates.All(doc).Any(x => x.Name == to)) throw new OokException("A node type with this name exists.");
            using (var tr = new Transaction(doc, "Ook: rename node type"))
            {
                tr.Start(); t.Name = to; Save(doc, t);
                foreach (var r in ConnectionStore.All(doc).Where(r => r.Params.S(TypeKey) == from)) { r.Params[TypeKey] = to; ConnectionStore.UpdateParams(doc, r); }
                tr.Commit();
            }
        }

        public static void Delete(Document doc, string name)
        {
            if (!(Find(doc, name) is NodeType t)) return;
            using (var tr = new Transaction(doc, "Ook: delete node type")) { tr.Start(); doc.Delete(t.StorageId); tr.Commit(); }
        }

        // ---------------- nodes in the model ----------------
        public static List<Node> Nodes(Document doc) => Nodes(ConnectionStore.All(doc));
        static List<Node> Nodes(IEnumerable<ConnectionRecord> recs) =>
            recs.Where(r => r.Params.S(NodeKey) != "").GroupBy(r => r.Params.S(NodeKey)).Select(g =>
            {
                var l = g.OrderBy(r => r.Params.I(SlotKey)).ToList();
                return new Node { Id = g.Key, Recs = l, Type = l[0].Params.S(TypeKey), Rot = l[0].Params.D(RotKey) };
            }).ToList();

        /// <summary>The node of a connection; one built before node types is a node of its own.</summary>
        public static Node Of(Document doc, ConnectionRecord rec) =>
            Nodes(doc).FirstOrDefault(n => n.Id == rec.Params.S(NodeKey)) ?? new Node { Id = "", Type = "", Recs = new List<ConnectionRecord> { ConnectionStore.Load(doc, rec.Id) ?? rec } };

        /// <summary>The section of the column looks the same after a turn by so many degrees; 0: after any turn (round tube).</summary>
        static double Turn(Element column)
        {
            try { var s = Section.Read(column); return s.Channel ? 360 : s.Box && Math.Abs(s.H - s.B) < U.Ft(1) && Math.Abs(s.WallD - s.WallW) < U.Ft(0.3) ? 90 : 180; }
            catch (OokException) { return 0; }
        }

        static double Norm(double a) { a %= 360; return a < 0 ? a + 360 : a; }
        static bool SameAngle(double a, double b) { double d = Norm(a - b); return d < AngleTol || d > 360 - AngleTol; }

        static NodeType.Beam Read(Element column, Element beam)
        {
            var f = HandEdits.Frame(column); var ax = Section.AxisOf(beam, out var o, out var curve); double L = curve.Length; var end = o + ax * L;
            // the outward direction: to the end that is farther from the column
            XYZ Plan(XYZ p) { var q = f.Inverse.OfPoint(p); return new XYZ(q.X, q.Y, 0); }
            var a = Plan(o); var b = Plan(end); var d = b - a; double t = d.GetLength() < 1e-9 ? 0 : -(a.DotProduct(d)) / d.DotProduct(d) * L;
            var res = new NodeType.Beam { Type = Ids.Value(beam.GetTypeId()), Thru = t > U.Ft(500) && t < L - U.Ft(500) };
            bool back = b.GetLength() < a.GetLength(); var dir = back ? -ax : ax; var h = f.Inverse.OfVector(dir);
            res.Az = Norm(Math.Atan2(h.Y, h.X) * 180 / Math.PI); res.Slope = Math.Asin(Math.Max(-1, Math.Min(1, h.Z))) * 180 / Math.PI;
            var s = Section.Read(beam); var mid = o + s.D * ((s.DMin + s.DMax) / 2) + s.W * ((s.WMin + s.WMax) / 2) + ax * t;
            var m = f.Inverse.OfPoint(mid); var left = new XYZ(-h.Y, h.X, 0).Normalize();
            res.Off = U.Mm(m.X * left.X + m.Y * left.Y); res.Dz = U.Mm(m.Z);
            if (s.Channel) res.Side = (s.BackAtMax ? s.W : -s.W).DotProduct(f.OfVector(left)) > 0 ? 1 : -1;
            return res;
        }

        static void Level(List<NodeType.Beam> beams) { double low = beams.Min(b => b.Dz); foreach (var b in beams) b.Dz -= low; }

        /// <summary>The node as a type without a name, or null when a member is missing or cannot be read.</summary>
        static NodeType ShapeOf(Document doc, Node n)
        {
            try
            {
                var col = doc.GetElement(n.Recs[0].Members[0]); if (col == null) return null;
                var t = new NodeType { Column = Ids.Value(col.GetTypeId()), Code = n.Recs.Count == 1 ? Registry.Code(n.Recs[0].Kind) ?? "N" : n.Recs[0].Params.S(CodeKey, "N") };
                foreach (var r in n.Recs)
                {
                    var s = new NodeType.Slot { Kind = r.Kind, Hand = HandEdits.Accepted(r), Values = Sizes(r) };
                    foreach (var id in r.Members.Skip(1)) s.Beams.Add(Read(col, doc.GetElement(id) ?? throw new OokException("A member of this connection was deleted.")));
                    t.Slots.Add(s);
                }
                Level(t.Beams.ToList()); return t;
            }
            catch (Exception ex) { Log.Write("Node type, " + n.Id + ": " + ex.Message); return null; }
        }

        static bool SameBeam(NodeType.Beam t, NodeType.Beam h, double rot)
        {
            if (t.Type != h.Type || t.Thru != h.Thru || Math.Abs(t.Dz - h.Dz) > PlaceTol) return false;
            if (SameAngle(t.Az + rot, h.Az) && Math.Abs(t.Slope - h.Slope) < AngleTol && Math.Abs(t.Off - h.Off) < PlaceTol && t.Side == h.Side) return true;
            // a beam that runs on has no outward direction
            return t.Thru && SameAngle(t.Az + rot + 180, h.Az) && Math.Abs(t.Slope + h.Slope) < AngleTol && Math.Abs(t.Off + h.Off) < PlaceTol && t.Side == -h.Side;
        }

        /// <summary>Turns of a type about the column that may bring its beams to these.</summary>
        static IEnumerable<double> Turns(NodeType t, List<NodeType.Beam> here, double step)
        {
            if (step > 0) return Enumerable.Range(0, (int)Math.Round(360 / step)).Select(i => i * step);
            var first = t.Beams.First();
            return here.Where(h => h.Type == first.Type).SelectMany(h => first.Thru ? new[] { Norm(h.Az - first.Az), Norm(h.Az - first.Az + 180) } : new[] { Norm(h.Az - first.Az) }).Distinct().OrderBy(r => r > 180 ? 360 - r : r);
        }

        /// <summary>Which of these beams stands for each beam of the type; null: they do not suit.</summary>
        static int[] Pair(IList<NodeType.Beam> type, IList<NodeType.Beam> here, double rot)
        {
            var used = new HashSet<int>(); var res = new int[type.Count];
            for (int i = 0; i < type.Count; i++)
            {
                int j = Enumerable.Range(0, here.Count).Where(k => !used.Contains(k) && SameBeam(type[i], here[k], rot)).DefaultIfEmpty(-1).First();
                if (j < 0) return null; used.Add(j); res[i] = j;
            }
            return res;
        }

        static ParamSet Sizes(ConnectionRecord r)
        {
            var info = new HashSet<string>(r.Params.S(InfoKey).Split(',')); var v = new ParamSet();
            foreach (var kv in r.Params) if (kv.Key[0] != '_' && kv.Key[0] != '~' && !info.Contains(kv.Key)) v[kv.Key] = kv.Value;
            return v;
        }
        internal static bool SameSizes(ConnectionRecord a, ConnectionRecord b) => SameValues(Sizes(a), Sizes(b));
        static bool SameValues(ParamSet a, ParamSet b) => a.All(kv => !b.TryGetValue(kv.Key, out var o)
            || (U.TryParse(kv.Value, out var x) && U.TryParse(o, out var y) ? Math.Abs(x - y) < 0.01 : (kv.Value ?? "") == (o ?? "")));

        /// <summary>Is the node of this type? map: which slot of the node stands for each slot of the type.</summary>
        static bool Match(NodeType t, NodeType node, double step, out double rot, out int[] map)
        {
            rot = 0; map = null;
            if (t.Column != node.Column || t.Slots.Count != node.Slots.Count || t.Beams.Count() != node.Beams.Count()) return false;
            foreach (double r in Turns(t, node.Beams.ToList(), step))
            {
                var used = new HashSet<int>(); var m = new int[t.Slots.Count]; bool all = true;
                for (int i = 0; i < m.Length && all; i++)
                {
                    var a = t.Slots[i];
                    m[i] = Enumerable.Range(0, m.Length).Where(k => !used.Contains(k) && node.Slots[k] is var b && a.Kind == b.Kind && a.Beams.Count == b.Beams.Count && SameValues(a.Values, b.Values)
                        && Pair(a.Beams, b.Beams, r) != null && a.Hand.Rotated(r).Same(b.Hand)).DefaultIfEmpty(-1).First();
                    all = m[i] >= 0; used.Add(m[i]);
                }
                if (all) { rot = r; map = m; return true; }
            }
            return false;
        }

        // ---------------- after a build ----------------
        /// <summary>Before a connection is built: it keeps its node, or becomes a node of its own (Flow.CreateEach and PlaceReady give one node to several).</summary>
        internal static void Mark(ParamSet p, ConnectionRecord old, string kind)
        {
            if (old != null) Carry(old.Params, p);
            if (Off || p.S(NodeKey) != "") return;
            p[NodeKey] = Guid.NewGuid().ToString("N"); p[SlotKey] = "0"; p[CodeKey] = Registry.Code(kind) ?? "N";
        }

        internal static void Carry(ParamSet from, ParamSet to) { foreach (var k in Keys) if (from.TryGetValue(k, out var v)) to[k] = v; else to.Remove(k); }
        /// <summary>Several connections built as one node.</summary>
        internal static ParamSet Join(ParamSet p, string node, int slot, string code) { p.Remove(TypeKey); p.Remove(RotKey); p[NodeKey] = node; p[SlotKey] = slot.ToString(CultureInfo.InvariantCulture); p[CodeKey] = code; return p; }

        static int _hold; static readonly List<string> _touched = new List<string>(); static string _keep; static bool _fresh;

        /// <summary>The node of this connection was built, changed or lost a connection.</summary>
        internal static void Touch(Document doc, ConnectionRecord rec)
        {
            if (Off || rec == null || rec.Params.S(NodeKey) == "") return;
            if (!_touched.Contains(rec.Params.S(NodeKey))) _touched.Add(rec.Params.S(NodeKey));
            if (_hold > 0) return;
            Settle(doc);
            if (ConnectionStore.Load(doc, rec.Id) is ConnectionRecord now) Carry(now.Params, rec.Params);
        }

        /// <summary>While it is open, the types of all nodes touched are settled together at its end. Inside the undo group of the caller.
        /// keep: the type that is meant to change for all its nodes; fresh: the types they had stay as they are.</summary>
        internal static IDisposable Hold(Document doc, string keep = null, bool fresh = false)
        {
            if (_hold++ == 0) { _touched.Clear(); _keep = null; _fresh = false; }
            if (keep != null) _keep = keep; if (fresh) _fresh = true;
            return new Holder { Doc = doc };
        }
        sealed class Holder : IDisposable
        {
            public Document Doc; bool _done;
            public void Dispose() { if (_done) return; _done = true; if (--_hold == 0) { Settle(Doc); _keep = null; _fresh = false; } }
        }

        static void Settle(Document doc)
        {
            var ids = _touched.ToList(); _touched.Clear();
            if (ids.Count == 0 || Off) return;
            // the names must never undo or stop the work on the connections themselves
            try { Part(doc); } catch (Exception ex) { Log.Write("Node types, equal names: " + ex); }
            try
            {
                using (var t = new Transaction(doc, "Ook: node types"))
                {
                    t.Start();
                    using (Measure.Scope(doc)) Settle(doc, ids, _hold == 0 ? _keep : null, _fresh);
                    t.Commit();
                }
            }
            catch (Exception ex) { Log.Write("Node types: " + ex); }
        }

        /// <summary>Two people who work in one shared model can make different types with one name: after the synchronisation the later one gets the next
        /// name (Pavel 2026-12-24), an equal one goes. Own transaction: elements that belong to someone else must not stop the rest.</summary>
        static void Part(Document doc)
        {
            var types = All(doc); var twice = types.GroupBy(t => t.Name).Where(g => g.Count() > 1).ToList(); if (twice.Count == 0) return;
            bool Mine(ElementId id) => !doc.IsWorkshared || WorksharingUtils.GetCheckoutStatus(doc, id) != CheckoutStatus.OwnedByOtherUser;
            using (var tr = new Transaction(doc, "Ook: node type names"))
            {
                tr.Start(); var nodes = Nodes(doc);
                foreach (var g in twice)
                {
                    var l = g.OrderBy(t => Ids.Value(t.StorageId)).ToList(); var first = l[0];
                    foreach (var t in l.Skip(1).Where(t => Mine(t.StorageId)))
                    {
                        if (t.Serialize() == first.Serialize()) { doc.Delete(t.StorageId); types.Remove(t); Log.Write("Node type " + t.Name + ": the same twice, one removed"); continue; }
                        string was = t.Name; t.Name = NextName(doc, types, t.Code); Save(doc, t); int n = 0;
                        foreach (var node in nodes.Where(x => x.Type == was))
                        {
                            var shape = ShapeOf(doc, node); if (shape == null) continue; double step = Turn(doc.GetElement(node.Recs[0].Members[0]));
                            if (Match(first, shape, step, out _, out _) || !Match(t, shape, step, out _, out _) || !node.Recs.All(r => r.Parts.All(Mine))) continue;
                            foreach (var r in node.Recs) { r.Params[TypeKey] = t.Name; ConnectionStore.UpdateParams(doc, r); }
                            node.Type = t.Name; n++;
                        }
                        Log.Write($"Node type {was}: two different ones, the later is now {t.Name}, {n} node(s)");
                    }
                }
                tr.Commit();
            }
        }

        static void Settle(Document doc, List<string> ids, string keep, bool fresh)
        {
            var nodes = Nodes(doc); var types = All(doc); var changed = ids.Select(id => nodes.FirstOrDefault(n => n.Id == id)).Where(n => n != null).ToList();
            if (keep != null) changed.AddRange(nodes.Where(n => n.Type == keep && !changed.Contains(n)));   // those that could not follow
            var shape = changed.ToDictionary(n => n, n => ShapeOf(doc, n)); var step = changed.ToDictionary(n => n, n => Turn(doc.GetElement(n.Recs[0].Members[0])));
            bool Take(Node n, NodeType t)
            {
                if (shape[n] == null || !Match(t, shape[n], step[n], out double rot, out var map)) return false;
                n.Type = t.Name; n.Rot = rot; n.Recs = map.Select(i => n.Recs[i]).ToList(); shape[n].Slots = map.Select(i => shape[n].Slots[i]).ToList(); return true;
            }
            var open = new List<Node>();
            foreach (var g in changed.GroupBy(n => n.Type).ToList())
            {
                var t = types.FirstOrDefault(x => x.Name == g.Key); var mine = g.ToList();
                if (t == null) { open.AddRange(mine); continue; }
                var off = mine.Where(n => !Take(n, t)).ToList(); if (off.Count == 0) continue;
                bool others = nodes.Any(n => n.Type == t.Name && !off.Contains(n));
                var lead = off.FirstOrDefault(n => shape[n] != null && ids.Contains(n.Id));
                if (lead != null && !fresh && (t.Name == keep || !others) && !types.Any(x => x != t && Match(x, shape[lead], step[lead], out _, out _)))
                {
                    // the whole type has changed: it keeps its name (another code, e.g. R6 replaced with R1: the next name of that code)
                    bool named = !AutoName(t); string code = shape[lead].Code; t.Column = shape[lead].Column; t.Slots = shape[lead].Slots;
                    if (!named && t.Code != code) t.Name = NextName(doc, types, code);
                    t.Code = code; Save(doc, t);
                    off = mine.Where(n => !Take(n, t)).ToList();
                }
                open.AddRange(off);
            }
            foreach (var n in open)
            {
                string was = n.Type;
                if (shape[n] == null) { n.Type = ""; continue; }
                var t = types.FirstOrDefault(x => Take(n, x));
                if (t == null)
                {
                    t = shape[n]; t.Name = NextName(doc, types, t.Code); Save(doc, t); types.Add(t); n.Type = t.Name; n.Rot = 0;
                    shape[n] = NodeType.Parse(t.Name, t.Code, t.Serialize());
                }
                else if (!fresh && was != "" && was != t.Name && !nodes.Any(x => x.Type == was) && types.FirstOrDefault(x => x.Name == was) is NodeType left && AutoName(left)) { doc.Delete(left.StorageId); types.Remove(left); }
            }
            foreach (var n in changed)
                for (int i = 0; i < n.Recs.Count; i++)
                {
                    var p = n.Recs[i].Params; var was = new ParamSet(p);
                    p[TypeKey] = n.Type; p[RotKey] = U.F(Math.Round(n.Rot, 2)); p[SlotKey] = i.ToString(CultureInfo.InvariantCulture); if (n.Recs.Count == 1) p[CodeKey] = Registry.Code(n.Recs[0].Kind) ?? "N";
                    if (Keys.Any(k => was.S(k) != p.S(k))) ConnectionStore.UpdateParams(doc, n.Recs[i]);
                }
            Log.Write("Node types: " + string.Join(", ", changed.GroupBy(n => n.Type).Select(g => g.Key + " ×" + g.Count())));
        }

        /// <summary>"Standard sizes", or what differs from those the plugin would choose for these members (Pavel 2026-12-25: K1-3 and K1-4 looked alike,
        /// only one had other bolts). Empty: not known.</summary>
        internal static string SizeText(Document doc, NodeType t, IList<IList<Element>> members)
        {
            try
            {
                var types = t.Slots.Select(s => Registry.Types[s.Kind]).ToList(); var ctxs = types.Select((x, i) => x.Analyze(doc, members[i])).ToList(); var diff = new List<string>();
                for (int i = 0; i < types.Count; i++)
                {
                    var no = new Dictionary<IConnectionType, string>(); int me = i;
                    Flow.TellBeside(doc, types[i], ctxs[i], Enumerable.Range(0, types.Count).Where(k => k != me).Select(k => (types[k], ctxs[k], t.Slots[k].Values)).ToList(), no, no);
                    var def = AutoSize.Defaults(types[i], doc, ctxs[i]); var v = t.Slots[i].Values;
                    foreach (var f in types[i].Fields(doc, ctxs[i]).Where(f => f.Kind != FieldKind.Info && f.Inner == null && v.ContainsKey(f.Key) && f.Applies(types[me].Fields(doc, ctxs[me]), v)))
                    {
                        string a = def.S(f.Key) ?? "", b = v.S(f.Key) ?? ""; if (a == b || U.TryParse(a, out var x) && U.TryParse(b, out var y) && Math.Abs(x - y) < 0.6) continue;
                        diff.Add((f.Main ? "" : "~") + (types.Count > 1 ? (Registry.Code(types[i].Kind) ?? "") + " " : "") + Lang.T(f.Label) + (f.Kind == FieldKind.Bool ? " " + f.Shown(b) : " " + f.Shown(a) + " → " + f.Shown(b)));
                    }
                }
                if (diff.Count == 0) return Lang.T("Standard sizes");
                diff = diff.OrderBy(d => d[0] == '~' ? 1 : 0).Select(d => d.TrimStart('~')).ToList();
                return Lang.T("Changed sizes") + ": " + string.Join(", ", diff.Take(3)) + (diff.Count > 3 ? " (+" + (diff.Count - 3) + ")" : "");
            }
            catch (Exception ex) { Log.Write("Sizes of " + t.Name + ": " + ex.Message); return ""; }
        }
        /// <summary>The same for a type of the project, by its name, read at one of its nodes; in brackets, for a message.</summary>
        internal static string About(Document doc, string name)
        {
            try
            {
                var t = All(doc).FirstOrDefault(x => x.Name == name); var n = t == null ? null : Nodes(doc).FirstOrDefault(x => x.Type == name && x.Recs.Count == t.Slots.Count); if (n == null) return "";
                string s = SizeText(doc, t, n.Recs.Select(r => (IList<Element>)r.Members.Select(doc.GetElement).ToList()).ToList()); return s == "" ? "" : " (" + (Lang.Code == "de" ? s : char.ToLower(s[0]) + s.Substring(1)) + ")";
            }
            catch (Exception ex) { Log.Write("About " + name + ": " + ex.Message); return ""; }
        }

        // ---------------- "Already in the project" ----------------
        /// <summary>The types that suit the selected members (column and beam pairs): a type for one beam at every place, a type for several beams at the
        /// columns where exactly its beams are selected. one: for one beam of several, only types that need nothing else.</summary>
        public static List<ReadyType> Suitable(Document doc, IList<IList<Element>> sets, bool one = false)
        {
            var res = new List<ReadyType>();
            try
            {
                var types = All(doc); if (types.Count == 0) return res;
                var nodes = Nodes(doc);
                using (Measure.Scope(doc))
                    foreach (var g in sets.GroupBy(m => m[0].Id))
                    {
                        var col = g.First()[0]; var beams = g.Select(m => m[1]).ToList(); long type = Ids.Value(col.GetTypeId()); double step = -1;
                        List<NodeType.Beam> sig = null;
                        foreach (var t in types.Where(t => t.Column == type && (!one || t.Slots.Count == 1 && !t.ByHand) && t.Slots.All(s => Registry.Types.ContainsKey(s.Kind))))
                        {
                            var tb = t.Beams.ToList(); if (tb.Count != 1 && tb.Count != beams.Count) continue;
                            if (sig == null) { sig = beams.Select(b => Read(col, b)).ToList(); step = Turn(col); }
                            foreach (var part in tb.Count == 1 ? Enumerable.Range(0, beams.Count).Select(i => new List<int> { i }) : new[] { Enumerable.Range(0, beams.Count).ToList() })
                            {
                                var here = part.Select(i => sig[i]).Select(b => new NodeType.Beam { Type = b.Type, Az = b.Az, Slope = b.Slope, Dz = b.Dz, Off = b.Off, Thru = b.Thru, Side = b.Side }).ToList(); Level(here);
                                foreach (double r in Turns(t, here, step))
                                {
                                    var m = Pair(tb, here, r); if (m == null) continue;
                                    var members = new List<IList<Element>>(); int k = 0;
                                    foreach (var s in t.Slots) { var l = new List<Element> { col }; foreach (var _ in s.Beams) l.Add(beams[part[m[k++]]]); members.Add(l); }
                                    var ready = res.FirstOrDefault(x => x.Type == t); if (ready == null) res.Add(ready = new ReadyType { Type = t, Count = nodes.Count(n => n.Type == t.Name) });
                                    ready.Places.Add((r, members)); break;
                                }
                            }
                        }
                    }
                // the first place is checked now, the others before they are built
                foreach (var r in res.ToList())
                    try { r.Sizes = SizeText(doc, r.Type, r.Places[0].members); for (int i = 0; i < r.Type.Slots.Count && r.Why == null; i++) r.Why = Trouble(doc, r.Type.Slots[i], r.Places[0].members[i], out _, r.Norms); }
                    catch (OokException ex) { if (r.Places.Count == 1) { Log.Write("Node type " + r.Type.Name + " does not suit: " + ex.Message); res.Remove(r); } }
            }
            catch (Exception ex) { Log.Write("Node types for the selection: " + ex); }
            return res.OrderByDescending(r => r.Why == null).ThenByDescending(r => r.Count).ToList();
        }

        /// <summary>Why a connection of a type cannot be built with its values on these members; null: it can.</summary>
        internal static string Trouble(Document doc, NodeType.Slot s, IList<Element> members, out ParamSet p, List<string> norms = null)
        {
            var type = Registry.Types[s.Kind]; p = new ParamSet(s.Values);
            var ctx = Flow.AnalyzeBeside(doc, type, members, null);
            // fields that came after the type was made: their defaults
            var missing = type.Fields(doc, ctx).Where(f => f.Kind != FieldKind.Info && !s.Values.ContainsKey(f.Key)).ToList();
            if (missing.Count > 0) { var def = type.Defaults(doc, ctx); foreach (var f in missing) if (def.TryGetValue(f.Key, out var v)) p[f.Key] = v; }
            var checks = type.Evaluate(ctx, p); norms?.AddRange(checks.Where(c => c.Level == Severity.Error && c.Norm).Select(c => c.Text));
            return Check.Blocking(checks, p)?.Text;
        }
    }
}
