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
            EnsureNames(doc);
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

        public static readonly Guid MassGuid = new Guid("0f3e6a52-7c1d-4b8e-9a51-3d2c6e8b4a04"), SizeGuid = new Guid("0f3e6a52-7c1d-4b8e-9a51-3d2c6e8b4a05"), TotalGuid = new Guid("0f3e6a52-7c1d-4b8e-9a51-3d2c6e8b4a06");
        public static readonly Guid WeldStandardGuid = new Guid("0f3e6a52-7c1d-4b8e-9a51-3d2c6e8b4a07"), WeldNameGuid = new Guid("0f3e6a52-7c1d-4b8e-9a51-3d2c6e8b4a08");
        /// <summary>In Pavel's plate and angle families: width, count by running metres (tick), true length. His own schedules calculate with them.</summary>
        public static readonly Guid WidthGuid = new Guid("8f2e4f93-9472-4941-a65d-0ac468fd6a5d"), MetresGuid = new Guid("844a01e2-19fc-4dc5-baa0-a4bda30ef1f6"), TrueLengthGuid = new Guid("b62d0a35-0f0f-432d-9d3d-e821093a7d02");
        public static readonly Guid LengthGuid = new Guid("748a2515-4cc9-4b74-9a69-339a8d65a212"), ClassGuid = new Guid("4d81aeb6-b3dc-41f7-94b3-f4f3716c5ac6"), AssemblyGuid = new Guid("5d369dfb-17a2-4ae2-a1a1-bdfc33ba7405");
        public const string MassName = "Ook Mass", SizeName = "Ook Size", TotalName = "Ook Total Mass";

        /// <summary>What schedules need beside the plugin's own marks (Pavel 2026-12-23: without good schedules nobody uses the plugin). Strength class,
        /// assembly mark and length are the shared parameters of Pavel's plate and angle families, given here to bolts and welds too; the others are written for
        /// every part. Standard and Profile Name are inside the plate, angle and bolt families and must NOT be bound here: his fastener schedule takes
        /// everything that has the parameter Standard, so the welds would come in between the bolts. Welds have their own two.
        /// A Revit schedule takes a parameter once, so the total mass is a second parameter with the same value.</summary>
        static readonly (Guid g, string name, bool type, bool number, BuiltInCategory[] cats, string desc)[] ForSchedules =
        {
            (WeldStandardGuid, "Ook Weld Standard", true, false, new[] { BuiltInCategory.OST_StructConnections }, "Standard of the weld, free text"),
            (WeldNameGuid, "Ook Weld Name", true, false, new[] { BuiltInCategory.OST_StructConnections }, "Name of the weld in schedules, free text"),
            (ClassGuid, ParamNames.StrengthClass, true, false, new[] { BuiltInCategory.OST_StructConnections }, "Strength class of the bolt, free text"),
            (AssemblyGuid, ParamNames.AssemblyMark, false, false, Cats, "Assembly mark, free for the user"),
            (LengthGuid, ParamNames.PlateLength, false, true, new[] { BuiltInCategory.OST_StructConnections }, "Bolt length or weld length, written by Ook Steel"),
            (MassGuid, MassName, false, true, new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructConnections }, "Mass of the plate, angle, bolt set or weld, written by Ook Steel"),
            (TotalGuid, TotalName, false, true, new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructConnections }, "Same value as Ook Mass, for a second column with totals"),
            (SizeGuid, SizeName, false, false, new[] { BuiltInCategory.OST_StructuralFraming, BuiltInCategory.OST_StructConnections }, "Size of the part in one text, written by Ook Steel"),
        };

        /// <summary>Binds the schedule parameters. A project that already has one under another name keeps that name: Revit knows a shared parameter by its
        /// GUID. A binding of the user only gets the missing categories.</summary>
        static void EnsureNames(Document doc)
        {
            string key = "names|" + doc.PathName + "|" + doc.Title;
            if (doc.IsFamilyDocument || _failed.Contains(key)) return;
            List<Category> Of(BuiltInCategory[] cs) => Categories(doc).Where(c => cs.Any(x => Ids.Value(c.Id) == (long)x)).ToList();
            ElementBinding Binding(Guid g) => SharedParameterElement.Lookup(doc, g) is SharedParameterElement s ? doc.ParameterBindings.get_Item(s.GetDefinition()) as ElementBinding : null;
            var missing = ForSchedules.Where(w => { var b = Binding(w.g); return Of(w.cats).Any(c => b?.Categories.Contains(c) != true); }).ToList(); if (missing.Count == 0) return;
            var app = doc.Application; string old = null, tmp = Path.Combine(Path.GetTempPath(), "OokSteel_names_" + Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                old = app.SharedParametersFilename; File.WriteAllText(tmp, ""); app.SharedParametersFilename = tmp;
                var grp = (app.OpenSharedParameterFile() ?? throw new OokException("Shared parameter file could not be opened.")).Groups.Create("Ook");
                foreach (var w in missing)
                    using (var t = new Transaction(doc, "Ook: parameters"))
                        try
                        {
                            t.Start();
                            var own = SharedParameterElement.Lookup(doc, w.g)?.GetDefinition(); var b = Binding(w.g); bool ok;
                            if (b != null) { foreach (var c in Of(w.cats)) b.Categories.Insert(c); ok = doc.ParameterBindings.ReInsert(own, b); }
                            else
                            {
                                var cs = app.Create.NewCategorySet(); foreach (var c in Of(w.cats)) cs.Insert(c);
                                var bind = w.type ? (ElementBinding)app.Create.NewTypeBinding(cs) : app.Create.NewInstanceBinding(cs);
                                ok = own != null && doc.ParameterBindings.Insert(own, bind, GroupTypeId.IdentityData);
                                if (!ok)
                                {
                                    var spec = !w.number ? SpecTypeId.String.Text : w.g == MassGuid || w.g == TotalGuid ? SpecTypeId.Mass : SpecTypeId.Length;
                                    ok = doc.ParameterBindings.Insert(grp.Definitions.Create(new ExternalDefinitionCreationOptions(w.name, spec) { GUID = w.g, UserModifiable = true, Description = w.desc }), bind, GroupTypeId.IdentityData);
                                }
                            }
                            if (!ok) throw new OokException("not added");
                            if (t.Commit() != TransactionStatus.Committed) throw new OokException("rolled back");
                            Log.Write($"Schedule parameter {w.name}: bound as '{SharedParameterElement.Lookup(doc, w.g)?.Name}'");
                        }
                        catch (Exception ex) { _failed.Add(key); if (t.GetStatus() == TransactionStatus.Started) t.RollBack(); Log.Write($"Schedule parameter {w.name}: {ex.Message}"); }
            }
            catch (Exception ex) { _failed.Add(key); Log.Write("Schedule parameters: " + ex); }
            finally
            {
                try { if (old != null) app.SharedParametersFilename = old; } catch (Exception ex) { Log.Write("Shared parameter file not restored: " + ex.Message); }
                try { File.Delete(tmp); } catch { }
            }
        }

        const double Steel = 7850; // kg/m³

        /// <summary>Mass of a bolt without nut and washers, kg: head, shank, thread by its stress area over the length b of EN ISO 4014.</summary>
        public static double BoltKg(FamilySymbol sym, double d, double len)
        {
            double Ty(string s) => U.Mm(FamilyService.TypeLength(sym, s) ?? 0);
            double pitch = d <= 10 ? 0.15 * d : d <= 12 ? 1.75 : d <= 16 ? 2 : d <= 22 ? 2.5 : d <= 27 ? 3 : d <= 33 ? 3.5 : d <= 39 ? 4 : d <= 45 ? 4.5 : d <= 52 ? 5 : d <= 60 ? 5.5 : 6;
            double b = Math.Min(len, 2 * d + (len <= 125 ? 6 : len <= 200 ? 12 : 25)), thread = d - 0.9382 * pitch;
            return (0.866 * Ty("s") * Ty("s") * Ty("k") + Math.PI / 4 * (d * d * (len - b) + thread * thread * b)) * Steel * 1e-9;
        }

        /// <summary>Length, mass and size of every part for schedules, measured from the model: after a build and with every check of the connections, so
        /// a part changed by hand gets its new values there. Inside a transaction.</summary>
        public static void Fill(Document doc, ConnectionRecord rec)
        {
            foreach (var fi in rec.Parts.Where(id => !rec.Members.Contains(id)).Select(doc.GetElement).OfType<FamilyInstance>())
                try
                {
                    double Mm(string n) => U.Mm((ParamNames.Get(fi, n) ?? ParamNames.Get(fi.Symbol, n))?.AsDouble() ?? 0);
                    double Kg(string n) => (ParamNames.Get(fi, n) ?? ParamNames.Get(fi.Symbol, n))?.AsDouble() ?? 0;
                    bool On(string n) => (ParamNames.Get(fi, n) ?? ParamNames.Get(fi.Symbol, n))?.AsInteger() == 1;
                    double mass = GeoUtil.Solids(fi).Sum(s => s.Volume) * 0.0283168466 * Steel, len = 0; string size;
                    if (Probe.IsBolt(fi))
                    {
                        len = Mm(ParamNames.BoltLength); if (len <= 0) continue;     // bolts of the first builds have their own values
                        int washers = (On(ParamNames.WasherHead) ? 1 : 0) + (On(ParamNames.WasherNut) ? 1 : 0), nuts = BlindBolt.Is(fi.Symbol) ? 0 : On(ParamNames.LockNut) ? 2 : 1;
                        // bolts of older builds have the thread counted as full shank
                        if (!BlindBolt.Is(fi.Symbol) && FamilyService.TypeLength(fi.Symbol, "s") > 0 && ParamNames.Get(fi, ParamNames.BoltMass) is Parameter own && !own.IsReadOnly && BoltKg(fi.Symbol, Mm("d"), len) is double kg && Math.Abs(own.AsDouble() - kg) > 1e-4) own.Set(kg);
                        mass = Kg(ParamNames.BoltMass) + nuts * Kg(ParamNames.NutMass) + washers * Kg(ParamNames.WasherMass);
                        size = $"M{U.F(Mm("d"))}x{U.F(len)}";
                        if (!BlindBolt.Is(fi.Symbol)) FamilyService.Name(fi.Symbol, "EN ISO 4014", Lang.T("Bolt") + " M" + U.F(Mm("d")), fi);
                    }
                    else if (Probe.IsWeld(fi) || Probe.IsRing(fi))
                    {
                        len = Mm("Length"); bool butt = WeldButtFamily.IsButt(fi.Symbol.FamilyName);
                        Place.WeldName(fi, butt, Probe.IsSiteWeld(fi));     // welds of older builds get their names here
                        size = (butt ? "t" + U.F(Mm("Thickness")) : "z" + (fi.LookupParameter("Leg")?.AsInteger() ?? 0));     // the length has its own column: schedules add it up
                    }
                    else if (Probe.IsPlate(fi)) size = $"{U.F(U.Mm(fi.Symbol.get_Parameter(FamilyService.ThicknessGuid)?.AsDouble() ?? 0))}x{U.F(Math.Round(Mm(ParamNames.PlateWidth), 1))}x{U.F(Math.Round(Mm(ParamNames.PlateLength), 1))}";
                    else if (fi.Location is LocationCurve) size = "L" + (Schedules.Split(ParamNames.Get(fi.Symbol, ParamNames.ProfileName)?.AsString()) ?? Schedules.Split(fi.Symbol.Name) ?? ("", "")).size;     // the length is a column of its own
                    else continue;
                    if (len > 0 && fi.get_Parameter(LengthGuid) is Parameter pl && !pl.IsReadOnly && Math.Abs(pl.AsDouble() - U.Ft(len)) > 1e-6) pl.Set(U.Ft(len));
                    if (!Probe.IsBolt(fi) && !Probe.IsWeld(fi) && !Probe.IsRing(fi)) mass = Math.Round(mass, 2);     // as shown in schedules: equal parts share a line, count times mass gives the total
                    foreach (var g in new[] { MassGuid, TotalGuid }) if (fi.get_Parameter(g) is Parameter pm && !pm.IsReadOnly && Math.Abs(pm.AsDouble() - mass) > 1e-4) pm.Set(mass);
                    Set(fi, SizeGuid, size);
                    if (Probe.IsBolt(fi) && fi.Symbol.get_Parameter(ClassGuid) is Parameter pc && !pc.IsReadOnly && string.IsNullOrEmpty(pc.AsString())) pc.Set(fi.Symbol.LookupParameter(ParamNames.BoltGrade)?.AsString() ?? "");
                }
                catch (Exception ex) { Log.Write($"Schedule values of {Ids.Value(fi.Id)}: {ex.Message}"); }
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
            return Native.Keep(GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, a, U.Ft(lenMm)));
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
            return Native.Keep(GeometryCreationUtilities.CreateExtrusionGeometry(new List<CurveLoop> { loop }, XYZ.BasisZ, 2 * h));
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
        /// <summary>Round weld round a tube: a family of its own, with Leg and Length like the straight fillet weld.</summary>
        public static bool IsRing(Element e) => WeldRingFamily.IsRing((e as FamilyInstance)?.Symbol?.FamilyName);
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
        /// <summary>Distance of a bolt (axis to surface, at the plate) from a surface that leans toward it by lean mm per mm, so that the socket goes over the nut
        /// or the head: for the automatic sizes, before anything is built. from: how far behind the plate the nut or head starts.</summary>
        public static double SocketRoom(int d, (double e, double m, double h) nut, double lean, double from = 0) =>
            WrenchRadius(nut.e * Math.Sqrt(3) / 2) + 1 + Math.Max(0, lean) * (from + nut.m + nut.h + 8 + WrenchDepth(d));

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

        /// <summary>Another beam that still runs into the column of this connection: nothing is built at its end yet, its own connection will cut it.</summary>
        internal static bool Unfinished(Document doc, ConnectionRecord rec, Element e)
        {
            if (e.Category == null || Ids.Value(e.Category.Id) != (long)BuiltInCategory.OST_StructuralFraming || rec.Members.Count == 0 || rec.Members.Contains(e.Id)) return false;
            var column = rec.Members[0]; var col = doc.GetElement(column);
            return col != null && !ConnectionStore.All(doc).Any(r => r.Members.Count > 1 && r.Members[0] == column && r.Members.Contains(e.Id)) && new ElementIntersectsElementFilter(col).PassesFilter(e);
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
                var clash = Probe.Hits(doc, Probe.Cylinder(p0, a, rClash - 0.5, ext - 1.0), exclude).Where(h => !Unfinished(doc, rec, h)).ToList();
                foreach (var h in clash)
                    add(Severity.Error, $"Erection: bolt {end} clashes with {Name(doc, rec, h)} ({bolt}");
                if (end == "end") continue;
                var room = Probe.Hits(doc, Probe.Cylinder(p0, a, Math.Max(c, rClash + 3), ext - 1.0 + WrenchDepth(d)), exclude)
                    .Where(h => !clash.Any(x => x.Id == h.Id) && !Unfinished(doc, rec, h));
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
        internal static ElementId Other(Document doc, FamilyInstance w, ICollection<ElementId> candidates)
        {
            var tr = w.GetTransform();
            double len = U.Mm(w.LookupParameter("Length")?.AsDouble() ?? 0);
            int leg = w.LookupParameter("Leg")?.AsInteger() ?? 6;
            if (len <= 0 || candidates.Count == 0) return null;
            var y = tr.BasisY.Normalize(); var zz = tr.BasisZ.Normalize(); var x = tr.BasisX.Normalize();
            if (Probe.IsRing(w))   // the tube wall, inside the root of the weld
                return new FilteredElementCollector(doc, candidates).WherePasses(new ElementIntersectsSolidFilter(Probe.Cube(tr.Origin - x * U.Ft(WeldRingFamily.OriginOut + 2) + zz * U.Ft(Math.Max(1.5, 0.4 * leg)), 1.0))).FirstElementId() is ElementId tube && tube != ElementId.InvalidElementId ? tube : null;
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
            foreach (var w in parts.Where(e => Probe.IsWeld(e) || Probe.IsRing(e)).Cast<FamilyInstance>())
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
                if (Probe.IsBolt(e) || ((Probe.IsWeld(e) || Probe.IsRing(e)) && Probe.IsSiteWeld(e))) { v = ShopParams.Site; nSite++; }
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
        static bool Is(Color a, Color b) => a != null && a.IsValid && a.Red == b.Red && a.Green == b.Green && a.Blue == b.Blue;
        static bool Painted(View v, ElementId id) { var c = v.GetElementOverrides(id).ProjectionLineColor; return Is(c, Green) || Is(c, Yellow) || Is(c, Red); }

        /// <summary>The view shows status colours: read from the view itself, so it is known also after a restart of Revit.</summary>
        public static bool Shown(Document doc, View v, IEnumerable<ConnectionRecord> recs) =>
            CanColor(v) && recs.Any(r => r.Parts.Where(id => doc.GetElement(id) is Element e && !e.ViewSpecific).Take(3).Any(id => Painted(v, id)));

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

        /// <summary>State key: the user has looked at the notes of this connection and accepts them (Pavel 2026-12-24).</summary>
        public const string SeenKey = "seen";
        /// <summary>The sizes, the corrections by hand and the notes in one number (FNV-1a: the same in every version of .NET).</summary>
        static string Signature(ConnectionRecord rec, IEnumerable<Check> notes)
        {
            var text = string.Join("|", rec.Params.Where(kv => kv.Key[0] != '_' && kv.Key[0] != '~').OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + "=" + kv.Value)
                .Concat(new[] { rec.State.S(HandEdits.HandKey) }).Concat(notes.Select(c => c.Text).Distinct().OrderBy(t => t, StringComparer.Ordinal)));
            ulong h = 14695981039346656037UL; unchecked { foreach (char c in text) { h ^= c; h *= 1099511628211UL; } }
            return h.ToString("x16");
        }
        /// <summary>"Checked by me" on or off (inside a transaction). Only advice and warnings can be accepted, an error stays red.</summary>
        internal static Severity Accept(Document doc, ConnectionRecord rec, IEnumerable<Check> checks, bool on)
        {
            var list = checks.Where(c => c.Level >= Severity.Warning).ToList();
            if (on) rec.State[SeenKey] = Signature(rec, list); else rec.State.Remove(SeenKey);
            return Store(doc, rec, list);
        }

        /// <summary>Stores the status in the record and writes it on the parts. Returns the overall level.</summary>
        public static Severity Store(Document doc, ConnectionRecord rec, IEnumerable<Check> checks)
        {
            var list = checks.Where(c => c.Level == Severity.Warning || c.Level == Severity.Error).ToList();
            var lvl = list.Any(c => c.Level == Severity.Error) ? Severity.Error : list.Count > 0 ? Severity.Warning : Severity.Ok;
            // "Checked by me" holds as long as nothing has changed
            if (rec.State.S(SeenKey) != "" && (lvl != Severity.Warning || rec.State.S(SeenKey) != Signature(rec, list))) rec.State.Remove(SeenKey);
            if (rec.State.S(SeenKey) != "") lvl = Severity.Ok;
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
                var checks = new List<Check>(); var members = rec.Members.Select(doc.GetElement).ToList();
                try { checks.AddRange(Evaluate(doc, type, ctx, members, p, rec.Id)); } catch (Exception ex) { Log.Write("Status checks: " + ex.Message); }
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
                ShopParams.Fill(doc, rec);
                foreach (var c in extra)
                    if (!Flow.Warnings.Contains(c.Text)) Flow.Warnings.Add(c.Text);
                checks.AddRange(extra);
                var lvl = Store(doc, rec, checks);
                Log.Write($"Status {Registry.Code(rec.Kind) ?? rec.Kind} {rec.Id}: {Word(lvl)}; marks {rec.State.S(MarksKey)}" + (rec.State.S(NotesKey) == "" ? "" : " — " + rec.State.S(NotesKey)));
            }
            catch (Exception ex) { Log.Write("Status: " + ex); }
        }

        public const string ByHand = "Corrected by hand: the plugin does not check these sizes, look at bolts, edges and welds yourself";

        /// <summary>The checks of the sizes, also those that come from the connections beside it, as the sizes window shows them. Whether parts really meet is
        /// seen on the built parts (Neighbours, Erection), so what only the neighbours add is not more than a warning here.</summary>
        static List<Check> Evaluate(Document doc, IConnectionType type, object ctx, IList<Element> members, ParamSet p, string id)
        {
            var own = type.Evaluate(ctx, new ParamSet(p)).ToList();
            try
            {
                var known = new HashSet<string>(own.Where(c => c.Level >= Severity.Warning).Select(c => Plain.Topic(c.Text)));
                foreach (var c in type.Evaluate(Flow.AnalyzeBeside(doc, type, members, id), new ParamSet(p)))
                    if (c.Level >= Severity.Warning && !known.Contains(Plain.Topic(c.Text))) own.Add(new Check(Severity.Warning, c.Text));
            }
            catch (OokException) { }
            catch (Exception ex) { Log.Write("Status, neighbours: " + ex); }
            return own;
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
                res.AddRange(Evaluate(doc, type, type.Analyze(doc, members), members, r.Params, r.Id));
            }
            catch (OokException ex) { res.Add(new Check(Severity.Error, "The members no longer fit this connection: " + ex.Message)); }
            catch (Exception ex) { Log.Write("Recheck: " + ex); res.Add(new Check(Severity.Error, "Check failed: " + ex.Message)); }
            if (Flow.IsByHand(doc, r)) res.Add(new Check(Severity.Warning, ByHand));
            foreach (var n in r.State.S(BuildKey).Split(new[] { " ¦ " }, StringSplitOptions.RemoveEmptyEntries)) res.Add(new Check(Classify(n), n));
            try { res.AddRange(Neighbours.Check(doc, r)); } catch (Exception ex) { Log.Write("Neighbours: " + ex); }
            try { res.AddRange(Erection.Check(doc, r)); } catch (Exception ex) { Log.Write("Erection checks: " + ex); }
            try { res.AddRange(Marks.Assign(doc, r)); } catch (Exception ex) { Log.Write("Marks: " + ex); }
            ShopParams.Fill(doc, r);
            return res;
        }

        static ElementId _solid;
        static ElementId Solid(Document doc)
        {
            if (_solid != null && doc.GetElement(_solid) is FillPatternElement was && was.GetFillPattern().IsSolidFill) return _solid;   // the id may be of another project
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
            var v = Views.Open(doc);
            if (!Shown(doc, v, ConnectionStore.All(doc).Where(r => r.Id != rec.Id))) return;
            using (var t = new Transaction(doc, "Ook: status colours")) { t.Start(); Paint(doc, v, rec, false); t.Commit(); }
        }

        /// <summary>Removes the status colours from the active view.</summary>
        public static void Clear(Document doc)
        {
            var view = Views.Open(doc); if (!CanColor(view)) return;
            using (var t = new Transaction(doc, "Ook: clear status colours")) { t.Start(); foreach (var r in ConnectionStore.All(doc)) Paint(doc, view, r, true); t.Commit(); }
        }

        /// <summary>"Check all connections" in Connection Templates: checks every connection again, writes status and marks, colours the active
        /// view and lists the connections with errors and warnings.</summary>
        public static Result Command(UIDocument uidoc)
        {
            var doc = uidoc.Document; var view = Views.Open(doc);
            var recs = ConnectionStore.All(doc);
            if (recs.Count == 0) { Msg.Info(Lang.T("There are no Ook connections in the model yet. Create one with Beam to Column first.")); return Result.Cancelled; }
            bool can = CanColor(view);
            Flow.Warnings.Clear();
            ShopParams.Ensure(doc);
            var rows = new List<StatusRow>(); var found = new Dictionary<StatusRow, (ConnectionRecord r, List<Check> checks)>();
            using (var t = new Transaction(doc, "Ook: connection status"))
            {
                t.Start(); doc.Regenerate();
                var all = new List<(ConnectionRecord r, List<Check> checks)>();
                using (Measure.Scope(doc)) foreach (var r in recs) all.Add((r, Recheck(doc, r)));   // only parameters are written: the geometry is read once
                foreach (var (r, checks) in all)
                {
                    var lvl = Store(doc, r, checks);
                    ConnectionStore.UpdateState(doc, r);
                    if (can) Paint(doc, view, r, false);
                    var row = new StatusRow
                    {
                        Level = lvl, Seen = r.State.S(SeenKey) != "", Name = r.Params.S(NodeTypes.TypeKey) is string nt && nt != "" ? nt : Registry.Code(r.Kind) ?? r.Kind,
                        Title = Registry.Types.TryGetValue(r.Kind, out var type) ? (Registry.Code(r.Kind) is string code ? code + " · " : "") + Lang.T(type.Title) : r.Kind,
                        Where = string.Join(" / ", r.Members.Select(m => (doc.GetElement(m) is Element e ? e.Name + " " : "") + "(" + Ids.Value(m) + ")")),
                        Notes = checks.Where(c => c.Level >= Severity.Warning).GroupBy(c => c.Text).Select(g => g.First()).OrderByDescending(c => c.Level).ToList()
                    };
                    rows.Add(row); found[row] = (r, checks);
                }
                t.Commit();
            }
            Log.Write($"Connections checked: {rows.Count}\n" + string.Join("\n", rows.Where(x => x.Level != Severity.Ok).Select(x => $"{Word(x.Level)} {x.Name} {x.Where}: {string.Join("; ", x.Notes.Select(c => c.Text))}")));
            void Go(StatusRow row)
            {
                var ids = found[row].r.Parts.Concat(found[row].r.Members).Where(id => doc.GetElement(id) is Element e && !e.ViewSpecific).Distinct().ToList(); if (ids.Count == 0) return;
                var parts = ids.Where(id => !found[row].r.Members.Contains(id)).ToList(); if (parts.Count == 0) parts = ids;
                uidoc.Selection.SetElementIds(parts); uidoc.ShowElements(parts); uidoc.RefreshActiveView();
            }
            void Seen(StatusRow row, bool on)
            {
                var (r, checks) = found[row];
                using (var t = new Transaction(doc, "Ook: checked by me"))
                {
                    t.Start(); row.Level = Accept(doc, r, checks, on); row.Seen = r.State.S(SeenKey) != ""; ConnectionStore.UpdateState(doc, r); if (can) Paint(doc, view, r, false); t.Commit();
                }
                uidoc.RefreshActiveView();
            }
            new StatusWindow(rows, can, Go, Seen).ShowDialog();
            return Result.Succeeded;
        }
    }
}
