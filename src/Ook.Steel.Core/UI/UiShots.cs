using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core.UI
{
    /// <summary>Developer command "UiShots" (command file): opens the plugin windows off the screen for the first pairs of the model
    /// and saves them as PNG next to the DLL (ui-shots), so windows are checked without the mouse. The model is not changed.</summary>
    public static class UiShots
    {
        public static Result Run(UIApplication ui)
        {
            var uidoc = ui.ActiveUIDocument; var doc = uidoc.Document;
            var folder = Path.Combine(Path.GetDirectoryName(Log.PathName), "ui-shots");
            Directory.CreateDirectory(folder);
            var types = Registry.Types.Values.ToList();
            var all = new FilteredElementCollector(doc).WhereElementIsNotElementType()
                .WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralColumns), new ElementCategoryFilter(BuiltInCategory.OST_StructuralFraming))).ToList();
            var done = new HashSet<string>();
            int n = 0;
            try
            {
                foreach (var m in Pairs.ColumnBeam(doc, all))
                {
                    var ctxs = new Dictionary<IConnectionType, object>(); var reasons = new Dictionary<IConnectionType, string>();
                    foreach (var t in types)
                        try { ctxs[t] = t.Analyze(doc, m); } catch (OokException ex) { reasons[t] = ex.Message; }
                    // one pair per set of fitting subtypes is enough
                    if (ctxs.Count == 0 || !done.Add(string.Join(",", ctxs.Keys.Select(k => k.Kind)))) continue;
                    if (++n > 4) break;
                    var type = ctxs.Keys.Last(); var ctx = ctxs[type];
                    LastSubtype.Preview = type.Kind; List<FieldDef> fields0() => type.Fields(doc, ctx);
                    Shot(new SubtypeWindow("Beam to Column", types, reasons, null, t => ctxs.TryGetValue(t, out var cx) ? cx : null), folder, n + "-subtypes");

                    if (n == 1) // the second beam of several at one column
                    {
                        Shot(new SubtypeWindow("Beam to Column", types, reasons, null, t => ctxs.TryGetValue(t, out var cx) ? cx : null, null, type.Kind), folder, "each-subtypes");
                        var h = new TemplateHost { Kind = type.Kind, Code = Registry.Code(type.Kind), Defaults = () => AutoSize.Defaults(type, doc, ctx), Step = Lang.T("Beam") + " 2 / 3", OkText = Lang.T("Next beam") };
                        Shot(new ParamWindow(type, type.Fields(doc, ctx), h.Defaults(), v => type.Evaluate(ctx, v), false, h, ctx: ctx, back: true), folder, "each-params");
                    }

                    if (fields0().FirstOrDefault(f => f.Key == "info_W" && f.Inner != null) != null)
                    {
                        var h2 = new TemplateHost { Kind = type.Kind, Code = Registry.Code(type.Kind), Defaults = () => AutoSize.Defaults(type, doc, ctx) };
                        ParamWindow W() => new ParamWindow(type, type.Fields(doc, ctx), h2.Defaults(), v => type.Evaluate(ctx, v), false, h2, ctx: ctx);
                        var was = Lang.Code; try { foreach (var code in new[] { "ru", "de" }) { Lang.Set(code); Shot(W(), folder, n + "-names-" + code); } } finally { Lang.Set(was); }   // plate numbers in translated labels
                        Shot(W(), folder, n + "-typing", w => Log.Write("UI typing: " + ((ParamWindow)w).Type("info_W", "1", false)));
                        foreach (var (x, name) in new[] { ("abc", "letters"), ("-50", "negative"), ("100000", "slip"), ("", "empty") })
                            if (fields0().Any(f => f.Key == "gap")) Shot(W(), folder, n + "-" + name, w => Log.Write("UI typing gap: " + ((ParamWindow)w).Type("gap", x, true)));
                        Shot(W(), folder, n + "-typed", w => { foreach (var x in new[] { "250", "145", "250", "300", "250" }) Log.Write($"UI typing {Registry.Code(type.Kind)}: " + ((ParamWindow)w).Type("info_W", x, true)); });
                    }

                    using (var mark = new Highlight(uidoc))
                    {
                        mark.Show(type, ctx, m);
                        Log.Write($"UI shots {n}: {Pairs.Where(m)}, {Registry.Code(type.Kind)}, highlighted {uidoc.Selection.GetElementIds().Count}");
                    }
                    var p = AutoSize.Defaults(type, doc, ctx); var fields = type.Fields(doc, ctx);
                    Shot(new ParamWindow(type, fields, p, v => type.Evaluate(ctx, v), false, ctx: ctx), folder, n + "-params");
                    Shot(new ParamWindow(type, fields, p, v => type.Evaluate(ctx, v), false, ctx: ctx), folder, n + "-params-all", w => ((ParamWindow)w).ToggleChecks());
                    Shot(new ParamWindow(type, fields, p, v => type.Evaluate(ctx, v), true, same: 12, ctx: ctx), folder, n + "-edit");
                    var bad = new ParamSet(p); // sizes far too small: errors and warnings listed
                    foreach (var f in fields.Where(f => f.Kind == FieldKind.Number).Take(4)) bad.Set(f.Key, 5);
                    Shot(new ParamWindow(type, fields, bad, v => type.Evaluate(ctx, v), false, ctx: ctx), folder, n + "-params-errors");
                }
            }
            finally { LastSubtype.Preview = null; }
            foreach (var (o, a, col, has, box, forced, file) in new[]
            {
                (new NodeViewOptions { Name = Lang.T("Node") + " 1", Sides = new List<string> { "Front", "Right", "Top" } }, 0.0, true, false, false, false, "node-views"),
                (new NodeViewOptions { Name = Lang.T("Node") + " 1", Scale = 25, Rotate = true, Sides = new List<string> { "Front", "Bottom" } }, 30.0, true, true, true, false, "node-views-turned"),
                (new NodeViewOptions { Name = Lang.T("Node") + " 2", Scale = 50, Rotate = true, UseBox = true, Sides = new List<string> { "Front", "Right", "Top" } }, 12.5, false, false, true, true, "node-views-box")
            }) Shot(new NodeViewsWindow(o, u => a, col, s => null, s => has, box, forced), folder, file);
            var lang = Lang.Code;
            try { foreach (var code in new[] { "en", "ru", "de", "fr", "pl" }) { Lang.Set(code); Shot(new ManagerWindow(() => Manager.Load(doc), () => 2, 5, true, (a, r, o) => false, () => new List<ScheduleOffer>()), folder, "templates-" + code); } }
            finally { Lang.Set(lang); }
            try { foreach (var code in new[] { "ru", "de" }) { Lang.Set(code); Shot(new DimensionTypeWindow(NodeAnnotations.Types(doc).Select(t => new ScheduleOffer { Key = t.UniqueId, Label = t.Name, Enabled = true }).ToList(), NodeAnnotations.Types(doc).Last().UniqueId), folder, "dimtype-" + code); } }
            finally { Lang.Set(lang); }
            var some = new List<StatusRow>
            {
                new StatusRow { Level = Severity.Error, Name = "R6-1", Title = "R6", Where = "HEB 300 (1) / IPE 400 (2)", Notes = { new Check(Severity.Error, "Not met: Nuts clear the beam web: 12 < 18"), new Check(Severity.Warning, "Not met: Row pitch p1 = 40 < 2.2·d0 = 48.4 (EN 1993-1-8 Tab. 3.3)") } },
                new StatusRow { Level = Severity.Warning, Name = "K2-1", Title = "P1", Where = "HEB 300 (1) / IPE 300 (3)", Notes = { new Check(Severity.Warning, Status.ByHand) } },
                new StatusRow { Level = Severity.Ok, Seen = true, Name = "P1-3", Title = "P1", Where = "HEB 300 (4) / IPE 300 (5)", Notes = { new Check(Severity.Warning, "Not met: Cap plate t = 12 < 20 (usual 20–30)") } }
            };
            try { foreach (var code in new[] { "en", "ru", "de" }) { Lang.Set(code); Shot(new StatusWindow(some, true, r => { }, (r, on) => { }), folder, "status-" + code); } }
            finally { Lang.Set(lang); }
            Shot(new CatalogWindow(null, new Dictionary<string, int> { [Registry.Types.Keys.First()] = 3 }), folder, "catalog");
            foreach (var (top, way) in new[] { (true, 0), (false, 1), (true, 2), (true, 3) }) { var cw = new CatalogWindow(null, new Dictionary<string, int>()); cw.Shown(top, way); Shot(cw, folder, "catalog-" + (top ? "top" : "middle") + way); }
            Log.Write($"UI shots: done, {Math.Min(n, 4)} pair(s), selection left {uidoc.Selection.GetElementIds().Count}, {folder}");
            return Result.Succeeded;
        }

        /// <summary>Developer command "UiSizes": in every type that suits the first pairs of the model each plate size is made larger, the connection is opened
        /// again (as built since v137, and as an older one), and the size is made smaller and back to the usual one. Logged as SIZES; no pictures, the model is not changed.</summary>
        public static Result Sizes(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; var seen = new HashSet<string>(); int good = 0, bad = 0;
            var all = new FilteredElementCollector(doc).WhereElementIsNotElementType()
                .WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralColumns), new ElementCategoryFilter(BuiltInCategory.OST_StructuralFraming))).ToList();
            foreach (var m in Pairs.ColumnBeam(doc, all).Take(40))
                foreach (var type in Registry.Types.Values.Where(t => !seen.Contains(t.Kind)))
                {
                    object ctx; try { ctx = type.Analyze(doc, m); } catch (OokException) { continue; }
                    seen.Add(type.Kind); ParamSet def = null;
                    var h = new TemplateHost { Kind = type.Kind, Code = Registry.Code(type.Kind), Defaults = () => new ParamSet(def ?? (def = AutoSize.Defaults(type, doc, ctx))) };
                    ParamWindow W(ParamSet p, bool edit) => new ParamWindow(type, type.Fields(doc, ctx), p, v => type.Evaluate(ctx, v), edit, h, ctx: ctx);
                    try
                    {
                        foreach (var f in type.Fields(doc, ctx).Where(x => x.Inner != null))
                        {
                            var w = W(h.Defaults(), false); double usual = w.Values.D(f.Key); if (!(w.RangeOf(f.Key) is var (lo, hi)) || hi - usual < 5) { w.Close(); continue; }
                            double big = Math.Min(hi, usual + 200); w.Type(f.Key, U.F(big), true); string first = w.ByHand; bool ok = w.Ready; var built = new ParamSet(w.Values); w.Close();
                            foreach (bool old in new[] { false, true })
                            {
                                var p = new ParamSet(built); if (old) p.Remove("_hand"); var e = W(p, true); string open = e.ByHand; double less = Math.Ceiling((usual + big) / 2);
                                string a = e.Type(f.Key, U.F(less), true); bool ok1 = e.Ready; string b = e.Type(f.Key, U.F(usual), true); bool ok2 = e.Ready && Math.Abs(e.Values.D(f.Key) - usual) < 3; e.Close();
                                bool pass = ok && ok1 && ok2; if (pass) good++; else bad++;
                                Log.Write($"SIZES {(pass ? "ok" : "BAD")} {h.Code} {f.Key}{(old ? " older" : "")}: {U.F(usual)} → {U.F(big)} (by hand {first}), opened by hand {open}; {a}; {b}");
                            }
                        }
                    }
                    catch (Exception ex) { bad++; Log.Write($"SIZES BAD {h.Code}: {ex}"); }
                }
            Log.Write($"SIZES done: {good} good, {bad} bad, {seen.Count} types"); return Result.Succeeded;
        }

        /// <summary>Developer command "UiFields P1,P7w" (none named: all): the rules of the dimensions window, tried on EVERY field of a type (docs/WINDOW.md).
        /// One field is changed; then: 1 what was typed stays; 2 only this field loses Auto; 3 Auto ticked again gives the first sizes back; 4 the connection opened
        /// again shows the same sizes and ticks; 5 the first value typed there gives the first sizes back; 6 the same for connections built before v137.</summary>
        public static Result Fields(UIApplication ui, string arg)
        {
            var doc = ui.ActiveUIDocument.Document; var seen = new HashSet<string>(); int good = 0; var bad = new Dictionary<string, int>(); var want = arg.Split(',', ' ').Where(x => x != "").ToList();
            var all = new FilteredElementCollector(doc).WhereElementIsNotElementType()
                .WherePasses(new LogicalOrFilter(new ElementCategoryFilter(BuiltInCategory.OST_StructuralColumns), new ElementCategoryFilter(BuiltInCategory.OST_StructuralFraming))).ToList();
            var types = Registry.Types.Values.Where(t => want.Count == 0 || want.Contains(Registry.Code(t.Kind))).ToList();
            foreach (var m in Pairs.ColumnBeam(doc, all).Take(40))
                foreach (var type in types.Where(t => !seen.Contains(t.Kind)))
                {
                    object ctx; try { ctx = type.Analyze(doc, m); } catch (OokException) { continue; }
                    seen.Add(type.Kind); var time = System.Diagnostics.Stopwatch.StartNew(); string code = Registry.Code(type.Kind); int n = 0;
                    try
                    {
                        var def = AutoSize.Defaults(type, doc, ctx); var fields = type.Fields(doc, ctx);
                        var h = new TemplateHost { Kind = type.Kind, Code = code, Defaults = () => new ParamSet(def) };
                        ParamWindow W(ParamSet p, bool edit) => new ParamWindow(type, type.Fields(doc, ctx), p, v => type.Evaluate(ctx, v), edit, h, ctx: ctx);
                        string Diff(Dictionary<string, string> a, Dictionary<string, string> b, string but = null) => string.Join("; ", a.Where(kv => kv.Key != but && !ParamWindow.SameShown(kv.Value, b[kv.Key])).Select(kv => $"{kv.Key} {kv.Value}→{b[kv.Key]}"));
                        string Sets(HashSet<string> a, HashSet<string> b) => string.Join(" ", a.Except(b).Select(x => "-" + x).Concat(b.Except(a).Select(x => "+" + x)));
                        foreach (var f in fields.Where(x => x.Kind != FieldKind.Info))
                        {
                            var w = W(h.Defaults(), false); var s0 = w.Now(); var h0 = w.Hand(); string usual = s0[f.Key], v;
                            if (!w.Shows(f.Key)) { w.Close(); continue; }
                            if (f.Kind == FieldKind.Bool) v = usual == "1" ? "0" : "1";
                            else if (f.Kind == FieldKind.Choice) { int i = f.Pick(usual); if (f.Options.Count < 2) { w.Close(); continue; } v = f.Options[i + 1 < f.Options.Count ? i + 1 : i - 1]; }
                            else { U.TryParse(usual, out var d); v = U.F(f.Count ? d + 1 : Math.Round(d) + (f.Inner != null ? 40 : 10)); }
                            void Test(string rule, string diff) { n++; if (diff == "") { good++; return; } string k = code + " " + rule; bad[k] = bad.TryGetValue(k, out var c) ? c + 1 : 1; Log.Write($"FIELDS BAD {code} {f.Key} {usual}→{v} rule {rule}: {diff}"); }
                            w.Put(f.Key, v); var s1 = w.Now(); var h1 = w.Hand(); var built = new ParamSet(w.Values);
                            if (f.Inner == null) Test("1 typed stays", ParamWindow.SameShown(s1[f.Key], v) ? "" : "shows " + s1[f.Key]);
                            var h2 = new HashSet<string>(h0) { f.Key }; Test("2 ticks", Sets(h2, h1));
                            if (!h0.Contains(f.Key) && w.TickAuto(f.Key)) Test("3 Auto again", Diff(s0, w.Now()));
                            w.Close();
                            if (f.Kind == FieldKind.Number)
                            {
                                // 7 a much larger number is kept too, in the window and in the model; a plate size may stop at a limit with its reason
                                U.TryParse(usual, out var d); string far = U.F(f.Count ? d + 8 : Math.Round(d * 2.5) + 100); var b = W(h.Defaults(), false); b.Put(f.Key, far); string sees = b.Now()[f.Key], takes = b.Taken(f.Key), note = b.Note(f.Key);
                                bool same = ParamWindow.SameShown(sees, far), why = f.Inner != null && note.Contains(". ") && note.Count(ch => ch == '.') >= 2;
                                Test("7 large", same ? f.Inner != null || ParamWindow.SameShown(takes, far) ? "" : $"{far} typed, the model takes {takes}; {b.Failed()}" : why ? "" : $"{far} typed, shows {sees}, \"{note}\"");
                                if (f.Inner != null) Log.Write($"FAR {code} {f.Key} {usual}→{far}: shows {sees}, gives {takes}, \"{note}\"; {b.Failed()}"); b.Close();
                            }
                            var e = W(new ParamSet(built), true); Test("4 opened again", Diff(s1, e.Now()) + Sets(h1, e.Hand()));
                            e.Put(f.Key, usual); Test("5 back", Diff(s0, e.Now())); e.Close();
                            var older = new ParamSet(built); older.Remove("_hand"); e = W(older, true); string o = Diff(s1, e.Now()); e.Put(f.Key, usual); // which of the sizes was typed is not known there (6 bolt rows or a plate of 485): nothing may be blocked
                            Test("6 older", o + (o != "" || ParamWindow.SameShown(e.Now()[f.Key], usual) && e.Agrees ? "" : "blocked: " + Diff(s0, e.Now()))); e.Close();
                        }
                    }
                    catch (Exception ex) { bad[code + " error"] = 1; Log.Write($"FIELDS BAD {code}: {ex}"); }
                    Log.Write($"FIELDS {code}: {n} tests, {time.ElapsedMilliseconds / 1000} s");
                }
            Log.Write($"FIELDS done: {good} good, {bad.Values.Sum()} bad, {seen.Count} types. " + string.Join("; ", bad.Select(kv => $"{kv.Key} ×{kv.Value}"))); return Result.Succeeded;
        }

        public static void Shot(Window w, string folder, string name, Action<Window> act = null)
        {
            try
            {
                w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -20000; w.Top = 0; w.ShowInTaskbar = false; w.ShowActivated = false;
                w.Show();
                w.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle); // Loaded handlers and layout
                act?.Invoke(w);
                w.Dispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);
                var c = (FrameworkElement)w.Content;
                var size = new Size(c.ActualWidth + c.Margin.Left + c.Margin.Right, c.ActualHeight + c.Margin.Top + c.Margin.Bottom);
                var dv = new DrawingVisual();
                using (var dc = dv.RenderOpen())
                {
                    dc.DrawRectangle(Brushes.White, null, new Rect(size));
                    dc.DrawRectangle(new VisualBrush(c) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, new Rect(c.Margin.Left, c.Margin.Top, c.ActualWidth, c.ActualHeight));
                }
                var bmp = new RenderTargetBitmap((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height), 96, 96, PixelFormats.Pbgra32);
                bmp.Render(dv);
                var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
                using (var fs = File.Create(Path.Combine(folder, name + ".png"))) enc.Save(fs);
            }
            catch (Exception ex) { Log.Write("UI shot " + name + ": " + ex); }
            finally { try { w.Close(); } catch { } }
        }
    }
}
