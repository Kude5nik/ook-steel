using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;

namespace Ook.Steel.Core
{
    /// <summary>Developer command "FamilyProbe": writes to the log what is inside a bolt family (ook-probe.rfa next to the log): parameters,
    /// formulas, types, solids and voids. Then places it beside a bolt of the model and tries its cuts; everything is rolled back.</summary>
    public static class FamilyProbe
    {
        static string Val(FamilyType t, FamilyParameter p)
        {
            try
            {
                switch (p.StorageType)
                {
                    case StorageType.Double: { var v = t.AsDouble(p); return !v.HasValue ? "-" : p.Definition.GetDataType() == SpecTypeId.Length ? U.F(U.Mm(v.Value)) : v.Value.ToString("0.#####"); }
                    case StorageType.Integer: return t.AsInteger(p)?.ToString() ?? "-";
                    case StorageType.String: return t.AsString(p) ?? "-";
                    default: return "id " + (t.AsElementId(p) is ElementId id ? Ids.Value(id).ToString() : "-");
                }
            }
            catch (Exception ex) { return ex.Message; }
        }

        static double Vol(Element e) => GeoUtil.Solids(e).Sum(s => s.Volume) * Math.Pow(U.MmPerFt, 3) / 1000;

        public static Result Run(UIApplication ui) => Inspect(ui, Path.Combine(Path.GetDirectoryName(Log.PathName), "ook-probe.rfa"));

        internal static Result Inspect(UIApplication ui, string path)
        {
            void Line(string s) => Log.Write("PROBE " + s);
            if (!File.Exists(path)) { Line("no " + path); return Result.Failed; }
            Document fd = null;
            try
            {
                fd = ui.Application.OpenDocumentFile(path);
                var fm = fd.FamilyManager;
                Line($"{fd.Title}: {fm.Types.Size} types, category {fd.OwnerFamily.FamilyCategory?.Name}, placement {fd.OwnerFamily.FamilyPlacementType}");
                foreach (FamilyParameter p in fm.Parameters)
                    Line($"param '{p.Definition.Name}' {(p.IsInstance ? "INST" : "type")}{(p.IsReporting ? " reporting" : "")}{(p.IsShared ? " shared " + p.GUID : "")} {p.StorageType} formula [{p.Formula}] used {p.AssociatedParameters.Size}");
                foreach (var t in fm.Types.Cast<FamilyType>())
                    Line($"type {t.Name}: " + string.Join("; ", fm.Parameters.Cast<FamilyParameter>().Where(p => t.HasValue(p)).Select(p => p.Definition.Name + "=" + Val(t, p))));
                foreach (var g in new FilteredElementCollector(fd).OfClass(typeof(GenericForm)).Cast<GenericForm>())
                {
                    var bb = g.get_BoundingBox(null);
                    Line($"form {g.Id} {g.GetType().Name} {(g.IsSolid ? "SOLID" : "VOID")} '{g.Name}' visible {g.Visible}" + (bb == null ? "" : $" z {U.F(U.Mm(bb.Min.Z))}..{U.F(U.Mm(bb.Max.Z))}, x {U.F(U.Mm(bb.Min.X))}..{U.F(U.Mm(bb.Max.X))}")
                        + " " + string.Join("; ", g.Parameters.Cast<Parameter>().Select(p => (p, a: Assoc(fm, p))).Where(x => x.a != null).Select(x => x.p.Definition.Name + "<-" + x.a)));
                }
                foreach (var n in new FilteredElementCollector(fd).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()) Line($"nested {n.Symbol.FamilyName} : {n.Symbol.Name}");
                foreach (var d in new FilteredElementCollector(fd).OfClass(typeof(Dimension)).Cast<Dimension>())
                    try { if (d.FamilyLabel != null) Line($"dim {d.Id} '{d.FamilyLabel.Definition.Name}' = {(d.Value.HasValue ? U.F(U.Mm(d.Value.Value)) : "-")}"); } catch { }
            }
            catch (Exception ex) { Line("family: " + ex); }
            finally { try { fd?.Close(false); } catch { } }
            try { Trial(ui.ActiveUIDocument.Document, path, Line); } catch (Exception ex) { Line("trial: " + ex); }
            Line("done");
            return Result.Succeeded;
        }

        class Overwrite : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool inUse, out bool overwrite) { overwrite = true; return true; }
            public bool OnSharedFamilyFound(Family f, bool inUse, out FamilySource source, out bool overwrite) { source = FamilySource.Family; overwrite = true; return true; }
        }

        /// <summary>EN ISO 4014 (s, k), EN ISO 4032 (m max), EN ISO 7089 (d1, d2, h), hole by EN 1090-2 (+1 to M14, +2 to M24, +3).</summary>
        static readonly double[][] Sizes =
        {
            // d, s, k, m, d1, d2, h
            new double[] { 8, 13, 5.3, 6.8, 8.4, 16, 1.6 }, new double[] { 10, 16, 6.4, 8.4, 10.5, 20, 2 }, new double[] { 12, 18, 7.5, 10.8, 13, 24, 2.5 }, new double[] { 14, 21, 8.8, 12.8, 15, 28, 2.5 },
            new double[] { 16, 24, 10, 14.8, 17, 30, 3 }, new double[] { 18, 27, 11.5, 15.8, 19, 34, 3 }, new double[] { 20, 30, 12.5, 18, 21, 37, 3 }, new double[] { 22, 34, 14, 19.4, 23, 39, 3 },
            new double[] { 24, 36, 15, 21.5, 25, 44, 4 }, new double[] { 27, 41, 17, 23.8, 28, 50, 4 }, new double[] { 30, 46, 18.7, 25.6, 31, 56, 4 }, new double[] { 33, 50, 21, 28.7, 34, 60, 5 },
            new double[] { 36, 55, 22.5, 31, 37, 66, 5 }, new double[] { 39, 60, 25, 33.4, 42, 72, 6 }, new double[] { 42, 65, 26, 34, 45, 78, 8 }, new double[] { 45, 70, 28, 36, 48, 85, 8 },
            new double[] { 48, 75, 30, 38, 52, 92, 8 }, new double[] { 52, 80, 33, 42, 56, 98, 8 }, new double[] { 56, 85, 35, 45, 62, 105, 10 }, new double[] { 60, 90, 38, 48, 66, 110, 10 }, new double[] { 64, 95, 40, 51, 70, 115, 10 },
        };

        /// <summary>Sizes and names of every type, each in its own transactions, then checked: loading a nested family or a change of another
        /// type can write the values of one type into the current one (M30 took over M48 on 2026-12-22).</summary>
        internal static bool SetSizes(Document fd, Action<string> Line)
        {
            var fm = fd.FamilyManager; bool ok = true;
            FamilyParameter P(string n) => ParamNames.Get(fm, n) ?? throw new OokException("no parameter " + n);
            void Do(string what, Action a) { using (var t = new Transaction(fd, what)) { SelfTest.Quiet(t); t.Start(); a(); fd.Regenerate(); if (t.Commit() != TransactionStatus.Committed) Line(what + ": rolled back"); } }
            FamilyType T(string n) => fm.Types.Cast<FamilyType>().First(x => x.Name == n);
            int D(string n) => int.Parse(new string(n.Where(char.IsDigit).ToArray()));
            List<string> Names() => fm.Types.Cast<FamilyType>().Select(x => x.Name).ToList();
            for (int pass = 1; pass <= 2; pass++)
                foreach (var tn in Names())
                {
                    int d = D(tn); var z = Sizes.First(x => (int)x[0] == d);
                    var len = new Dictionary<string, double> { ["d"] = d, ["s"] = z[1], ["k"] = z[2], ["m"] = z[3], ["d1"] = z[4], ["d2"] = z[5], ["h"] = z[6], [ParamNames.HoleDiameter] = Detailing.D0(d) };
                    var txt = new Dictionary<string, string> { ["Bolt Designation"] = $"Bolt EN ISO 4014 M{d}", ["Nut Designation"] = $"Nut EN ISO 4032 M{d}", ["Washer Designation"] = $"Washer EN ISO 7089 {d}" };
                    bool Right() => len.All(kv => Math.Abs(U.Mm(T(tn).AsDouble(P(kv.Key)) ?? 0) - kv.Value) < 0.01) && txt.All(kv => T(tn).AsString(P(kv.Key)) == kv.Value);
                    if (pass == 2) { if (!Right()) { ok = false; Line($"type {tn} is WRONG"); } continue; }
                    Do("type " + tn, () => { fm.CurrentType = T(tn); });
                    Do("sizes " + tn, () => { foreach (var kv in len) fm.Set(P(kv.Key), U.Ft(kv.Value)); });
                    Do("texts " + tn, () =>
                    {
                        foreach (var kv in txt) fm.Set(P(kv.Key), kv.Value);
                        fm.Set(P(ParamNames.NutMass), (0.866 * z[1] * z[1] - Math.PI / 4 * d * d) * z[3] * 7.85e-6);
                        fm.Set(P(ParamNames.WasherMass), Math.PI / 4 * (z[5] * z[5] - z[4] * z[4]) * z[6] * 7.85e-6);
                        fm.Set(P(ParamNames.LockNut), 0); fm.Set(P(ParamNames.WasherNut), 1); fm.Set(P(ParamNames.WasherHead), 1);
                    });
                }
            Do("current type", () => { fm.CurrentType = T("M20"); });
            return ok;
        }

        /// <summary>Developer command "BoltFamilyMake": makes the plugin's bolt family from Pavel's "398" file (ook-probe.rfa): sizes and names by
        /// EN ISO, the hole apart from the washer bore, bolt, nut and washers inside the family (one bolt = one element), no lock nut by default.</summary>
        public static Result Make(UIApplication ui)
        {
            var dir = Path.GetDirectoryName(Log.PathName); var src = Path.Combine(dir, "ook-probe.rfa"); var dst = Path.Combine(dir, FamilyService.BoltFamily + ".rfa");
            void Line(string s) => Log.Write("MAKE " + s);
            Document fd = null;
            try
            {
                fd = ui.Application.OpenDocumentFile(src);
                foreach (var nf in new FilteredElementCollector(fd).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Select(i => i.Symbol.Family).GroupBy(x => x.Id).Select(g => g.First()).ToList())
                {
                    var name = nf.Name; var nd = fd.EditFamily(nf);
                    using (var t = new Transaction(nd, "not shared")) { t.Start(); nd.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_SHARED).Set(0); t.Commit(); }
                    // Revit refuses to load it over the shared one: loaded under a new name, the instances change over and get their links back
                    var file = Path.Combine(Path.GetTempPath(), name.Contains("болта") ? "OOK Bolt.rfa" : name.Contains("гайки") ? "OOK Nut.rfa" : "OOK Washer.rfa");
                    nd.SaveAs(file, new SaveAsOptions { OverwriteExistingFile = true }); nd.Close(false);
                    using (var t = new Transaction(fd, "swap"))
                    {
                        SelfTest.Quiet(t); t.Start(); var m0 = fd.FamilyManager;
                        if (!fd.LoadFamily(file, new Overwrite(), out var back)) { Line("not loaded " + file); t.RollBack(); return Result.Failed; }
                        foreach (var inst in new FilteredElementCollector(fd).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(x => x.Symbol.Family.Id == nf.Id).ToList())
                        {
                            List<(string n, string a)> Links(Element e) => e.Parameters.Cast<Parameter>().Select(p => (p.Definition.Name, Assoc(m0, p))).Where(x => x.Item2 != null).Where(x => x.Item2 != "МассаБолта").ToList();
                            void Relink(Element e, List<(string n, string a)> links)
                            {
                                foreach (var (n, a) in links)
                                    try { var q = e.LookupParameter(n); if (q != null && Assoc(m0, q) != a) m0.AssociateElementParameterToFamilyParameter(q, m0.get_Parameter(a)); }
                                    catch (Exception ex) { Line($"link {n} <- {a}: {ex.Message}"); }
                            }
                            var ts = Links(inst.Symbol); var ins = Links(inst); string typ = inst.Symbol.Name;
                            var to = FamilyService.Symbols(back).FirstOrDefault(x => x.Name == typ) ?? FamilyService.Symbols(back).First();
                            if (!to.IsActive) to.Activate();
                            inst.ChangeTypeId(to.Id); fd.Regenerate();
                            Relink(inst.Symbol, ts); Relink(inst, ins);
                            Line($"nested {name} : {typ}: links {string.Join(", ", ts.Concat(ins).Select(x => x.n + "<-" + x.a))}; now {inst.Symbol.FamilyName} : {inst.Symbol.Name}, links {Links(inst.Symbol).Count + Links(inst).Count}");
                        }
                        fd.Regenerate(); fd.Delete(nf.Id);
                        Line("swap " + t.Commit());
                    }
                }
                var fm = fd.FamilyManager;
                FamilyParameter P(string n) => fm.get_Parameter(n) ?? throw new OokException("no parameter " + n);
                void Do(string what, Action a) { using (var t = new Transaction(fd, what)) { SelfTest.Quiet(t); t.Start(); a(); fd.Regenerate(); if (t.Commit() != TransactionStatus.Committed) Line(what + ": rolled back"); } }
                FamilyType T(string n) => fm.Types.Cast<FamilyType>().First(x => x.Name == n);
                int D(string n) => int.Parse(new string(n.Where(char.IsDigit).ToArray()));
                List<string> Names() => fm.Types.Cast<FamilyType>().Select(x => x.Name).ToList();
                Do("formulas", () =>
                {
                    fm.MakeInstance(P("МассаБолта"));   // depends on the bolt length (its link inside was left out above)
                    fm.SetFormula(P("d1"), null);
                    fm.SetFormula(P("Болт"), "\"EN ISO 4014\""); fm.SetFormula(P("Гайка"), "\"EN ISO 4032\""); fm.SetFormula(P("Шайба"), "\"EN ISO 7089\"");
                });
                // one transaction per type and step: changes to several types in one transaction ran into each other
                foreach (var tn in Names()) Do("rename " + tn, () => { fm.CurrentType = T(tn); fm.RenameCurrentType("M" + D(tn)); });
                // the M48 of the source file is not sound (it holds the values of another type and takes them over again): made anew
                Do("delete M48", () => { fm.CurrentType = T("M48"); fm.DeleteCurrentType(); });
                Do("new M48", () => { fm.CurrentType = T("M45"); fm.NewType("M48"); });
                SetSizes(fd, Line);
                Do("material", () =>
                {
                    if (fd.GetElement(fm.CurrentType.AsElementId(P("Материал"))) is Material m) try { m.Name = "Steel, bolts"; } catch (Exception ex) { Line("material: " + ex.Message); }
                });
                fd.SaveAs(dst, new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1, Compact = true });
                Line("saved " + dst);
            }
            catch (Exception ex) { Line(ex.ToString()); return Result.Failed; }
            finally { try { fd?.Close(false); } catch { } }
            Inspect(ui, dst);
            return Result.Succeeded;
        }

        static string Assoc(FamilyManager fm, Parameter p) { try { return fm.GetAssociatedFamilyParameter(p)?.Definition.Name; } catch { return null; } }

        static void Trial(Document doc, string path, Action<string> Line)
        {
            using (var tg = new TransactionGroup(doc, "Ook family probe"))
            {
                tg.Start();
                try
                {
                    Family f;
                    using (var t = new Transaction(doc, "load")) { t.Start(); if (!doc.LoadFamily(path, out f)) { Line("not loaded"); return; } t.Commit(); }
                    var old = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>().Where(Probe.IsBolt).FirstOrDefault(b => b.HostFace != null && Probe.IsPlate(b.Host));
                    if (old == null) { Line("no bolt on a plate in the model"); return; }
                    double d = FamilyService.TypeLength(old.Symbol, "d") ?? 0, grip = old.LookupParameter("Длина")?.AsDouble() ?? 0;
                    var sym = FamilyService.Symbols(f).First(s => Math.Abs((FamilyService.TypeLength(s, "d") ?? 0) - d) < 1e-4 && !s.Name.Contains("48"));
                    var tr = old.GetTransform(); var loc = ((LocationPoint)old.Location).Point; var z = tr.BasisZ;
                    var host = old.Host;
                    var hit = Probe.Hits(doc, Probe.Cylinder(loc - z * grip * 1.0, z, U.Mm(d) / 2, U.Mm(grip) * 2), new List<ElementId> { old.Id, host.Id }).Where(e => !Probe.IsBolt(e) && !Probe.IsWeld(e)).ToList();
                    Line($"trial: old {old.Symbol.Name} grip {U.F(U.Mm(grip))} on plate {host.Id}, other parts in the way: {string.Join(", ", hit.Select(e => e.Id + " " + e.Name))}; plate {Vol(host):0.##} cm3" + string.Concat(hit.Select(e => $", {e.Id} {Vol(e):0.##}")));
                    var face = old.HostFace;
                    using (var t = new Transaction(doc, "place"))
                    {
                        SelfTest.Quiet(t); t.Start();
                        doc.Delete(old.Id); if (!sym.IsActive) sym.Activate();
                        var fi = doc.Create.NewFamilyInstance(face, loc, tr.BasisX, sym); doc.Regenerate();
                        void State(string what)
                        {
                            Line($"{what}: plate {Vol(host):0.##} cm3" + string.Concat(hit.Select(e => $", {e.Id} {Vol(e):0.##}")));
                            Line("  inst " + string.Join("; ", fi.Parameters.Cast<Parameter>().Where(p => p.Definition != null && p.HasValue).Select(p => p.Definition.Name + (p.IsReadOnly ? "(ro)" : "") + "=" + p.AsValueString())));
                            foreach (var s in GeoUtil.Solids(fi))
                            {
                                var pts = s.Edges.Cast<Edge>().SelectMany(e => e.Tessellate()).ToList(); if (pts.Count == 0) continue;
                                Line($"  solid z {U.F(U.Mm(pts.Min(p => (p - loc).DotProduct(z))))}..{U.F(U.Mm(pts.Max(p => (p - loc).DotProduct(z))))} r {U.F(U.Mm(pts.Max(p => ((p - loc) - z * (p - loc).DotProduct(z)).GetLength())))} vol {s.Volume * Math.Pow(U.MmPerFt, 3) / 1000:0.##}");
                            }
                        }
                        State("placed");
                        foreach (var g in new[] { grip, grip * 2 })
                        {
                            foreach (var n in new[] { "ТолщинаКрепления", "Толщина крепления" }) { var p = fi.LookupParameter(n); if (p != null && !p.IsReadOnly) { p.Set(g); doc.Regenerate(); State($"{n} = {U.F(U.Mm(g))}"); } }
                        }
                        foreach (var e in hit.Concat(new[] { host }))
                            try
                            {
                                bool can = InstanceVoidCutUtils.CanBeCutWithVoid(e), isv = InstanceVoidCutUtils.IsVoidInstanceCuttingElement(fi), has = InstanceVoidCutUtils.InstanceVoidCutExists(e, fi);
                                double v0 = Vol(e); if (can && isv && !has) { InstanceVoidCutUtils.AddInstanceVoidCut(doc, e, fi); doc.Regenerate(); }
                                Line($"cut {e.Id} {e.Name}: can {can}, bolt has a void {isv}, cut already {has}; {v0:0.##} -> {Vol(e):0.##} cm3");
                            }
                            catch (Exception ex) { Line($"cut {e.Id}: {ex.Message}"); }
                        t.Commit();
                    }
                }
                finally { tg.RollBack(); }
            }
        }
    }
}
