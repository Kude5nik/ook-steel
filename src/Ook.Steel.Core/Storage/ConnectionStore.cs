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

        static string Join(IEnumerable<ElementId> ids) => string.Join(";", ids.Select(i => Ids.Value(i).ToString(CultureInfo.InvariantCulture)));
        static List<ElementId> Split(string s) => (s ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => Ids.Make(long.Parse(x, CultureInfo.InvariantCulture))).ToList();

        /// <summary>Writes the record: main element gets everything, other parts get the id.</summary>
        public static void Save(Document doc, ConnectionRecord r, Element main)
        {
            var sc = GetSchema();
            foreach (var id in r.Parts)
            {
                var e = doc.GetElement(id); if (e == null) continue;
                var ent = new Entity(sc);
                ent.Set(FId, r.Id);
                ent.Set(FRole, id == main.Id ? "main" : "part");
                ent.Set(FKind, r.Kind);
                if (id == main.Id)
                {
                    ent.Set(FParams, r.Params.Serialize());
                    ent.Set(FState, r.State.Serialize());
                    ent.Set(FMembers, Join(r.Members));
                }
                e.SetEntity(ent);
            }
        }

        /// <summary>Rewrites only the parameters of a stored connection (e.g. detached from its template); no rebuild.</summary>
        public static void UpdateParams(Document doc, ConnectionRecord r)
        {
            var sc = Schema.Lookup(SchemaGuid); if (sc == null) return;
            foreach (var id in r.Parts)
            {
                var e = doc.GetElement(id); if (e == null) continue;
                var ent = e.GetEntity(sc);
                if (!ent.IsValid() || ent.Get<string>(FRole) != "main") continue;
                ent.Set(FParams, r.Params.Serialize());
                e.SetEntity(ent);
            }
        }

        /// <summary>Rewrites only the state of a stored connection (e.g. its status after a check); no rebuild.</summary>
        public static void UpdateState(Document doc, ConnectionRecord r)
        {
            var sc = Schema.Lookup(SchemaGuid); if (sc == null) return;
            foreach (var id in r.Parts)
            {
                var e = doc.GetElement(id); if (e == null) continue;
                var ent = e.GetEntity(sc);
                if (!ent.IsValid() || ent.Get<string>(FRole) != "main") continue;
                ent.Set(FState, r.State.Serialize());
                e.SetEntity(ent);
            }
        }

        public static string IdOf(Element e)
        {
            if (e == null) return null;
            var sc = Schema.Lookup(SchemaGuid); if (sc == null) return null;
            var ent = e.GetEntity(sc);
            return ent.IsValid() ? ent.Get<string>(FId) : null;
        }

        public static ConnectionRecord Load(Document doc, string connId)
        {
            var sc = Schema.Lookup(SchemaGuid); if (sc == null) return null;
            var els = new FilteredElementCollector(doc).WherePasses(new ExtensibleStorageFilter(SchemaGuid)).ToElements();
            ConnectionRecord r = null; var parts = new List<ElementId>();
            foreach (var e in els)
            {
                var ent = e.GetEntity(sc);
                if (!ent.IsValid() || ent.Get<string>(FId) != connId) continue;
                parts.Add(e.Id);
                if (ent.Get<string>(FRole) == "main")
                    r = new ConnectionRecord
                    {
                        Id = connId,
                        Kind = ent.Get<string>(FKind),
                        Params = ParamSet.Parse(ent.Get<string>(FParams)),
                        State = ParamSet.Parse(ent.Get<string>(FState)),
                        Members = Split(ent.Get<string>(FMembers))
                    };
            }
            if (r != null) r.Parts = parts;
            return r;
        }

        /// <summary>Every connection in the model (from the main parts).</summary>
        public static List<ConnectionRecord> All(Document doc)
        {
            var sc = Schema.Lookup(SchemaGuid); var res = new Dictionary<string, ConnectionRecord>(); var parts = new Dictionary<string, List<ElementId>>();
            if (sc == null) return new List<ConnectionRecord>();
            foreach (var e in new FilteredElementCollector(doc).WherePasses(new ExtensibleStorageFilter(SchemaGuid)).ToElements())
            {
                var ent = e.GetEntity(sc); if (!ent.IsValid()) continue;
                var id = ent.Get<string>(FId);
                if (!parts.TryGetValue(id, out var l)) parts[id] = l = new List<ElementId>();
                l.Add(e.Id);
                if (ent.Get<string>(FRole) == "main")
                    res[id] = new ConnectionRecord
                    {
                        Id = id, Kind = ent.Get<string>(FKind),
                        Params = ParamSet.Parse(ent.Get<string>(FParams)),
                        State = ParamSet.Parse(ent.Get<string>(FState)),
                        Members = Split(ent.Get<string>(FMembers))
                    };
            }
            foreach (var r in res.Values) r.Parts = parts[r.Id];
            return res.Values.ToList();
        }

        /// <summary>Connection ids that use the given member element.</summary>
        public static List<string> ConnectionsOfMember(Document doc, ElementId member)
        {
            var sc = Schema.Lookup(SchemaGuid); var res = new List<string>();
            if (sc == null) return res;
            foreach (var e in new FilteredElementCollector(doc).WherePasses(new ExtensibleStorageFilter(SchemaGuid)).ToElements())
            {
                var ent = e.GetEntity(sc);
                if (ent.IsValid() && ent.Get<string>(FRole) == "main" && Split(ent.Get<string>(FMembers)).Contains(member)) res.Add(ent.Get<string>(FId));
            }
            return res;
        }
    }
}
