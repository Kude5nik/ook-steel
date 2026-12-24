using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace Ook.Steel.Core.Storage
{
    /// <summary>
    /// A named parameter set of one connection subtype (e.g. "R6-1"), stored in the project.
    /// Fixed values are applied as they are; parameters marked Auto are computed from the members of each connection
    /// (the subtype defaults), so one template fits beams and columns of different sizes.
    /// </summary>
    public class ConnTemplate
    {
        public string Kind, Name;
        public ParamSet Values = new ParamSet();
        public HashSet<string> Auto = new HashSet<string>();
        public ElementId StorageId = ElementId.InvalidElementId;

        /// <summary>Parameters of a connection built from this template: member-based defaults, then the fixed values.</summary>
        public ParamSet Resolve(ParamSet defaults)
        {
            var p = new ParamSet(defaults);
            foreach (var kv in Values) if (!Auto.Contains(kv.Key)) p[kv.Key] = kv.Value;
            p[Templates.Key] = Name;
            return p;
        }
    }

    /// <summary>Templates are DataStorage elements with an extensible storage entity, one element per template,
    /// so they travel with the .rvt and survive copy between sessions.</summary>
    public static class Templates
    {
        /// <summary>Parameter key holding the template name inside a connection record ("" or absent = no template).</summary>
        public const string Key = "_template";
        static readonly Guid SchemaGuid = new Guid("9d3f2a71-5c4b-4e1a-8f63-2b7e0c9a4d58");
        const string FKind = "Kind", FName = "Name", FValues = "Values", FAuto = "Auto";

        static Schema GetSchema()
        {
            var s = Schema.Lookup(SchemaGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("OokSteelTemplate");
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.SetDocumentation("Ook steel connection template");
            b.AddSimpleField(FKind, typeof(string));
            b.AddSimpleField(FName, typeof(string));
            b.AddSimpleField(FValues, typeof(string));
            b.AddSimpleField(FAuto, typeof(string));
            return b.Finish();
        }

        public static List<ConnTemplate> All(Document doc)
        {
            var res = new List<ConnTemplate>();
            var sc = Schema.Lookup(SchemaGuid); if (sc == null) return res;
            foreach (var e in new FilteredElementCollector(doc).OfClass(typeof(DataStorage)).WherePasses(new ExtensibleStorageFilter(SchemaGuid)))
            {
                var ent = e.GetEntity(sc); if (!ent.IsValid()) continue;
                res.Add(new ConnTemplate
                {
                    Kind = ent.Get<string>(FKind), Name = ent.Get<string>(FName),
                    Values = ParamSet.Parse(ent.Get<string>(FValues)),
                    Auto = new HashSet<string>((ent.Get<string>(FAuto) ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries)),
                    StorageId = e.Id
                });
            }
            return res.OrderBy(t => t.Name, NaturalComparer.Instance).ToList();
        }

        public static List<ConnTemplate> Of(Document doc, string kind) => All(doc).Where(t => t.Kind == kind).ToList();
        public static ConnTemplate Find(Document doc, string kind, string name) =>
            string.IsNullOrEmpty(name) ? null : All(doc).FirstOrDefault(t => t.Kind == kind && t.Name == name);

        /// <summary>Creates or overwrites a template (inside an open transaction). Names are unique per subtype.</summary>
        public static void Save(Document doc, ConnTemplate t)
        {
            var old = Find(doc, t.Kind, t.Name);
            var ds = old != null ? doc.GetElement(old.StorageId) as DataStorage : DataStorage.Create(doc);
            var ent = new Entity(GetSchema());
            ent.Set(FKind, t.Kind);
            ent.Set(FName, t.Name);
            var v = new ParamSet(t.Values); v.Remove(Key);
            ent.Set(FValues, v.Serialize());
            ent.Set(FAuto, string.Join(";", t.Auto));
            ds.SetEntity(ent);
            t.StorageId = ds.Id;
        }

        public static void Delete(Document doc, ConnTemplate t)
        {
            if (t.StorageId != ElementId.InvalidElementId && doc.GetElement(t.StorageId) != null) doc.Delete(t.StorageId);
        }

        /// <summary>Next free name in the series of a subtype code, e.g. "R6-T" → "R6-T3".</summary>
        public static string NextName(Document doc, string kind, string code, string dash = "-")
        {
            var names = new HashSet<string>(Of(doc, kind).Select(t => t.Name));
            for (int i = 1; ; i++) if (!names.Contains(code + dash + i)) return code + dash + i;
        }
    }

    /// <summary>Sorts "R6-2" before "R6-10".</summary>
    public class NaturalComparer : IComparer<string>
    {
        public static readonly NaturalComparer Instance = new NaturalComparer();
        public int Compare(string a, string b)
        {
            a = a ?? ""; b = b ?? "";
            int i = 0, j = 0;
            while (i < a.Length && j < b.Length)
            {
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int si = i, sj = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    int c = long.Parse(a.Substring(si, Math.Min(i - si, 18))).CompareTo(long.Parse(b.Substring(sj, Math.Min(j - sj, 18))));
                    if (c != 0) return c;
                }
                else
                {
                    int c = char.ToUpperInvariant(a[i]).CompareTo(char.ToUpperInvariant(b[j]));
                    if (c != 0) return c;
                    i++; j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }
}
