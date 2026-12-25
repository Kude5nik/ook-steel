using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core.UI;
using Autodesk.Revit.UI;
using Ook.Steel.Core;

namespace Ook.Steel.Colors
{
    public class Plugin : IOokPlugin
    {
        public void Register()
        {
            Loader.Commands["SectionColors"] = Run; Loader.Commands["ColorsShots"] = Shots;
            SelfTest.Paint = ColorService.PaintByRole;
            Loader.Commands["ColorsTest"] = ui => ColorsTest.Run(ui); Loader.Commands["ColorsTestFile"] = ui => ColorsTest.Run(ui, false);
            // colours are switched on and off only with the Section Colors button (Pavel 2026-12-22); in a coloured model a new connection is completed (2026-12-23)
            Flow.AfterBuild -= OnBuilt; Flow.AfterBuild += OnBuilt;   // Register may run again after a reload
        }

        static void OnBuilt(Document doc, Ook.Steel.Core.Storage.ConnectionRecord rec) => ColorService.AfterBuild(doc, rec);

        /// <summary>Developer command: pictures of the window for both schemes, nothing is changed.</summary>
        static Result Shots(UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document; var folder = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Log.PathName), "ui-shots"); System.IO.Directory.CreateDirectory(folder); var lang = Lang.Code;
            try
            {
                foreach (var code in new[] { "ru", "en", "de" })
                    foreach (var m in new[] { ColorMode.Role, ColorMode.Section }) { Lang.Set(code); UiShots.Shot(new ColorsWindow(x => RowsOf(doc, x, null, new Dictionary<string, ColorEntry>()), m, false), folder, $"colors-{code}-{m}"); }
            }
            finally { Lang.Set(lang); }
            Log.Write("Colors shots: done"); return Result.Succeeded;
        }

        /// <summary>The lines of the window: every type, its colour in the model and the colour the scheme gives it.</summary>
        static List<ColorRow> RowsOf(Document doc, ColorMode m, ColorMode? now, Dictionary<string, ColorEntry> map)
        {
            var targets = ColorService.AllTargets(doc, m); var off = ColorService.Removed(doc); bool anew = now != null && m != now;   // another mode: the model is coloured anew, every placed part gets the colour of that mode
            var rows = targets.Select(t => new ColorRow { Target = t, Off = !anew && off.Contains(t.Key), Current = !anew && map.TryGetValue(t.Key, out var e) ? e.Color : (Rgb?)null }).ToList();
            // the first bolt colour of the role mode was too light: such models are given the new one
            foreach (var r in rows.Where(r => m == ColorMode.Role && r.Target.Group == ColorGroup.Bolt && r.Current?.Packed == Palette.OldRoleBolt.Packed)) r.Current = null;
            // the colours the scheme hands out, shown before they are applied: in the order Apply gives them
            var next = anew ? new Dictionary<string, ColorEntry>() : new Dictionary<string, ColorEntry>(map);
            foreach (var r in rows.Where(r => r.Target.Count > 0 && !r.Current.HasValue && !r.Off)) { next.Remove(r.Target.Key); r.Next = ColorService.NextColor(r.Target, next, m); next[r.Target.Key] = new ColorEntry { Key = r.Target.Key, Color = r.Next.Value }; }
            foreach (var r in rows.Where(r => !r.Next.HasValue)) r.Next = r.Current ?? ColorService.NextColor(r.Target, next, m);
            return rows;
        }

        public static Result Run(UIApplication uiapp)
        {
            var uidoc = uiapp.ActiveUIDocument;
            if (uidoc == null) return Result.Cancelled;
            var doc = uidoc.Document;
            try
            {
                var map = ColorService.Load(doc);
                var now = ColorService.ModeOf(doc);
                var orphans = new List<ColorEntry>();
                List<ColorRow> Rows(ColorMode m)
                {
                    var targets = ColorService.AllTargets(doc, m);
                    if (m == (now ?? m)) { var keys = new HashSet<string>(targets.Select(t => t.Key)); orphans = map.Values.Where(v => !keys.Contains(v.Key) && !PartRole.All.Contains(v.Key.StartsWith("R|", StringComparison.Ordinal) ? v.Key.Substring(2) : "")).ToList(); }
                    return RowsOf(doc, m, now, map);
                }
                var open = Views.Open(doc); bool can = ColorService.CanColor(open); var holder = can ? ColorService.FilterHolder(doc, open) : null;
                var win = new ColorsWindow(Rows, now, map.Count > 0, can, holder != null && holder.Id != open.Id ? holder.Name : null);
                win.PickColor = start =>
                {
                    try
                    {
                        using var dlg = new ColorSelectionDialog();
                        dlg.OriginalColor = new Color(start.R, start.G, start.B);
                        if (dlg.Show() != ItemSelectionDialogResult.Confirmed) return null;
                        var c = dlg.SelectedColor;
                        return new Rgb(c.Red, c.Green, c.Blue);
                    }
                    finally { Look.KeepModal(win); }
                };
                if (win.ShowDialog() != true) return Result.Cancelled;
                Apply(doc, win, map, orphans, now != null && now != win.Mode);
                return Result.Succeeded;
            }
            catch (OokException ex) { Msg.Info(Lang.T(ex.Message)); return Result.Cancelled; }
            catch (Exception ex) { Log.Write(ex.ToString()); Msg.Error(Lang.T("Error") + ": " + Lang.T(ex.Message) + "\n\n" + Lang.T("Details are in") + " " + Log.PathName); return Result.Failed; }
        }

        static void Apply(Document doc, ColorsWindow w, Dictionary<string, ColorEntry> map, List<ColorEntry> orphans, bool otherMode)
        {
            int created = 0, changed = 0, removed = 0, views = 0;
            if (w.Mode == ColorMode.Role) ShopParams.Ensure(doc);   // the role filters need the parameter (own transaction)
            using (var t = new Transaction(doc, "Ook: section colors"))
            {
                t.Start();
                var toDelete = new List<ElementId>(); var mode = w.Mode;
                // views that show colours now keep showing them
                var coloured = ColorService.ColoredHolders(doc, map);
                var off = otherMode ? new HashSet<string>() : ColorService.Removed(doc);
                if (otherMode) { toDelete.AddRange(map.Values.Select(v => v.FilterId)); removed += map.Count; map.Clear(); }
                foreach (var r in w.Rows.Where(r => r.Action == RowAction.Remove && map.ContainsKey(r.Target.Key)))
                { toDelete.Add(map[r.Target.Key].FilterId); map.Remove(r.Target.Key); removed++; off.Add(r.Target.Key); }
                if (!otherMode) foreach (var o in orphans) { toDelete.Add(o.FilterId); map.Remove(o.Key); removed++; }

                // explicit colours first, then palette colours, so the palette skips colours just chosen
                foreach (var r in w.Rows.Where(r => r.Action == RowAction.SetColor))
                {
                    if (map.TryGetValue(r.Target.Key, out var e)) { e.Color = r.NewColor; changed++; }
                    else { map[r.Target.Key] = ColorService.CreateFilter(doc, r.Target, r.NewColor); created++; }
                }
                foreach (var r in w.Rows.Where(r => r.Action == RowAction.Palette))
                {
                    if (map.TryGetValue(r.Target.Key, out var e))
                    {
                        map.Remove(r.Target.Key);                       // exclude its own colour from "used"
                        e.Color = r.Next ?? ColorService.NextColor(r.Target, map, mode);
                        map[r.Target.Key] = e; changed++;
                    }
                    else { map[r.Target.Key] = ColorService.CreateFilter(doc, r.Target, r.Next ?? ColorService.NextColor(r.Target, map, mode)); created++; }
                }
                if (removed > 0 && !w.Rows.Any(r => r.Target.Count > 0 && map.ContainsKey(r.Target.Key)))
                {
                    // the last colour that can be seen was removed: the filters of roles without parts go too, the model has no colours any more
                    toDelete.AddRange(map.Values.Select(v => v.FilterId)); removed += map.Count; map.Clear(); off.Clear();
                }
                else if (mode == ColorMode.Role && map.Count > 0) created += ColorService.CompleteRoles(doc, map, off);

                if (toDelete.Count > 0) doc.Delete(toDelete);
                ColorService.Save(doc, map, mode, off);

                // views chosen in the window plus every view that already shows colours
                var holders = new Dictionary<long, View>();
                void Add(View v) { var h = ColorService.FilterHolder(doc, v); if (h != null) holders[Ids.Value(h.Id)] = h; }
                foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(ColorService.CanColor))
                {
                    var vt = v.ViewType;
                    if ((w.To3D && vt == ViewType.ThreeD)
                        || (w.ToPlans && (vt == ViewType.FloorPlan || vt == ViewType.EngineeringPlan || vt == ViewType.CeilingPlan || vt == ViewType.AreaPlan))
                        || (w.ToSections && (vt == ViewType.Section || vt == ViewType.Elevation || vt == ViewType.Detail)))
                        Add(v);
                }
                if (w.ToActive && ColorService.CanColor(Views.Open(doc))) Add(Views.Open(doc));
                foreach (var h in coloured) holders[Ids.Value(h.Id)] = h;
                foreach (var h in holders.Values) { ColorService.ApplyTo(doc, h, map.Values, true); views++; }
                if (w.ToActive && ColorService.CanColor(Views.Open(doc))) ColorService.ShowColorsIn(Views.Open(doc));
                t.Commit();
            }
            Log.Write($"Colors window: {created} new, {changed} changed, {removed} removed, {views} views/templates updated");
            Msg.Info(Lang.T($"New colours: {created}\nChanged: {changed}\nRemoved: {removed}\nViews and templates updated: {views}"), Lang.T("Section Colors"));
        }
    }
}
