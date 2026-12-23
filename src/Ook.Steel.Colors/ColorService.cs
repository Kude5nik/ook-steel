using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using Ook.Steel.Core;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Colors
{
    public enum ColorGroup { Profile, Plate, Bolt, Weld }

    /// <summary>How colours are given: by what a part does (columns, beams, stiffeners, plates...) or by its section and thickness.</summary>
    public enum ColorMode { Role, Section }

    /// <summary>One colour entry: a view filter that matches one family+type (or a whole family for bolts and welds).</summary>
    public class ColorEntry
    {
        public string Key;          // "T|family|type" or "F|family"
        public ElementId FilterId;
        public Rgb Color;
    }

    /// <summary>A type (or family, for bolts/welds) that can carry a colour.</summary>
    public class ColorTarget
    {
        public string Key, Family, TypeName, CategoryName, Role;   // Role: "" = plates that have none yet (built by an older version)
        public ElementId CategoryId;
        public ColorGroup Group;
        public int Count;           // instances in the model
    }

    /// <summary>
    /// Section colours are view filters ("OOK Color - family - type") with a solid surface/cut fill.
    /// Element materials and parameters are never touched, so schedules stay as they are.
    /// The colour of each filter is stored once in the model (DataStorage), so every view gets the same colour.
    /// </summary>
    public static class ColorService
    {
        public const string Prefix = "OOK Color - ";
        static readonly Guid SchemaGuid = new Guid("b7e2a4d1-5c3f-4e8a-9a61-3d2f8c0b7e55");
        const string FData = "Data";
        static readonly BuiltInCategory[] Cats = { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructuralColumns, BuiltInCategory.OST_StructConnections };

        // ---------- storage ----------
        static Schema GetSchema()
        {
            var s = Schema.Lookup(SchemaGuid);
            if (s != null) return s;
            var b = new SchemaBuilder(SchemaGuid);
            b.SetSchemaName("OokSectionColors");
            try { if (SchemaBuilder.VendorIdIsValid("OokSteel")) b.SetVendorId("OokSteel"); } catch { }
            b.SetReadAccessLevel(AccessLevel.Public);
            b.SetWriteAccessLevel(AccessLevel.Public);
            b.AddSimpleField(FData, typeof(string));
            return b.Finish();
        }

        static DataStorage FindStorage(Document doc)
        {
            var s = GetSchema();
            return new FilteredElementCollector(doc).OfClass(typeof(DataStorage)).Cast<DataStorage>()
                .FirstOrDefault(d => d.GetEntity(s).IsValid());
        }

        const string ModeKey = "#mode";
        /// <summary>Mode of the colours in the model; null when it has none.</summary>
        public static ColorMode? ModeOf(Document doc)
        {
            var ds = FindStorage(doc); if (ds == null) return null;
            var line = (ds.GetEntity(GetSchema()).Get<string>(FData) ?? "").Split('\n').FirstOrDefault(l => l.StartsWith(ModeKey + "\t", StringComparison.Ordinal));
            if (line != null) return line.EndsWith("\t0", StringComparison.Ordinal) ? ColorMode.Role : ColorMode.Section;
            return Load(doc).Count > 0 ? ColorMode.Section : (ColorMode?)null;   // coloured by a version that had only this mode
        }

        /// <summary>Entries whose filter still exists. Lines: key \t filterId \t packed colour.</summary>
        public static Dictionary<string, ColorEntry> Load(Document doc)
        {
            var map = new Dictionary<string, ColorEntry>();
            var ds = FindStorage(doc);
            if (ds == null) return map;
            var text = ds.GetEntity(GetSchema()).Get<string>(FData) ?? "";
            foreach (var line in text.Split('\n'))
            {
                var p = line.Split('\t');
                if (p.Length != 3) continue;
                if (!long.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id)) continue;
                if (!int.TryParse(p[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var c)) continue;
                var fid = Ids.Make(id);
                if (!(doc.GetElement(fid) is ParameterFilterElement)) continue; // filter deleted by the user
                map[p[0]] = new ColorEntry { Key = p[0], FilterId = fid, Color = Rgb.FromPacked(c) };
            }
            return map;
        }

        /// <summary>Keys whose colour the user removed by hand: they are not given back when a connection is built.</summary>
        public static HashSet<string> Removed(Document doc)
        {
            var ds = FindStorage(doc); if (ds == null) return new HashSet<string>();
            return new HashSet<string>((ds.GetEntity(GetSchema()).Get<string>(FData) ?? "").Split('\n').Where(l => l.EndsWith(RemovedMark, StringComparison.Ordinal)).Select(l => l.Substring(0, l.Length - RemovedMark.Length)));
        }
        const string RemovedMark = "\t-2\t0";

        /// <summary>Must be called inside a transaction.</summary>
        public static void Save(Document doc, Dictionary<string, ColorEntry> map, ColorMode mode, IEnumerable<string> removed = null)
        {
            var off = (removed ?? Removed(doc)).Where(k => !map.ContainsKey(k)).Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
            var s = GetSchema();
            var ds = FindStorage(doc) ?? DataStorage.Create(doc);
            var e = new Entity(s);
            e.Set(FData, ModeKey + "\t-1\t" + (int)mode + "\n" + string.Join("\n", map.Values.OrderBy(v => v.Key, StringComparer.Ordinal)
                .Select(v => v.Key + "\t" + Ids.Value(v.FilterId).ToString(CultureInfo.InvariantCulture) + "\t" + v.Color.Packed.ToString(CultureInfo.InvariantCulture)).Concat(off.Select(k => k + RemovedMark))));
            ds.SetEntity(e);
        }

        // ---------- what can be coloured ----------
        public static ColorGroup GroupOf(string family, ElementId catId)
        {
            if (family == FamilyService.WeldName || WeldRingFamily.IsRing(family) || WeldButtFamily.IsButt(family)) return ColorGroup.Weld;
            if (FamilyService.BoltNames.Contains(family)) return ColorGroup.Bolt;
            if (FamilyService.PlateNames.Contains(family)) return ColorGroup.Plate;
            return ColorGroup.Profile;
        }

        static bool WholeFamily(ColorGroup g) => g == ColorGroup.Bolt || g == ColorGroup.Weld;

        /// <summary>By role: plates and angles of connections go by "Ook Part Role", everything else as in the other mode.</summary>
        public static ColorTarget TargetOf(Element e, FamilySymbol sym, ColorMode mode)
        {
            var t = TargetOf(sym);
            if (t == null || mode != ColorMode.Role) return t;
            string role = e?.get_Parameter(ShopParams.RoleGuid)?.AsString() ?? "";
            if (t.Group != ColorGroup.Plate && role == "") return t;
            return new ColorTarget { Family = t.Family, TypeName = "", Role = role, Group = ColorGroup.Plate, CategoryId = t.CategoryId, CategoryName = t.CategoryName, Key = "R|" + role };
        }

        /// <summary>Role mode: every role gets its filter at once, also the ones no part has yet, so that connections built later are coloured
        /// without opening the window again; and "Plates without a role" is made to match only them (created while the model had no role
        /// parameter, it matched every plate, Pavel 2026-12-23). skip: keys whose colour was just removed by hand. Inside a transaction;
        /// needs ShopParams.Ensure before. Returns the number of new filters.</summary>
        public static int CompleteRoles(Document doc, Dictionary<string, ColorEntry> map, ISet<string> skip)
        {
            if (SharedParameterElement.Lookup(doc, ShopParams.RoleGuid) == null) return 0;
            var cat = Category.GetCategory(doc, BuiltInCategory.OST_StructConnections); int n = 0;
            var plate = FamilyService.Find(doc, FamilyService.PlateNames);
            if (plate != null && map.TryGetValue("R|", out var none) && doc.GetElement(none.FilterId) is ParameterFilterElement f)
            {
                var cats = new HashSet<ElementId>(f.GetCategories());
                f.SetElementFilter(BuildRule(doc, new ColorTarget { Family = plate.Name, TypeName = "", Role = "", Group = ColorGroup.Plate, CategoryName = cat.Name, Key = "R|" }, cats));
            }
            foreach (var role in PartRole.All)
            {
                var t = new ColorTarget { Family = "", TypeName = "", Role = role, Group = ColorGroup.Plate, CategoryId = cat.Id, CategoryName = cat.Name, Key = "R|" + role };
                if (map.ContainsKey(t.Key) || skip.Contains(t.Key)) continue;
                map[t.Key] = CreateFilter(doc, t, Palette.Role(role)); n++;
            }
            return n;
        }

        public static ColorTarget TargetOf(FamilySymbol sym)
        {
            var cat = sym?.Category;
            if (cat == null || !Cats.Any(c => Ids.Value(cat.Id) == (long)c)) return null;
            var fam = WeldButtFamily.IsButt(sym.FamilyName) ? WeldButtFamily.Prefix : sym.FamilyName;   // one family per seam size: one entry
            var g = GroupOf(fam, cat.Id);
            return new ColorTarget
            {
                Family = fam, TypeName = WholeFamily(g) ? "" : sym.Name, Group = g,
                CategoryId = cat.Id, CategoryName = cat.Name,
                Key = WholeFamily(g) ? "F|" + fam : "T|" + fam + "|" + sym.Name,
            };
        }

        /// <summary>All colourable types (bolts and welds as one entry per family) with instance counts.</summary>
        public static List<ColorTarget> AllTargets(Document doc, ColorMode mode)
        {
            if (mode == ColorMode.Role)
            {
                var all = AllTargets(doc, ColorMode.Section).Where(t => t.Group != ColorGroup.Plate).ToDictionary(t => t.Key);
                foreach (var t in all.Values) t.Count = 0;
                foreach (var e in new FilteredElementCollector(doc).WherePasses(new ElementMulticategoryFilter(Cats.ToList())).WhereElementIsNotElementType())
                {
                    var t = TargetOf(e, doc.GetElement(e.GetTypeId()) as FamilySymbol, mode);
                    if (t == null) continue;
                    if (all.TryGetValue(t.Key, out var have)) have.Count++; else { t.Count = 1; all[t.Key] = t; }
                }
                return Sorted(all.Values);
            }
            var counts = new Dictionary<long, int>();
            var multi = new ElementMulticategoryFilter(Cats.ToList());
            foreach (var e in new FilteredElementCollector(doc).WherePasses(multi).WhereElementIsNotElementType())
            {
                var t = e.GetTypeId();
                if (t == ElementId.InvalidElementId) continue;
                counts.TryGetValue(Ids.Value(t), out var n); counts[Ids.Value(t)] = n + 1;
            }
            var res = new Dictionary<string, ColorTarget>();
            foreach (var sym in new FilteredElementCollector(doc).WherePasses(multi).WhereElementIsElementType().OfType<FamilySymbol>())
            {
                var t = TargetOf(sym);
                if (t == null) continue;
                counts.TryGetValue(Ids.Value(sym.Id), out var n);
                if (res.TryGetValue(t.Key, out var have)) have.Count += n;
                else { t.Count = n; res[t.Key] = t; }
            }
            return Sorted(res.Values);
        }

        static List<ColorTarget> Sorted(IEnumerable<ColorTarget> l) =>
            l.OrderBy(t => t.Group).ThenBy(t => t.CategoryName).ThenBy(t => t.Family).ThenBy(t => t.TypeName, NaturalComparer.Instance).ThenBy(t => t.Role ?? "", StringComparer.Ordinal).ToList();

        public static Rgb NextColor(ColorTarget t, Dictionary<string, ColorEntry> map, ColorMode mode)
        {
            var g = t.Group;
            if (mode == ColorMode.Role)
            {
                if (g == ColorGroup.Weld) return Palette.RoleWeld;
                if (g == ColorGroup.Bolt) return Palette.RoleBolt;
                if (g == ColorGroup.Plate) return Palette.Role(t.Role);
                bool col = Ids.Value(t.CategoryId) == (long)BuiltInCategory.OST_StructuralColumns;
                return Palette.NextFree(col ? (Func<int, Rgb>)Palette.Column : Palette.Beam, new HashSet<int>(map.Values.Select(v => v.Color.Packed)));
            }
            if (g == ColorGroup.Weld) return Palette.Weld;
            if (g == ColorGroup.Bolt) return Palette.Bolt;
            var used = new HashSet<int>(map.Values.Select(v => v.Color.Packed));
            return Palette.NextFree(g == ColorGroup.Plate ? (Func<int, Rgb>)Palette.Plate : Palette.Profile, used);
        }

        // ---------- filters ----------
        static readonly char[] Bad = "\\:{}[]|;<>?`~".ToCharArray();
        static string Clean(string s) => new string(s.Select(c => Bad.Contains(c) || char.IsControl(c) ? '_' : c).ToArray()).Trim();

        static FilterRule Eq(BuiltInParameter p, string v) => EqText(new ElementId(p), v);
        static FilterRule EqText(ElementId p, string v)
        {
#if REVIT2022
            return ParameterFilterRuleFactory.CreateEqualsRule(p, v, true);
#else
            return ParameterFilterRuleFactory.CreateEqualsRule(p, v);
#endif
        }

        static FilterRule Begins(BuiltInParameter p, string v)
        {
#if REVIT2022
            return ParameterFilterRuleFactory.CreateBeginsWithRule(new ElementId(p), v, true);
#else
            return ParameterFilterRuleFactory.CreateBeginsWithRule(new ElementId(p), v);
#endif
        }

        /// <summary>Filter that matches the target, preferring family + type name; falls back to what Revit accepts.</summary>
        static ElementFilter BuildRule(Document doc, ColorTarget t, ISet<ElementId> cats)
        {
            var candidates = new List<ElementFilter>();
            if (t.Role != null)
            {
                var spe = SharedParameterElement.Lookup(doc, ShopParams.RoleGuid);
                if (t.Role != "" && spe != null) candidates.Add(new ElementParameterFilter(EqText(spe.Id, t.Role)));
                if (t.Role == "")
                {
                    foreach (var fp in new[] { BuiltInParameter.ALL_MODEL_FAMILY_NAME, BuiltInParameter.SYMBOL_FAMILY_NAME_PARAM })
                    {
                        var fam = new ElementParameterFilter(Eq(fp, t.Family));
                        if (spe == null) candidates.Add(fam);
                        else candidates.Add(new LogicalAndFilter(new List<ElementFilter> { fam, new ElementParameterFilter(ParameterFilterRuleFactory.CreateHasNoValueParameterRule(spe.Id)) }));
                    }
                }
            }
            else
            if (t.Family == WeldButtFamily.Prefix)
            {
                candidates.Add(new ElementParameterFilter(Begins(BuiltInParameter.ALL_MODEL_FAMILY_NAME, t.Family)));
                candidates.Add(new ElementParameterFilter(Begins(BuiltInParameter.SYMBOL_FAMILY_NAME_PARAM, t.Family)));
            }
            else if (WholeFamily(t.Group))
            {
                candidates.Add(new ElementParameterFilter(Eq(BuiltInParameter.ALL_MODEL_FAMILY_NAME, t.Family)));
                candidates.Add(new ElementParameterFilter(Eq(BuiltInParameter.SYMBOL_FAMILY_NAME_PARAM, t.Family)));
            }
            else
            {
                foreach (var fp in new[] { BuiltInParameter.ALL_MODEL_FAMILY_NAME, BuiltInParameter.SYMBOL_FAMILY_NAME_PARAM })
                    foreach (var tp in new[] { BuiltInParameter.ALL_MODEL_TYPE_NAME, BuiltInParameter.SYMBOL_NAME_PARAM })
                        candidates.Add(new LogicalAndFilter(new List<ElementFilter> { new ElementParameterFilter(Eq(fp, t.Family)), new ElementParameterFilter(Eq(tp, t.TypeName)) }));
                candidates.Add(new ElementParameterFilter(Eq(BuiltInParameter.ALL_MODEL_TYPE_NAME, t.TypeName)));
                candidates.Add(new ElementParameterFilter(Eq(BuiltInParameter.SYMBOL_NAME_PARAM, t.TypeName)));
            }
            for (int i = 0; i < candidates.Count; i++)
            {
                bool ok;
                try { ok = ParameterFilterElement.ElementFilterIsAcceptableForParameterFilterElement(doc, cats, candidates[i]); } catch { ok = false; }
                if (ok)
                {
                    if (i > 0) Log.Write($"Colors: filter for {t.Key} uses fallback rule #{i}");
                    return candidates[i];
                }
            }
            throw new OokException("Revit does not accept a view filter by family/type name for " + t.CategoryName + ".");
        }

        /// <summary>Creates the view filter for a target. Must be called inside a transaction.</summary>
        public static ColorEntry CreateFilter(Document doc, ColorTarget t, Rgb color)
        {
            var cats = new HashSet<ElementId> { t.CategoryId };
            if (!string.IsNullOrEmpty(t.Role)) foreach (var c in Cats) cats.Add(new ElementId(c));
            var rule = BuildRule(doc, t, cats);
            var baseName = Clean(Prefix + (t.Role == null ? t.Family + (t.TypeName == "" ? "" : " - " + t.TypeName) : t.Role == "" ? "Plates without a role" : t.Role));
            var name = baseName;
            for (int i = 2; !ParameterFilterElement.IsNameUnique(doc, name); i++) name = baseName + " (" + i + ")";
            var f = ParameterFilterElement.Create(doc, name, cats, rule);
            return new ColorEntry { Key = t.Key, FilterId = f.Id, Color = color };
        }

        public static ElementId Solid(Document doc)
        {
            var fp = new FilteredElementCollector(doc).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>()
                .FirstOrDefault(p => p.GetFillPattern().IsSolidFill);
            if (fp == null) throw new OokException("The model has no solid fill pattern.");
            return fp.Id;
        }

        public static OverrideGraphicSettings Overrides(ElementId solid, Rgb c)
        {
            var col = new Color(c.R, c.G, c.B);
            var o = new OverrideGraphicSettings();
            o.SetSurfaceForegroundPatternId(solid); o.SetSurfaceForegroundPatternColor(col);
            o.SetCutForegroundPatternId(solid); o.SetCutForegroundPatternColor(col);
            return o;
        }

        static readonly ElementId FiltersParam = new ElementId(BuiltInParameter.VIS_GRAPHICS_FILTERS);

        /// <summary>The element whose filters are shown in the view: its template when the template controls filters.</summary>
        public static View FilterHolder(Document doc, View v)
        {
            if (v == null || v.IsTemplate) return v;
            if (v.ViewTemplateId != ElementId.InvalidElementId && doc.GetElement(v.ViewTemplateId) is View tpl)
            {
                if (!tpl.GetNonControlledTemplateParameterIds().Contains(FiltersParam)) return tpl;
            }
            return v;
        }

        public static bool CanColor(View v) => v != null && !v.IsTemplate && v.AreGraphicsOverridesAllowed()
            && v.ViewType != ViewType.Schedule && v.ViewType != ViewType.DrawingSheet && v.ViewType != ViewType.Legend && v.ViewType != ViewType.DraftingView;

        /// <summary>Adds missing colour filters to a view (or its template). Existing ones keep their overrides unless overwrite.</summary>
        public static int ApplyTo(Document doc, View holder, IEnumerable<ColorEntry> entries, bool overwrite)
        {
            int n = 0;
            var solid = Solid(doc);
            var have = new HashSet<long>(holder.GetFilters().Select(Ids.Value));
            foreach (var e in entries)
            {
                bool had = have.Contains(Ids.Value(e.FilterId));
                if (had && !overwrite) continue;
                try
                {
                    if (!had) holder.AddFilter(e.FilterId);
                    holder.SetFilterOverrides(e.FilterId, Overrides(solid, e.Color));
                    holder.SetFilterVisibility(e.FilterId, true);
                    n++;
                }
                catch (Exception ex) { Log.Write($"Colors: cannot apply {e.Key} to view '{holder.Name}': {ex.Message}"); }
            }
            return n;
        }

        /// <summary>Hidden Line shows the filter colours (Realistic does not); Coarse draws framing as lines, so go to Fine.</summary>
        public static void ShowColorsIn(View view)
        {
            try { if (view.DisplayStyle != DisplayStyle.HLR) view.DisplayStyle = DisplayStyle.HLR; }
            catch (Exception ex) { Log.Write("Colors: cannot switch to Hidden Line (view template?): " + ex.Message); }
            try { if (view.DetailLevel == ViewDetailLevel.Coarse) view.DetailLevel = ViewDetailLevel.Fine; }
            catch (Exception ex) { Log.Write("Colors: cannot change detail level: " + ex.Message); }
        }

        /// <summary>Views (or their templates) that already show any OOK colour filter.</summary>
        public static List<View> ColoredHolders(Document doc, Dictionary<string, ColorEntry> map)
        {
            var ids = new HashSet<long>(map.Values.Select(v => Ids.Value(v.FilterId)));
            if (ids.Count == 0) return new List<View>();
            var res = new Dictionary<long, View>();
            foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate || CanColor(v)))
            {
                var h = v.IsTemplate ? v : FilterHolder(doc, v);
                if (h == null || res.ContainsKey(Ids.Value(h.Id))) continue;
                if (SafeFilters(h).Any(f => ids.Contains(Ids.Value(f)))) res[Ids.Value(h.Id)] = h;
            }
            return res.Values.ToList();
        }

        /// <summary>Self test: gives every part in the model its role colour in one view (inside a transaction).</summary>
        public static void PaintByRole(Document doc, View view)
        {
            var map = new Dictionary<string, ColorEntry>();
            foreach (var t in AllTargets(doc, ColorMode.Role).Where(t => t.Count > 0)) map[t.Key] = CreateFilter(doc, t, NextColor(t, map, ColorMode.Role));
            ApplyTo(doc, view, map.Values, true);
        }

        static ICollection<ElementId> SafeFilters(View v) { try { return v.GetFilters(); } catch { return new List<ElementId>(); } }

        /// <summary>After a connection is built (inside its transaction group): when the model is coloured, types and roles that have no filter yet
        /// get one in every view that shows colours, so that a new connection never stays half coloured (Pavel 2026-12-23). A model without
        /// colours, and colours removed by hand, stay as they are.</summary>
        public static void AfterBuild(Document doc, ConnectionRecord rec)
        {
            var map = Load(doc); if (map.Count == 0 || !(ModeOf(doc) is ColorMode mode)) return;
            var off = Removed(doc); var targets = new Dictionary<string, ColorTarget>();
            foreach (var id in rec.Members.Concat(rec.Parts))
            {
                var el = doc.GetElement(id); if (el == null) continue;
                var tg = TargetOf(el, doc.GetElement(el.GetTypeId()) as FamilySymbol, mode);
                if (tg != null && !map.ContainsKey(tg.Key) && !off.Contains(tg.Key)) targets[tg.Key] = tg;
            }
            bool wide = mode == ColorMode.Role && map.TryGetValue("R|", out var none) && doc.GetElement(none.FilterId) is ParameterFilterElement f && !(f.GetElementFilter() is LogicalAndFilter);
            if (targets.Count == 0 && !wide) return;
            var holders = ColoredHolders(doc, map); if (holders.Count == 0) return;
            using (var t = new Transaction(doc, "Ook: section colors"))
            {
                t.Start();
                var had = new HashSet<string>(map.Keys);
                if (wide) CompleteRoles(doc, map, off);
                foreach (var tg in targets.Values) if (!map.ContainsKey(tg.Key)) map[tg.Key] = CreateFilter(doc, tg, NextColor(tg, map, mode));
                var added = map.Values.Where(e => !had.Contains(e.Key)).ToList();
                foreach (var h in holders) ApplyTo(doc, h, added, false);
                Save(doc, map, mode);
                t.Commit();
                Log.Write($"Colors: {added.Count} new colour(s): " + string.Join(", ", added.Select(a => a.Key + "=" + a.Color)));
            }
        }
    }

    /// <summary>Natural sort so 20Б1 comes before 100Б1.</summary>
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
                    var na = a.Substring(si, i - si).TrimStart('0'); var nb = b.Substring(sj, j - sj).TrimStart('0');
                    int c = na.Length != nb.Length ? na.Length.CompareTo(nb.Length) : string.CompareOrdinal(na, nb);
                    if (c != 0) return c;
                }
                else
                {
                    int c = char.ToLowerInvariant(a[i]).CompareTo(char.ToLowerInvariant(b[j]));
                    if (c != 0) return c;
                    i++; j++;
                }
            }
            return (a.Length - i).CompareTo(b.Length - j);
        }
    }
}
