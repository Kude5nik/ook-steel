using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core
{
    /// <summary>Developer command "NodeViewsShot n": node views with break lines and dimensions of the last n nodes of the model as pictures next to
    /// the log ("nodeviews"), plus the values that schedules see. Everything is rolled back.</summary>
    static class NodeViewsShot
    {
        /// <summary>Developer command "DimsTest": the menu "Add dimensions" on the made views of the model, opened one after another: added, added
        /// again with another type (no doubles), removed. Rolled back.</summary>
        public static Result Dims(UIApplication ui)
        {
            var uidoc = ui.ActiveUIDocument; var doc = uidoc.Document; var start = uidoc.ActiveView;
            int Count(View v) => new FilteredElementCollector(doc, v.Id).OfClass(typeof(Dimension)).GetElementCount();
            UI.LastDimType.TestPath = Path.Combine(Path.GetTempPath(), "ook-dimtype-test.txt"); File.Delete(UI.LastDimType.TestPath); var types = NodeAnnotations.Types(doc);
            UI.Msg.Silent = true; Log.Write($"DIMS first run asks: {UI.LastDimType.Of(types) == null}");
            try
            {
            foreach (var v in uidoc.GetOpenUIViews().Select(o => doc.GetElement(o.ViewId)).OfType<View>().ToList())
                try
                {
                    uidoc.ActiveView = v; var offers = NodeViews.DimensionOffers(doc); int was = Count(v);
                    using (var tg = new TransactionGroup(doc, "Ook dimensions test"))
                    {
                        tg.Start();
                        NodeViews.SetDimensions(doc, offers[0].Key, null); int one = Count(v);
                        NodeViews.SetDimensions(doc, offers[Math.Min(1, offers.Count - 2)].Key, null); int two = Count(v);
                        NodeViews.SetDimensions(doc, "", null); int none = Count(v);
                        var res = NodeViews.DimensionsCommand(ui); var used = new FilteredElementCollector(doc, v.Id).OfClass(typeof(Dimension)).Cast<Dimension>().Select(x => x.DimensionType.Name).Distinct().ToList();
                        Log.Write($"DIMS button: {res}, last type {UI.LastDimType.Of(types)?.Name}, made {Count(v)} of type {string.Join(", ", used)}");
                        tg.RollBack();
                        Log.Write($"DIMS '{v.Name}': {offers.Count - 1} type(s), first {offers[0].Label}; before {was}, added {one}, other type {two}, removed {none}, rolled back {Count(v)}");
                    }
                }
                catch (OokException ex) { Log.Write($"DIMS '{v.Name}': {ex.Message}"); }
                catch (Exception ex) { Log.Write($"DIMS FAIL '{v.Name}': {ex}"); }
            }
            finally { UI.Msg.Silent = false; File.Delete(UI.LastDimType.TestPath); UI.LastDimType.TestPath = null; }
            uidoc.ActiveView = start;
            return Result.Succeeded;
        }

        /// <summary>Developer command "MarksTest": the front view of the last node with the section marks of its neighbours, made in the possible ways
        /// (NodeViews.MarkShort, TopWay): a picture "marks-short-way" each. Everything is rolled back.</summary>
        public static Result MarksTest(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; bool quiet = Flow.Quiet; double was = NodeViews.MarkShort; int way = NodeViews.TopWay; Flow.Quiet = true;
            var dir = Path.Combine(Path.GetDirectoryName(Log.PathName), "nodeviews"); Directory.CreateDirectory(dir);
            try
            {
                var rec = ConnectionStore.All(doc).LastOrDefault(r => r.Members.All(m => doc.GetElement(m) != null)); if (rec == null) { Log.Write("MARKS: no node in this model"); return Result.Cancelled; }
                foreach (var (less, top) in new[] { (0.0, 0), (9.0, 0), (9.0, 1), (9.0, 2) })
                    using (var tg = new TransactionGroup(doc, "Ook marks test"))
                    {
                        tg.Start();
                        try
                        {
                            NodeViews.MarkShort = less; NodeViews.TopWay = top; NodeAnnotations.Ensure(doc); NodeViews.Outcome res;
                            var src = NodeViews.SourceOf(doc, rec.Parts.Select(doc.GetElement).Where(e => e != null), null);
                            using (var t = new Transaction(doc, "views"))
                            {
                                SelfTest.Quiet(t); t.Start();
                                res = NodeViews.Build(doc, src, new NodeViewOptions { Name = "OOK MARKS", Scale = 10, Sides = new List<string> { "Front", "Right", "Left", "Top" }, View3D = false, Rotate = true }); t.Commit();
                            }
                            foreach (var side in new[] { "Front", "Top" })
                            {
                                string name = $"marks-{less}-{top}-{side}"; foreach (var old in Directory.GetFiles(dir, name + "*.png")) File.Delete(old);
                                var opt = new ImageExportOptions { ExportRange = ExportRange.SetOfViews, FilePath = Path.Combine(dir, name), HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ZoomType = ZoomFitType.FitToPage, PixelSize = 1600 };
                                opt.SetViewsAndSheets(new List<ElementId> { res.BySide[side] }); doc.ExportImage(opt);
                            }
                            var tv = (View)doc.GetElement(res.BySide["Top"]); Log.Write($"MARKS short {less}, way {top}: Top looks {tv.ViewDirection}, up {tv.UpDirection}, crop {U.F(U.Mm(tv.CropBox.Max.X - tv.CropBox.Min.X))}");
                        }
                        catch (Exception ex) { Log.Write($"MARKS FAIL short {less}, way {top}: {ex}"); }
                        tg.RollBack();
                    }
            }
            finally { Flow.Quiet = quiet; NodeViews.MarkShort = was; NodeViews.TopWay = way; }
            return Result.Succeeded;
        }

        public static void Run(UIApplication ui, string arg)
        {
            var doc = ui.ActiveUIDocument.Document; int n = int.TryParse(arg.Split(' ')[0], out var q) ? q : 1; bool rebuild = arg.Contains("rebuild");
            var dir = Path.Combine(Path.GetDirectoryName(Log.PathName), "nodeviews"); Directory.CreateDirectory(dir);
            List<ConnectionRecord> Recs() => ConnectionStore.All(doc).Where(r => r.Members.All(m => doc.GetElement(m) != null)).Reverse().ToList();
            bool quiet = Flow.Quiet; Flow.Quiet = true;
            using (new Unattended(ui))
            using (var tg = new TransactionGroup(doc, "Ook pictures"))
            {
                tg.Start();
                try
                {
                    Families.WeldLineFamily.Ensure(doc, 10); NodeAnnotations.Ensure(doc); ShopParams.Ensure(doc); int k = 0;
                    var recs = Recs(); if (recs.Count == 0) { SelfTest.Samples(ui, n); recs = Recs(); rebuild = false; }
                    foreach (var was in recs.Take(n))
                    {
                        var rec = was;
                        if (rebuild) try { rec = Flow.Run(doc, Registry.Types[was.Kind], was.Members.Select(doc.GetElement).ToList(), new ParamSet(was.Params), was, "rebuild"); } catch (Exception ex) { Log.Write("SHOT not rebuilt: " + ex.Message); }
                        k++; var src = NodeViews.SourceOf(doc, rec.Parts.Select(doc.GetElement).Where(e => e != null), null);
                        var o = new NodeViewOptions { Name = "OOK SHOT " + k, Scale = 10, Sides = new List<string> { "Front", "Right", "Top" }, View3D = true, Rotate = true, Dims = true, DimType = NodeAnnotations.DefaultType(doc) };
                        NodeViews.Outcome res;
                        using (var t = new Transaction(doc, "displaced view"))
                        {
                            // the open view is a 3D view with displaced elements, in shading: Revit cannot copy it
                            SelfTest.Quiet(t); t.Start();
                            var vt = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(x => x.ViewFamily == ViewFamily.ThreeDimensional);
                            var from = View3D.CreateIsometric(doc, vt.Id); from.DisplayStyle = DisplayStyle.Shading; doc.Regenerate();
                            var ids = rec.Members.Take(1).ToList();
                            if (DisplacementElement.CanElementsBeDisplaced(from, ids)) DisplacementElement.Create(doc, ids, new XYZ(0, 0, 5), from, null); else Log.Write("SHOT: members cannot be displaced");
                            NodeViews.TestFrom = from; t.Commit();
                        }
                        using (var t = new Transaction(doc, "views")) { SelfTest.Quiet(t); t.Start(); ShopParams.Fill(doc, rec); res = NodeViews.Build(doc, src, o); Log.Write("SHOT " + rec.Kind + " " + rec.Id + ": " + t.Commit()); }
                        if (doc.GetElement(res.BySide["3D"]) is View3D v3) Log.Write($"SHOT 3D {v3.Name}: {v3.DisplayStyle}, box {v3.IsSectionBoxActive}, template {Ids.Value(v3.ViewTemplateId)}");
                        foreach (var kv in res.BySide)
                        {
                            var opt = new ImageExportOptions { ExportRange = ExportRange.SetOfViews, FilePath = Path.Combine(dir, k + "-" + kv.Key), HLRandWFViewsFileType = ImageFileType.PNG, ShadowViewsFileType = ImageFileType.PNG, ZoomType = ZoomFitType.FitToPage, PixelSize = 1600 };
                            opt.SetViewsAndSheets(new List<ElementId> { kv.Value });
                            foreach (var old in Directory.GetFiles(dir, k + "-" + kv.Key + "*.png")) File.Delete(old);
                            doc.ExportImage(opt);
                            foreach (var made in Directory.GetFiles(dir, k + "-" + kv.Key + "*.png")) { var dst = Path.Combine(dir, k + "-" + kv.Key + ".png"); if (made != dst) File.Move(made, dst); }
                        }
                        foreach (var g in rec.Parts.Select(doc.GetElement).OfType<FamilyInstance>().GroupBy(p => p.Symbol.Id))
                        {
                            var e = g.First(); string V(Element x, Guid id) { var p = x.get_Parameter(id); return p == null ? "-" : p.Definition.Name + "=" + (p.AsValueString() ?? p.AsString()); }
                            Log.Write($"SHOT   {e.Symbol.FamilyName} : {e.Symbol.Name} x{g.Count()}: {V(e.Symbol, Probe.IsWeld(e) ? ShopParams.WeldStandardGuid : Families.FamilyService.StandardGuid)}; {V(e.Symbol, Probe.IsWeld(e) ? ShopParams.WeldNameGuid : Families.FamilyService.NameGuid)}; {V(e.Symbol, ShopParams.ClassGuid)}; {V(e, ShopParams.LengthGuid)}; {V(e, ShopParams.AssemblyGuid)}; {V(e, ShopParams.MassGuid)}; {V(e, ShopParams.SizeGuid)}");
                        }
                    }
                }
                catch (Exception ex) { Log.Write("SHOT failed: " + ex); }
                finally { NodeViews.TestFrom = null; Flow.Quiet = quiet; Flow.Warnings.Clear(); tg.RollBack(); }
            }
        }
    }
}
