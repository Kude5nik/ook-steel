using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace Ook.Steel.Core.Storage
{
    /// <summary>Key/value parameter set, serialised as "key=value" lines.</summary>
    public class ParamSet : Dictionary<string, string>
    {
        public ParamSet() { }
        public ParamSet(IDictionary<string, string> d) : base(d) { }
        public double D(string k, double def = 0) => TryGetValue(k, out var s) && U.TryParse(s, out var v) ? v : def;
        public int I(string k, int def = 0) => (int)Math.Round(D(k, def));
        public bool B(string k) => TryGetValue(k, out var s) && (s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase));
        public string S(string k, string def = "") => TryGetValue(k, out var s) ? s : def;
        public void Set(string k, double v) => this[k] = v.ToString("R", CultureInfo.InvariantCulture);
        public void Set(string k, bool v) => this[k] = v ? "1" : "0";
        public string Serialize()
        {
            var sb = new StringBuilder();
            foreach (var kv in this) sb.Append(kv.Key).Append('=').Append((kv.Value ?? "").Replace("\n", " ")).Append('\n');
            return sb.ToString();
        }
        public static ParamSet Parse(string s)
        {
            var p = new ParamSet();
            foreach (var line in (s ?? "").Split('\n'))
            {
                var i = line.IndexOf('=');
                if (i > 0) p[line.Substring(0, i)] = line.Substring(i + 1);
            }
            return p;
        }
    }

    /// <summary>A connection as stored in the model: kind, parameters, members, and the elements it created.</summary>
    public class ConnectionRecord
    {
        public string Id;
        public string Kind;            // e.g. "BeamColumn.FinPlate"
        public ParamSet Params = new ParamSet();
        public ParamSet State = new ParamSet();  // things needed to undo (e.g. original beam extension)
        public List<ElementId> Members = new List<ElementId>();
        public List<ElementId> Parts = new List<ElementId>();
        /// <summary>Elements that carry the id of this connection but were not made for it: copies made with Revit's own Copy.</summary>
        public List<ElementId> Copies = new List<ElementId>();
        /// <summary>Its main part was deleted by hand: the data was read from one of the spare parts.</summary>
        public bool FromSpare;
        /// <summary>Restore takes the state apart (the kept column top goes). Where the document is rolled back afterwards or a build can fail, it gets a
        /// copy: the caller's record would lose what belongs to the model (found by ComboTest edit, 2026-12-24: a column stayed 12 mm short).</summary>
        public ConnectionRecord Copy() => new ConnectionRecord { Id = Id, Kind = Kind, Params = new ParamSet(Params), State = new ParamSet(State),
            Members = Members.ToList(), Parts = Parts.ToList(), Copies = Copies.ToList(), FromSpare = FromSpare };
    }

    /// <summary>Extensible storage: every created element carries the connection id; the main part carries the full record.</summary>
    public static class ConnectionStore
    {
        static readonly Guid SchemaGuid = new Guid("6b1c1f0e-3f8e-4c5a-9b0e-0a7d5e2c4f11");
        const string FId = "ConnId", FRole = "Role", FKind = "Kind", FParams = "Params", FState = "State", FMembers = "Members";

        public static Schema GetSchema()
        {
            var s = Schema.Lookup(SchemaGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("OokSteelConnection");
            // vendor id is only needed for Vendor access; set it when Revit accepts it
            try { if (SchemaBuilder.VendorIdIsValid("OokSteel")) b.SetVendorId("OokSteel"); } catch { }
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.SetDocumentation("Ook steel connection data");
            b.AddSimpleField(FId, typeof(string));
            b.AddSimpleField(FRole, typeof(string));
            b.AddSimpleField(FKind, typeof(string));
            b.AddSimpleField(FParams, typeof(string));
            b.AddSimpleField(FState, typeof(string));
            b.AddSimpleField(FMembers, typeof(string));
            return b.Finish();
        }

        internal static readonly ExtensibleStorageFilter Filter = new ExtensibleStorageFilter(SchemaGuid);
        internal static string Join(IEnumerable<ElementId> ids) => string.Join(";", ids.Select(i => Ids.Value(i).ToString(CultureInfo.InvariantCulture)));
        internal static List<ElementId> Split(string s) => (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => Ids.Make(long.Parse(x, CultureInfo.InvariantCulture))).ToList();

        /// <summary>State key: the elements of the connection in the order in which they were made. Copies made with Revit carry the same data, but not
        /// these ids. The order is the same in every connection of one type and size (HandEdits).</summary>
        public const string IdsKey = "ids";
        /// <summary>So many parts besides the main one carry the full record: the user may delete the main plate by hand.</summary>
        const int Spares = 2;
        static bool Carries(string role) => role == "main" || role == "spare";

        /// <summary>Writes the record: the main element and two spare ones get everything, other parts get the id.</summary>
        public static void Save(Document doc, ConnectionRecord r, Element main)
        {
            var sc = GetSchema(); int spare = 0; if (IsRead(doc)) _dirty.UnionWith(r.Parts);
            var parts = r.Parts.Distinct().Where(id => doc.GetElement(id) != null).ToList();
            r.State[IdsKey] = Join(parts); Keep(doc, r);
            foreach (var id in parts)
            {
                var e = doc.GetElement(id);
                var ent = new Entity(sc);
                string role = id == main.Id ? "main" : !r.Members.Contains(id) && spare++ < Spares ? "spare" : "part";
                ent.Set(FId, r.Id);
                ent.Set(FRole, role);
                ent.Set(FKind, r.Kind);
                if (Carries(role))
                {
                    ent.Set(FParams, r.Params.Serialize());
                    ent.Set(FState, r.State.Serialize());
                    ent.Set(FMembers, Join(r.Members));
                }
                e.SetEntity(ent);
            }
        }

        // ---- the record outside of the parts: it stays when the last part is deleted by hand (Pavel 2026-12-25) ----
        /// <summary>Its own schema: builds before v128 do not see it and take nothing for a part.</summary>
        static readonly Guid KeepGuid = new Guid("0f3b7a52-6d1e-4b3c-8a47-5c9e21d6b8f0");
        /// <summary>State key: the element (DataStorage) that holds the record.</summary>
        const string KeepKey = "keep";

        static Schema KeepSchema()
        {
            var s = Schema.Lookup(KeepGuid); if (s != null) return s;
            var b = new SchemaBuilder(KeepGuid); b.SetSchemaName("OokSteelRecord");
            b.SetReadAccessLevel(AccessLevel.Public); b.SetWriteAccessLevel(AccessLevel.Public); b.SetDocumentation("Ook steel connection data, kept when its parts are deleted");
            foreach (var f in new[] { FId, FKind, FParams, FState, FMembers }) b.AddSimpleField(f, typeof(string));
            return b.Finish();
        }

        /// <summary>The keeper of this connection; null when it has none (built before v128) or when the state was copied from another one.</summary>
        static DataStorage KeeperOf(Document doc, ConnectionRecord r)
        {
            var sc = Schema.Lookup(KeepGuid); if (sc == null || !long.TryParse(r.State.S(KeepKey), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) return null;
            if (!(doc.GetElement(Ids.Make(n)) is DataStorage ds)) return null;
            var ent = ds.GetEntity(sc); return ent.IsValid() && ent.Get<string>(FId) == r.Id ? ds : null;
        }

        static void Keep(Document doc, ConnectionRecord r)
        {
            var ds = KeeperOf(doc, r) ?? DataStorage.Create(doc); r.State[KeepKey] = Ids.Value(ds.Id).ToString(CultureInfo.InvariantCulture);
            var ent = new Entity(KeepSchema()); ent.Set(FId, r.Id); ent.Set(FKind, r.Kind);
            ent.Set(FParams, r.Params.Serialize()); ent.Set(FState, r.State.Serialize()); ent.Set(FMembers, Join(r.Members)); ds.SetEntity(ent);
        }

        /// <summary>The connection is taken away by the plugin: its record goes too (inside the transaction).</summary>
        internal static void DropKeeper(Document doc, ConnectionRecord r) { if (KeeperOf(doc, r) is DataStorage ds) doc.Delete(ds.Id); }

        static IEnumerable<(string id, Entity ent)> Keepers(Document doc)
        {
            var sc = Schema.Lookup(KeepGuid); if (sc == null) yield break;
            foreach (var e in new FilteredElementCollector(doc).OfClass(typeof(DataStorage)).WherePasses(new ExtensibleStorageFilter(KeepGuid)).ToList())
            {
                var ent = e.GetEntity(sc); if (ent.IsValid()) yield return (ent.Get<string>(FId), ent);
            }
        }

        static ConnectionRecord FromKeeper(string id, Entity ent) => new ConnectionRecord { Id = id, Kind = ent.Get<string>(FKind), Params = ParamSet.Parse(ent.Get<string>(FParams)),
            State = ParamSet.Parse(ent.Get<string>(FState)), Members = Split(ent.Get<string>(FMembers)), FromSpare = true };

        /// <summary>Connections of which every part was deleted by hand while the members are still there, cut to length for them.</summary>
        internal static List<ConnectionRecord> Lost(Document doc)
        {
            var res = new List<ConnectionRecord>(); var kept = Keepers(doc).ToList(); if (kept.Count == 0) return res;
            var sc = Schema.Lookup(SchemaGuid); var have = sc == null ? new HashSet<string>() : new HashSet<string>(Marks(doc, sc).Select(m => m.mark.Id));
            foreach (var (id, ent) in kept.Where(k => !have.Contains(k.id)))
            {
                var r = FromKeeper(id, ent); if (r.Members.Count > 0 && r.Members.All(m => doc.GetElement(m) != null)) res.Add(r);
            }
            return res;
        }

        static void Update(Document doc, ConnectionRecord r, string field, string value)
        {
            if (KeeperOf(doc, r) is DataStorage ds) { var k = ds.GetEntity(Schema.Lookup(KeepGuid)); k.Set(field, value); ds.SetEntity(k); }
            var sc = Schema.Lookup(SchemaGuid); if (sc == null) return;
            if (IsRead(doc)) _dirty.UnionWith(r.Parts);
            foreach (var id in r.Parts)
            {
                var e = doc.GetElement(id); if (e == null) continue;
                var ent = e.GetEntity(sc);
                if (!ent.IsValid() || !Carries(ent.Get<string>(FRole))) continue;
                ent.Set(field, value);
                e.SetEntity(ent);
            }
        }

        /// <summary>Rewrites only the parameters of a stored connection (e.g. detached from its template); no rebuild.</summary>
        public static void UpdateParams(Document doc, ConnectionRecord r) => Update(doc, r, FParams, r.Params.Serialize());

        /// <summary>Rewrites only the state of a stored connection (e.g. its status after a check); no rebuild.</summary>
        public static void UpdateState(Document doc, ConnectionRecord r) => Update(doc, r, FState, r.State.Serialize());

        public static string IdOf(Element e)
        {
            if (e == null) return null;
            var sc = Schema.Lookup(SchemaGuid); if (sc == null) return null;
            var ent = e.GetEntity(sc);
            return ent.IsValid() ? ent.Get<string>(FId) : null;
        }

        // ---- what was read before: a model with many nodes has thousands of parts, and one build asks for the connections several times ----
        sealed class Mark { public string Id, Role, Kind, Params, State, Members; }
        static readonly Dictionary<ElementId, Mark> _read = new Dictionary<ElementId, Mark>();
        /// <summary>Parts written by the plugin since they were read: a rolled back transaction tells nobody, so they are read again.</summary>
        static readonly HashSet<ElementId> _dirty = new HashSet<ElementId>();
        static Document _doc; static bool _watched;

        /// <summary>Marks are kept between two calls only while the changes of the model are watched (EditWatch).</summary>
        internal static void Watch(bool on) { _watched = on; _read.Clear(); _dirty.Clear(); _doc = null; }

        /// <summary>A model that was closed is no valid object any more: comparing with it throws "The referenced object is not valid".</summary>
        static bool IsRead(Document doc) => _doc != null && _doc.IsValidObject && doc.Equals(_doc);
        internal static void Closed(Document doc) { if (_doc != null && !IsRead(doc) && _doc.IsValidObject) return; _read.Clear(); _dirty.Clear(); _doc = null; }

        /// <summary>The model has changed: what was read of the changed elements no longer counts.</summary>
        internal static void Forget(Document doc, Autodesk.Revit.DB.Events.DocumentChangedEventArgs e)
        {
            if (!IsRead(doc)) return;
            if (e.Operation != Autodesk.Revit.DB.Events.UndoOperation.TransactionCommitted) { _read.Clear(); _dirty.Clear(); return; }
            foreach (var id in e.GetModifiedElementIds().Concat(e.GetAddedElementIds()).Concat(e.GetDeletedElementIds())) _read.Remove(id);
        }

        static Mark MarkOf(Element e, Schema sc)
        {
            var ent = e.GetEntity(sc); if (!ent.IsValid()) return null;
            var m = new Mark { Id = ent.Get<string>(FId), Role = ent.Get<string>(FRole), Kind = ent.Get<string>(FKind) };
            if (Carries(m.Role)) { m.Params = ent.Get<string>(FParams); m.State = ent.Get<string>(FState); m.Members = ent.Get<string>(FMembers); }
            return m;
        }

        static IEnumerable<(ElementId id, Mark mark)> Marks(Document doc, Schema sc)
        {
            bool keep = _watched && !doc.IsLinked;
            if (keep && !IsRead(doc)) { _read.Clear(); _dirty.Clear(); _doc = doc; }
            // inside a transaction nothing is kept: it may be rolled back
            bool store = keep && !doc.IsModifiable;
            foreach (var id in new FilteredElementCollector(doc).WherePasses(new ExtensibleStorageFilter(SchemaGuid)).ToElementIds())
            {
                if (keep && !_dirty.Contains(id) && _read.TryGetValue(id, out var m)) { yield return (id, m); continue; }
                m = MarkOf(doc.GetElement(id), sc); if (m == null) continue;
                if (store) { _read[id] = m; _dirty.Remove(id); }
                yield return (id, m);
            }
        }

        public static ConnectionRecord Load(Document doc, string connId) => Read(doc, connId).FirstOrDefault();

        /// <summary>Every connection in the model (from the main parts).</summary>
        public static List<ConnectionRecord> All(Document doc) => Read(doc, null);

        static List<ConnectionRecord> Read(Document doc, string only)
        {
            using var lap = Prof.Step(only == null ? "* all connections read" : "* one connection read");
            var sc = Schema.Lookup(SchemaGuid); var res = new List<ConnectionRecord>(); if (sc == null) return res;
            var parts = new Dictionary<string, List<ElementId>>(); var heads = new Dictionary<string, List<(ElementId id, bool main, Mark mark)>>();
            foreach (var (part, mark) in Marks(doc, sc))
            {
                var id = mark.Id; if (only != null && id != only) continue;
                if (!parts.TryGetValue(id, out var l)) { parts[id] = l = new List<ElementId>(); heads[id] = new List<(ElementId, bool, Mark)>(); }
                l.Add(part);
                if (Carries(mark.Role)) heads[id].Add((part, mark.Role == "main", mark));
            }
            Dictionary<string, Entity> kept = null;
            foreach (var kv in heads)
            {
                // the original among copies: its own id is in its list. No list (older connections, ids changed by worksharing): every part belongs to it
                ConnectionRecord best = null; List<ElementId> ids = null;
                foreach (var (id, main, mark) in kv.Value.OrderByDescending(h => h.main))
                {
                    var state = ParamSet.Parse(mark.State); var own = Split(state.S(IdsKey)); bool original = own.Contains(id);
                    if (best != null && !original) continue;
                    best = new ConnectionRecord { Id = kv.Key, Kind = mark.Kind, Params = ParamSet.Parse(mark.Params), State = state, Members = Split(mark.Members), FromSpare = !main };
                    if (original) { ids = own; break; }
                }
                if (ids == null)
                {
                    // the parts with the record were deleted by hand, others are left
                    if (kept == null) { kept = new Dictionary<string, Entity>(); foreach (var (k, ent) in Keepers(doc)) kept[k] = ent; }
                    if (kept.TryGetValue(kv.Key, out var own)) { best = FromKeeper(kv.Key, own); ids = Split(best.State.S(IdsKey)); }
                }
                if (best == null) continue;
                var all = parts[kv.Key];
                if (ids == null) best.Parts = all;
                else { var have = new HashSet<ElementId>(all); best.Parts = ids.Where(have.Contains).ToList(); best.Copies = all.Except(best.Parts).ToList(); }
                res.Add(best);
            }
            return res;
        }

        /// <summary>Connection ids that use the given member element.</summary>
        public static List<string> ConnectionsOfMember(Document doc, ElementId member)
        {
            var sc = Schema.Lookup(SchemaGuid); var res = new List<string>();
            if (sc == null) return res;
            foreach (var (_, mark) in Marks(doc, sc))
                if (Carries(mark.Role) && Split(mark.Members).Contains(member)) res.Add(mark.Id);
            return res.Distinct().ToList();
        }
    }
}
