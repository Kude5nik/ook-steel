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

        public static Result Run(UIApplication ui)
        {
            var path = Path.Combine(Path.GetDirectoryName(Log.PathName), "ook-probe.rfa");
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
                foreach (var t in fm.Types.Cast<FamilyType>().Where(t => new[] { "10", "16", "20", "30", "48" }.Any(n => t.Name.EndsWith(n))))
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
