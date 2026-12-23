using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core.UI;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>
    /// Shared parameters written by every connection: "Ook Ship Mark" (which shipping piece a part travels with) and
    /// "Ook Status" (OK / Warnings / Errors). Bound to structural framing (beams and plates), columns and structural
    /// connections (bolts, welds). Values are English constants so schedules and filters do not depend on the UI language.
    /// </summary>
    public static class ShopParams
    {
        public static readonly Guid MarkGuid = new Guid("0f3e6a52-7c1d-4b8e-9a51-3d2c6e8b4a01");
        public static readonly Guid StatusGuid = new Guid("0f3e6a52-7c1d-4b8e-9a51-3d2c6e8b4a02");
        public static readonly Guid RoleGuid = new Guid("0f3e6a52-7c1d-4b8e-9a51-3d2c6e8b4a03");
        public const string MarkName = "Ook Ship Mark", StatusName = "Ook Status", RoleName = "Ook Part Role";
        public const string Loose = "Loose", Site = "Site";
        public const string Ok = "OK", Warn = "Warnings", Err = "Errors";

        static readonly BuiltInCategory[] Cats =
            { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructConnections };
        static readonly HashSet<string> _failed = new HashSet<string>();

        static List<Category> Categories(Document doc) =>
            Cats.Select(c => { try { return Category.GetCategory(doc, c); } catch { return null; } }).Where(c => c != null && c.AllowsBoundParameters).ToList();

        static bool Bound(Document doc, Guid g, List<Category> cats)
        {
            var spe = SharedParameterElement.Lookup(doc, g);
            if (spe == null) return false;
            if (!(doc.ParameterBindings.get_Item(spe.GetDefinition()) is InstanceBinding b)) return false;
            return cats.All(c => b.Categories.Contains(c));
        }

        /// <summary>Makes sure both parameters exist and are bound (own transaction, so call it outside one).
        /// Returns false when they could not be created; connections are still built, only marks and status are not written.</summary>
        public static bool Ensure(Document doc)
        {
            var cats = Categories(doc);
            if (Bound(doc, MarkGuid, cats) && Bound(doc, StatusGuid, cats) && Bound(doc, RoleGuid, cats)) return true;
            if (doc.IsFamilyDocument || _failed.Contains(doc.PathName + "|" + doc.Title)) return false;
            var app = doc.Application;
            string old = null, tmp = Path.Combine(Path.GetTempPath(), "OokSteel_shared_parameters_" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                old = app.SharedParametersFilename;
                File.WriteAllText(tmp, "");
                app.SharedParametersFilename = tmp;
                var file = app.OpenSharedParameterFile() ?? throw new OokException("Shared parameter file could not be opened.");
                var grp = file.Groups.get_Item("Ook") ?? file.Groups.Create("Ook");
                using (var t = new Transaction(doc, "Ook: parameters"))
                {
                    t.Start();
                    foreach (var (g, name, desc) in new[]
                    {
                        (MarkGuid, MarkName, "Shipping piece the part travels with: the mark of the column or beam it is shop-welded to, Loose or Site (Ook Steel)"),
                        (StatusGuid, StatusName, "Status of the Ook connection: OK, Warnings, Errors"),
                        (RoleGuid, RoleName, "What the plate or angle does in the connection; Section Colors colours parts by it")
                    })
                    {
                        if (Bound(doc, g, cats)) continue;
                        var cs = app.Create.NewCategorySet();
                        foreach (var c in cats) cs.Insert(c);
                        var bind = app.Create.NewInstanceBinding(cs);
                        var spe = SharedParameterElement.Lookup(doc, g);
                        bool ok = false;
                        if (spe != null)
                        {
                            var idef = spe.GetDefinition();
                            ok = doc.ParameterBindings.Contains(idef) ? doc.ParameterBindings.ReInsert(idef, bind, GroupTypeId.IdentityData)
                                                                     : doc.ParameterBindings.Insert(idef, bind, GroupTypeId.IdentityData);
                        }
                        if (!ok)
                        {
                            var def = grp.Definitions.get_Item(name) ?? grp.Definitions.Create(
                                new ExternalDefinitionCreationOptions(name, SpecTypeId.String.Text) { GUID = g, Description = desc, UserModifiable = true });
                            ok = doc.ParameterBindings.Insert(def, bind, GroupTypeId.IdentityData) || doc.ParameterBindings.ReInsert(def, bind, GroupTypeId.IdentityData);
                        }
                        if (!ok) throw new OokException($"Parameter '{name}' could not be added (a parameter with this name may already exist).");
                    }
                    t.Commit();
                }
                Log.Write("Shared parameters Ook Ship Mark / Ook Status / Ook Part Role bound.");
                return true;
            }
            catch (Exception ex)
            {
                _failed.Add(doc.PathName + "|" + doc.Title);
                Log.Write("Shared parameters: " + ex);
                Flow.Warnings.Add("Ship marks and status are not written: " + ex.Message);
                return false;
            }
            finally
            {
                try { if (old != null) app.SharedParametersFilename = old; } catch (Exception ex) { Log.Write("Shared parameter file not restored: " + ex.Message); }
                try { File.Delete(tmp); } catch { }
            }
        }

        /// <summary>Writes a text value; false when the element has no such parameter or it is read-only.</summary>
        public static bool Set(Element e, Guid g, string value)
        {
            var p = e?.get_Parameter(g);
            if (p == null || p.IsReadOnly || p.StorageType != StorageType.String) return false;
            if (p.AsString() == value) return true;
            try { return p.Set(value ?? ""); } catch { return false; }
        }
    }

    /// <summary>What a plate or an angle does in its connection ("Ook Part Role"), written when the part is placed. English constants:
    /// view filters and schedules do not depend on the UI language.</summary>
    public static class PartRole
    {
        /// <summary>Cover, fin and seat plates (also the default of Place.Plate).</summary>
        public const string Cover = "Connection plate";
        /// <summary>Ribs, stiffeners, diaphragms, column web reinforcement.</summary>
        public const string Rib = "Stiffener";
        public const string End = "End plate", Cap = "Cap plate", Angle = "Angle";
        /// <summary>Plates that extend the beam: haunch, stub.</summary>
        public const string Haunch = "Haunch or stub";
        public static readonly string[] All = { Rib, Cover, Angle, End, Cap, Haunch };

        public static FamilyInstance As(this FamilyInstance fi, string role) { ShopParams.Set(fi, ShopParams.RoleGuid, role); return fi; }
    }

    /// <summary>Small solids used to probe the model (who touches a weld, what is in the way of a spanner).</summary>
    static class Probe
    {
        static XYZ Perp(XYZ a)
        {
            var u = Math.Abs(a.Z) < 0.9 ? XYZ.BasisZ.CrossProduct(a) : XYZ.BasisX.CrossProduct(a);
            return u.Normalize();
        }

        /// <summary>Cylinder with its base centred at p, axis a (unit), radius and length in mm.</summary>
        public static Solid Cylinder(XYZ p, XYZ a, double rMm, double lenMm)
        {
            var u = Perp(a); var v = a.CrossProduct(u).Normalize();
            double r = U.Ft(rMm);
            var loop = new CurveLoop();
            loop.Append(Arc.Create(p, r, 0, Math.PI, u, v));
            loop.Append(Arc.Create(p, r, Math.PI, 2 * Math.PI, u, v));
            return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, a, U.Ft(lenMm));
        }

        /// <summary>Cube with edge sizeMm centred at p.</summary>
        public static Solid Cube(XYZ p, double sizeMm)
        {
            double h = U.Ft(sizeMm) / 2;
            var b = p - new XYZ(h, h, h);
            var loop = CurveLoop.Create(new List<Curve>
            {
                Line.CreateBound(b, b + new XYZ(2 * h, 0, 0)), Line.CreateBound(b + new XYZ(2 * h, 0, 0), b + new XYZ(2 * h, 2 * h, 0)),
                Line.CreateBound(b + new XYZ(2 * h, 2 * h, 0), b + new XYZ(0, 2 * h, 0)), Line.CreateBound(b + new XYZ(0, 2 * h, 0), b)
            });
            return GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisZ, 2 * h);
        }

        public static readonly BuiltInCategory[] SteelCats =
        {
            BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructConnections,
            BuiltInCategory.OST_GenericModel, BuiltInCategory.OST_StructuralStiffener
        };

        /// <summary>Model elements of steel categories whose geometry intersects the solid (touching may count).</summary>
        public static List<Element> Hits(Document doc, Solid s, ICollection<ElementId> exclude)
        {
            var bb = s.GetBoundingBox();
            var o = new Outline(bb.Transform.OfPoint(bb.Min), bb.Transform.OfPoint(bb.Max));
            var col = new FilteredElementCollector(doc).WhereElementIsNotElementType()
                .WherePasses(new ElementMulticategoryFilter(SteelCats.ToList()))
                .WherePasses(new BoundingBoxIntersectsFilter(o));
            if (exclude != null && exclude.Count > 0) col = col.Excluding(exclude);
            return col.WherePasses(new ElementIntersectsSolidFilter(s)).Where(e => e.ViewSpecific == false).ToList();
        }

        public static bool IsBolt(Element e) => FamilyService.BoltNames.Contains((e as FamilyInstance)?.Symbol?.FamilyName);
        public static bool IsWeld(Element e) => (e as FamilyInstance)?.Symbol?.FamilyName is string n && (n == FamilyService.WeldName || WeldButtFamily.IsButt(n));
        public static bool IsPlate(Element e) => FamilyService.PlateNames.Contains((e as FamilyInstance)?.Symbol?.FamilyName);
        public static bool IsSiteWeld(Element e)
        {
            var fi = e as FamilyInstance; if (fi == null) return false;
            var p = fi.Symbol.LookupParameter("Site Weld");
            return p != null ? p.AsInteger() == 1 : fi.Symbol.Name == "Site";
        }
    }

    /// <summary>
    /// Erection checks after a connection is built, from the real geometry (so they work for every subtype the same way):
    /// a bolt head or nut must not clash with anything (root radius, stiffener, weld, another bolt), and there must be room
    /// for a socket wrench round the nut and the head. Results are notes only: they never stop the build.
    /// </summary>
    public static class Erection
    {
        /// <summary>Radius round the bolt axis kept free for a socket wrench: socket Ø ≈ 1.5·s (DIN 3124) / 2 + 2 mm.</summary>
        public static double WrenchRadius(double s) => Math.Ceiling(0.75 * s + 2);
        /// <summary>Socket depth kept free beyond the bolt end (the socket covers the nut and the bolt tail).</summary>
        public static double WrenchDepth(int d) => d + 10;

        static double Len(FamilyInstance fi, params string[] names)
        {
            foreach (var n in names) { var p = fi.LookupParameter(n); if (p != null && p.StorageType == StorageType.Double) return U.Mm(p.AsDouble()); }
            return 0;
        }
        static double TypeMm(FamilySymbol s, string n) { var v = FamilyService.TypeLength(s, n); return v.HasValue ? U.Mm(v.Value) : 0; }

        /// <summary>Name of an element for a note: the column, the beam, a plate, a weld, a bolt.</summary>
        public static string Name(Document doc, ConnectionRecord rec, Element e)
        {
            int i = rec.Members.IndexOf(e.Id);
            if (i == 0) return "the column " + Ids.Value(e.Id);
            if (i > 0) return "the beam " + Ids.Value(e.Id);
            if (Probe.IsPlate(e)) return "a plate " + Ids.Value(e.Id);
            if (Probe.IsWeld(e)) return "a weld " + Ids.Value(e.Id);
            if (Probe.IsBolt(e)) return "another bolt " + Ids.Value(e.Id);
            if (e.Category != null && Ids.Value(e.Category.Id) == (long)BuiltInCategory.OST_StructuralColumns) return "a column " + Ids.Value(e.Id);
            if (e.Category != null && Ids.Value(e.Category.Id) == (long)BuiltInCategory.OST_StructuralFraming) return "a member " + Ids.Value(e.Id);
            return "an element " + Ids.Value(e.Id);
        }

        /// <summary>Checks every bolt of the connection. One note per kind of problem and element in the way, with the bolt count.</summary>
        public static List<Check> Check(Document doc, ConnectionRecord rec)
        {
            var res = new List<Check>();
            var found = new Dictionary<string, (Severity lvl, int n)>();
            void Add(Severity l, string text) { found.TryGetValue(text, out var x); found[text] = (l, x.n + 1); }
            foreach (var id in rec.Parts)
            {
                if (!(doc.GetElement(id) is FamilyInstance fi) || !Probe.IsBolt(fi)) continue;
                try { CheckBolt(doc, rec, fi, Add); }
                catch (Exception ex) { Log.Write($"Erection check of bolt {Ids.Value(id)}: {ex.Message}"); }
            }
            foreach (var kv in found)
                res.Add(new Check(kv.Value.lvl, kv.Key + (kv.Value.n > 1 ? " ×" + kv.Value.n : "") + ")"));
            return res;
        }

        static void CheckBolt(Document doc, ConnectionRecord rec, FamilyInstance fi, Action<Severity, string> add)
        {
            var sym = fi.Symbol;
            int d = (int)Math.Round(TypeMm(sym, "d"));
            FamilyService.Iso.TryGetValue(d, out var iso);
            double s = TypeMm(sym, "s"); if (s <= 0) s = iso.s;
            double e = TypeMm(sym, "e"); if (e <= 0) e = s * 2 / Math.Sqrt(3);
            double d2 = TypeMm(sym, "d2"); if (d2 <= 0) d2 = iso.d2;
            double k = TypeMm(sym, "k");
            double grip = Len(fi, ParamNames.Grip, "ТолщинаКрепления", "Длина", "Length", "L");
            if (ParamNames.Get(fi, ParamNames.WasherHead)?.AsInteger() == 1) k += TypeMm(sym, "h");   // washer under the head
            if (d <= 0 || s <= 0 || grip <= 0) return;
            var tr = fi.GetTransform();
            var loc = (fi.Location as LocationPoint)?.Point ?? tr.Origin;
            var z = tr.BasisZ.Normalize();
            var (mn, mx) = GeoUtil.Extents(fi, loc, tr.BasisX, tr.BasisY, z);
            double lo = U.Mm(mn[2]), hi = U.Mm(mx[2]);
            // which side the head is on: the head ends at grip + k from the host face (Pavel's family), the nut side is shorter
            int head;
            if (k > 0 && Math.Abs(-lo - (grip + k)) <= 1.5) head = -1;
            else if (k > 0 && Math.Abs(hi - (grip + k)) <= 1.5) head = +1;
            else head = -lo >= hi ? -1 : +1;
            double nutExt = head < 0 ? hi : -lo;              // nut, washer and bolt tail beyond the host face
            double headExt = (head < 0 ? -lo : hi) - grip;    // head beyond the far face of the package
            bool blind = BlindBolt.Is(sym); // no nut: the end inside the tube needs room only for itself
            string bolt = "M" + d;
            var exclude = new List<ElementId> { fi.Id };
            double c = WrenchRadius(s);
            foreach (var (end, z0, dir, ext, rClash) in new[]
            {
                (blind ? "end" : "nut", 1.0, -head, nutExt, blind ? 0.6 * Math.Max(d, U.Mm(ParamNames.Get(sym, ParamNames.HoleDiameter)?.AsDouble() ?? 0)) : Math.Max(e, d2) / 2),
                ("head", grip + 1.0, head, headExt, Math.Max(e, ParamNames.Get(fi, ParamNames.WasherHead)?.AsInteger() == 1 ? d2 : 0) / 2)
            })
            {
                if (ext <= 1.0) continue;
                var a = z * dir;
                var p0 = loc + a * U.Ft(z0);
                var clash = Probe.Hits(doc, Probe.Cylinder(p0, a, rClash - 0.5, ext - 1.0), exclude);
                foreach (var h in clash)
                    add(Severity.Error, $"Erection: bolt {end} clashes with {Name(doc, rec, h)} ({bolt}");
                if (end == "end") continue;
                var room = Probe.Hits(doc, Probe.Cylinder(p0, a, Math.Max(c, rClash + 3), ext - 1.0 + WrenchDepth(d)), exclude)
                    .Where(h => !clash.Any(x => x.Id == h.Id));
                foreach (var h in room)
                    add(Severity.Warning, $"Erection: no room for the socket wrench at the bolt {end}: {Name(doc, rec, h)} is closer than {U.F(Math.Max(c, rClash + 3))} mm to the bolt axis ({bolt}");
            }
        }
    }

    /// <summary>
    /// Shipping marks from the shop welds: parts joined by shop welds form one shipping piece. A piece that holds the column
    /// gets the column mark, one that holds a beam gets the beam mark; plates welded to nothing ship Loose; bolts and site
    /// welds are Site. The mark of a member is its Revit Mark, else C-id / B-id.
    /// </summary>
    public static class Marks
    {
        public static string MemberMark(Element m, bool column)
        {
            var mk = m.get_Parameter(BuiltInParameter.ALL_MODEL_MARK)?.AsString();
            return !string.IsNullOrWhiteSpace(mk) ? mk.Trim() : (column ? "C-" : "B-") + Ids.Value(m.Id);
        }

        /// <summary>The element a shop weld joins to its host: probed just behind the weld's upright leg.</summary>
        static ElementId Other(Document doc, FamilyInstance w, ICollection<ElementId> candidates)
        {
            var tr = w.GetTransform();
            double len = U.Mm(w.LookupParameter("Length")?.AsDouble() ?? 0);
            int leg = w.LookupParameter("Leg")?.AsInteger() ?? 6;
            if (len <= 0 || candidates.Count == 0) return null;
            var y = tr.BasisY.Normalize(); var zz = tr.BasisZ.Normalize(); var x = tr.BasisX.Normalize();
            // butt weld: the other plate edge is on the far side of the seam
            double gap = 0, thk = 0; bool butt = WeldButtFamily.IsButt(w.Symbol.FamilyName);
            if (butt) { gap = U.Mm(w.Symbol.LookupParameter("Gap")?.AsDouble() ?? 0); thk = U.Mm(w.Symbol.LookupParameter("Thickness")?.AsDouble() ?? 0); }
            foreach (var f in new[] { 0.5, 0.25, 0.75 })
            {
                var p = tr.Origin + x * U.Ft(len * f) + (butt ? zz * U.Ft(gap + 1.5) + y * U.Ft(thk / 2) : zz * U.Ft(Math.Max(1.5, 0.4 * leg)) - y * U.Ft(1.5));
                var hit = new FilteredElementCollector(doc, candidates).WherePasses(new ElementIntersectsSolidFilter(Probe.Cube(p, 1.0))).FirstElementId();
                if (hit != null && hit != ElementId.InvalidElementId) return hit;
            }
            return null;
        }

        /// <summary>Record state key: shop joints that are not modelled as welds, "id,id;id,id" (TubeMulti: arm plates butt
        /// welded to the central ring).</summary>
        public const string JointsKey = "shop.joints";

        /// <summary>Writes Ook Ship Mark on the parts and members of the connection. Returns notes for the status.</summary>
        public static List<Check> Assign(Document doc, ConnectionRecord rec, Dictionary<string, int> counts = null)
        {
            var notes = new List<Check>();
            var members = rec.Members.Select(doc.GetElement).ToList();
            if (members.Any(m => m == null)) return notes;
            var parts = rec.Parts.Where(id => !rec.Members.Contains(id)).Select(doc.GetElement).Where(e => e != null).ToList();
            var parent = new Dictionary<ElementId, ElementId>();
            ElementId Find(ElementId a) { while (parent.TryGetValue(a, out var p) && p != a) a = p; return a; }
            void Union(ElementId a, ElementId b) { var ra = Find(a); var rb = Find(b); if (ra != rb) parent[rb] = ra; }
            foreach (var e in members.Concat(parts)) parent[e.Id] = e.Id;

            var candidates = members.Concat(parts).Where(e => !Probe.IsBolt(e)).Select(e => e.Id).ToList();
            int unknown = 0;
            foreach (var w in parts.Where(Probe.IsWeld).Cast<FamilyInstance>())
            {
                if (Probe.IsSiteWeld(w)) continue;
                var host = w.Host?.Id;
                if (host != null && parent.ContainsKey(host)) Union(host, w.Id);
                var other = Other(doc, w, candidates.Where(c => c != w.Id && c != host).ToList());
                if (other != null) Union(other, w.Id);
                else unknown++;
            }
            if (unknown > 0) Log.Write($"Marks {rec.Id}: {unknown} shop weld(s) joined to no second part");
            // shop butt welds that are not modelled (plates welded edge to edge in one plane): pairs of part ids in the record
            foreach (var pair in rec.State.S(JointsKey).Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                var ab = pair.Split(',');
                if (ab.Length != 2 || !long.TryParse(ab[0], out var a) || !long.TryParse(ab[1], out var b)) continue;
                var ea = parent.Keys.FirstOrDefault(k => Ids.Value(k) == a); var eb = parent.Keys.FirstOrDefault(k => Ids.Value(k) == b);
                if (ea != null && eb != null) Union(ea, eb);
            }

            // label of every shipping piece: the first member in it (the column comes first)
            var label = new Dictionary<ElementId, string>();
            for (int i = members.Count - 1; i >= 0; i--) label[Find(members[i].Id)] = MemberMark(members[i], i == 0);
            var roots = members.Select(m => Find(m.Id)).ToList();
            if (roots.Distinct().Count() < roots.Count)
                notes.Add(new Check(Severity.Warning, "The beam is shop-welded to the column: they ship as one piece. Make the beam welds Site if the beam ships separately."));

            int nLoose = 0, nSite = 0; var perMark = new Dictionary<string, int>();
            foreach (var e in parts)
            {
                string v;
                if (Probe.IsBolt(e) || (Probe.IsWeld(e) && Probe.IsSiteWeld(e))) { v = ShopParams.Site; nSite++; }
                else if (label.TryGetValue(Find(e.Id), out var l)) { v = l; perMark[l] = perMark.TryGetValue(l, out var n) ? n + 1 : 1; }
                else { v = ShopParams.Loose; nLoose++; }
                ShopParams.Set(e, ShopParams.MarkGuid, v);
            }
            for (int i = 0; i < members.Count; i++) ShopParams.Set(members[i], ShopParams.MarkGuid, label[Find(members[i].Id)]);
            if (counts != null)
            {
                foreach (var kv in perMark) counts[kv.Key] = kv.Value;
                counts[ShopParams.Loose] = nLoose; counts[ShopParams.Site] = nSite;
            }
            return notes;
        }
    }

    /// <summary>
    /// Connection status: Errors (red) when a check fails, a part is missing, a member was deleted or changed so the
    /// connection no longer fits, or a bolt clashes; Warnings (yellow) for warning checks, erection notes and build notes;
    /// OK (green) otherwise. Written to "Ook Status" on the parts and kept in the connection record; colours are element
    /// overrides in the view (they win over the section colour filters).
    /// </summary>
    public static class Status
    {
        public const string Key = "status", NotesKey = "status.notes", BuildKey = "build.notes", PartsKey = "parts", MarksKey = "marks";
        static readonly Color Green = new Color(96, 170, 96), Yellow = new Color(232, 186, 40), Red = new Color(214, 64, 52);
        /// <summary>Views where the status colours are shown (this Revit session): rebuilt connections are recoloured there.</summary>
        static readonly HashSet<string> _views = new HashSet<string>();
        static string ViewKey(Document doc, View v) => doc.PathName + "|" + doc.Title + "|" + Ids.Value(v.Id);

        /// <summary>Build notes (Flow.Warnings) as checks: parts that were not made are errors, a lengthened beam is
        /// information, the rest are warnings.</summary>
        public static Severity Classify(string note)
        {
            var n = note ?? "";
            if (n.Contains("not created") || n.Contains("was not cut") || n.Contains("were not created") || n.Contains("was not fitted")) return Severity.Error;
            if (n.Contains("lengthened along its axis")) return Severity.Info;
            return Severity.Warning;
        }

        public static string Word(Severity s) => s == Severity.Error ? ShopParams.Err : s == Severity.Warning ? ShopParams.Warn : ShopParams.Ok;
        public static Severity Of(ConnectionRecord r) =>
            r.State.S(Key) == ShopParams.Err ? Severity.Error : r.State.S(Key) == ShopParams.Warn ? Severity.Warning : Severity.Ok;

        /// <summary>Stores the status in the record and writes it on the parts. Returns the overall level.</summary>
        public static Severity Store(Document doc, ConnectionRecord rec, IEnumerable<Check> checks)
        {
            var list = checks.Where(c => c.Level == Severity.Warning || c.Level == Severity.Error).ToList();
            var lvl = list.Any(c => c.Level == Severity.Error) ? Severity.Error : list.Count > 0 ? Severity.Warning : Severity.Ok;
            rec.State[Key] = Word(lvl);
            rec.State[NotesKey] = string.Join(" ¦ ", list.OrderByDescending(c => c.Level).Select(c => c.Text).Distinct().Take(20));
            foreach (var id in rec.Parts) ShopParams.Set(doc.GetElement(id), ShopParams.StatusGuid, Word(lvl));
            return lvl;
        }

        /// <summary>Called by Flow.Run inside the build transaction, after Build: erection checks, marks and status.
        /// Never throws. New notes are added to Flow.Warnings so the build report shows them.</summary>
        public static void AfterBuild(Document doc, IConnectionType type, object ctx, ParamSet p, ConnectionRecord rec, IEnumerable<string> buildNotes)
        {
            try
            {
                doc.Regenerate();
                var checks = new List<Check>();
                try { checks.AddRange(type.Evaluate(ctx, new ParamSet(p))); } catch (Exception ex) { Log.Write("Status checks: " + ex.Message); }
                var notes = buildNotes.Distinct().ToList();
                rec.State[BuildKey] = string.Join(" ¦ ", notes.Take(20));
                rec.State[PartsKey] = rec.Parts.Count.ToString();
                checks.AddRange(notes.Select(n => new Check(Classify(n), n)));
                var extra = new List<Check>();
                try { extra.AddRange(Neighbours.AfterBuild(doc, rec)); } catch (Exception ex) { Log.Write("Neighbours: " + ex); }
                try { extra.AddRange(Erection.Check(doc, rec)); } catch (Exception ex) { Log.Write("Erection checks: " + ex); }
                try
                {
                    var counts = new Dictionary<string, int>();
                    extra.AddRange(Marks.Assign(doc, rec, counts));
                    rec.State[MarksKey] = string.Join("; ", counts.Select(kv => kv.Key + ":" + kv.Value));
                }
                catch (Exception ex) { Log.Write("Marks: " + ex); }
                foreach (var c in extra)
                    if (!Flow.Warnings.Contains(c.Text)) Flow.Warnings.Add(c.Text);
                checks.AddRange(extra);
                var lvl = Store(doc, rec, checks);
                Log.Write($"Status {Registry.Code(rec.Kind) ?? rec.Kind} {rec.Id}: {Word(lvl)}; marks {rec.State.S(MarksKey)}" + (rec.State.S(NotesKey) == "" ? "" : " — " + rec.State.S(NotesKey)));
            }
            catch (Exception ex) { Log.Write("Status: " + ex); }
        }

        /// <summary>Checks a stored connection again against the current model (members may have changed since it was built).</summary>
        public static List<Check> Recheck(Document doc, ConnectionRecord r)
        {
            var res = new List<Check>();
            var members = r.Members.Select(doc.GetElement).ToList();
            if (members.Any(m => m == null)) { res.Add(new Check(Severity.Error, "A member of this connection was deleted.")); return res; }
            int before = r.State.I(PartsKey, -1);
            if (before > r.Parts.Count) res.Add(new Check(Severity.Error, $"Parts of the connection were deleted: {before - r.Parts.Count}"));
            if (!Registry.Types.TryGetValue(r.Kind, out var type)) { res.Add(new Check(Severity.Warning, $"The plugin for '{r.Kind}' is not installed.")); return res; }
            try
            {
                var ctx = type.Analyze(doc, members);
                res.AddRange(type.Evaluate(ctx, new ParamSet(r.Params)));
            }
            catch (OokException ex) { res.Add(new Check(Severity.Error, "The members no longer fit this connection: " + ex.Message)); }
            catch (Exception ex) { Log.Write("Recheck: " + ex); res.Add(new Check(Severity.Error, "Check failed: " + ex.Message)); }
            foreach (var n in r.State.S(BuildKey).Split(new[] { " ¦ " }, StringSplitOptions.RemoveEmptyEntries)) res.Add(new Check(Classify(n), n));
            try { res.AddRange(Neighbours.Check(doc, r)); } catch (Exception ex) { Log.Write("Neighbours: " + ex); }
            try { res.AddRange(Erection.Check(doc, r)); } catch (Exception ex) { Log.Write("Erection checks: " + ex); }
            try { res.AddRange(Marks.Assign(doc, r)); } catch (Exception ex) { Log.Write("Marks: " + ex); }
            return res;
        }

        static ElementId _solid;
        static ElementId Solid(Document doc)
        {
            if (_solid != null && doc.GetElement(_solid) is FillPatternElement) return _solid;
            var fp = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                .FirstOrDefault(p => p.GetFillPattern().IsSolidFill && p.GetFillPattern().Target == FillPatternTarget.Drafting);
            _solid = fp?.Id;
            return _solid;
        }

        public static bool CanColor(View v) => v != null && !v.IsTemplate && v.AreGraphicsOverridesAllowed()
            && v.ViewType != ViewType.Schedule && v.ViewType != ViewType.DrawingSheet && v.ViewType != ViewType.Legend && v.ViewType != ViewType.DraftingView;

        static OverrideGraphicSettings Ogs(Document doc, Severity s)
        {
            var c = s == Severity.Error ? Red : s == Severity.Warning ? Yellow : Green;
            var o = new OverrideGraphicSettings();
            var solid = Solid(doc);
            if (solid != null)
            {
                o.SetSurfaceForegroundPatternId(solid); o.SetSurfaceForegroundPatternColor(c);
                o.SetCutForegroundPatternId(solid); o.SetCutForegroundPatternColor(c);
            }
            o.SetProjectionLineColor(c); o.SetCutLineColor(c);
            return o;
        }

        static void Paint(Document doc, View v, ConnectionRecord r, bool clear)
        {
            var o = clear ? new OverrideGraphicSettings() : Ogs(doc, Of(r));
            foreach (var id in r.Parts)
                if (doc.GetElement(id) is Element e && !e.ViewSpecific)
                    try { v.SetElementOverrides(id, o); } catch { }
        }

        /// <summary>After a build: recolour the connection if the active view shows status colours (own transaction).</summary>
        public static void Recolor(Document doc, ConnectionRecord rec)
        {
            var v = doc.ActiveView;
            if (!CanColor(v) || !_views.Contains(ViewKey(doc, v))) return;
            using (var t = new Transaction(doc, "Ook: status colours")) { t.Start(); Paint(doc, v, rec, false); t.Commit(); }
        }

        /// <summary>"Connection Status" button: checks every connection again, writes status and marks, colours the active view
        /// and lists the connections with errors and warnings. Pressed again in a coloured view: check again or clear colours.</summary>
        public static Result Command(UIApplication ui)
        {
            var uidoc = ui.ActiveUIDocument; var doc = uidoc.Document; var view = doc.ActiveView;
            var recs = ConnectionStore.All(doc);
            if (recs.Count == 0) { Msg.Info(Lang.T("There are no Ook connections in the model yet. Create one with Beam to Column first.")); return Result.Cancelled; }
            bool can = CanColor(view);
            if (can && _views.Contains(ViewKey(doc, view)))
            {
                var td = new TaskDialog("Ook") { MainInstruction = Lang.T("Status colours are shown in this view."), CommonButtons = TaskDialogCommonButtons.Cancel };
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink1, Lang.T("Check again and refresh the colours"));
                td.AddCommandLink(TaskDialogCommandLinkId.CommandLink2, Lang.T("Clear the status colours"));
                var a = td.Show();
                if (a == TaskDialogResult.CommandLink2)
                {
                    using (var t = new Transaction(doc, "Ook: clear status colours")) { t.Start(); foreach (var r in recs) Paint(doc, view, r, true); t.Commit(); }
                    _views.Remove(ViewKey(doc, view));
                    return Result.Succeeded;
                }
                if (a != TaskDialogResult.CommandLink1) return Result.Cancelled;
            }
            Flow.Warnings.Clear();
            ShopParams.Ensure(doc);
            var rows = new List<(ConnectionRecord r, Severity s, string first)>();
            using (var t = new Transaction(doc, "Ook: connection status"))
            {
                t.Start();
                foreach (var r in recs)
                {
                    var checks = Recheck(doc, r);
                    var lvl = Store(doc, r, checks);
                    ConnectionStore.UpdateState(doc, r);
                    var first = checks.Where(c => c.Level == lvl).Select(c => c.Text).FirstOrDefault() ?? "";
                    rows.Add((r, lvl, first));
                    if (can) Paint(doc, view, r, false);
                }
                t.Commit();
            }
            if (can) _views.Add(ViewKey(doc, view));
            int nE = rows.Count(x => x.s == Severity.Error), nW = rows.Count(x => x.s == Severity.Warning), nOk = rows.Count - nE - nW;
            string Where(ConnectionRecord r) => (Registry.Code(r.Kind) ?? r.Kind) + " " + string.Join(" / ", r.Members.Select(m => Ids.Value(m).ToString()));
            var lines = rows.Where(x => x.s != Severity.Ok).OrderByDescending(x => x.s)
                .Select(x => (x.s == Severity.Error ? "✖ " : "▲ ") + Where(x.r) + ": " + Lang.T(x.first)).ToList();
            var msg = Lang.T("Connections checked") + ": " + rows.Count + "\n" + Lang.T("OK (green)") + ": " + nOk + "\n"
                    + Lang.T("Warnings (yellow)") + ": " + nW + "\n" + Lang.T("Errors (red)") + ": " + nE;
            if (!can) msg += "\n\n" + Lang.T("The active view cannot show colours; status and marks were written to the parameters.");
            if (nE > 0)
            {
                var ids = rows.Where(x => x.s == Severity.Error).SelectMany(x => x.r.Parts).Where(id => doc.GetElement(id) != null).ToList();
                try { uidoc.Selection.SetElementIds(ids); msg += "\n\n" + Lang.T("The parts of the connections with errors are selected."); } catch { }
            }
            Log.Write(msg + "\n" + string.Join("\n", lines));
            var rep = new TaskDialog("Ook")
            {
                MainInstruction = Lang.T("Connection status"),
                MainContent = msg,
                ExpandedContent = lines.Count == 0 ? Lang.T("No warnings.") : string.Join("\n", lines.Take(40)) + (lines.Count > 40 ? "\n…" : ""),
                FooterText = Lang.T("Parameters") + ": " + ShopParams.StatusName + ", " + ShopParams.MarkName
            };
            rep.Show();
            return Result.Succeeded;
        }
    }
}
