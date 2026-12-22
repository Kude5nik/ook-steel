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
            Loader.Commands["SectionColors"] = Run;
            SelfTest.Paint = ColorService.PaintByRole;
            Loader.Commands["ColorsTest"] = ui => ColorsTest.Run(ui); Loader.Commands["ColorsTestFile"] = ui => ColorsTest.Run(ui, false);
            // Pavel 2026-12-22: colours are given and removed only with the Section Colors button, never by building a connection
            Flow.AfterBuild -= OnBuilt;   // Register may run again after a reload (also drops the hook of an older loaded copy of this class)
        }

        static void OnBuilt(Document doc, Ook.Steel.Core.Storage.ConnectionRecord rec) => ColorService.AfterBuild(doc, rec);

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
                List<ColorRow> RowsOf(ColorMode m)
                {
                    var targets = ColorService.AllTargets(doc, m);
                    if (m == (now ?? m)) { var keys = new HashSet<string>(targets.Select(t => t.Key)); orphans = map.Values.Where(v => !keys.Contains(v.Key) && !PartRole.All.Contains(v.Key.StartsWith("R|") ? v.Key.Substring(2) : "")).ToList(); }
                    // another mode: the model is coloured anew, every placed part gets the colour of that mode
                    if (now != null && m != now) return targets.Select(t => new ColorRow { Target = t, Action = t.Count > 0 ? RowAction.Palette : RowAction.None }).ToList();
                    return targets.Select(t => new ColorRow { Target = t, Current = map.TryGetValue(t.Key, out var e) ? e.Color : (Rgb?)null,
                        Action = m == ColorMode.Role && t.Group == ColorGroup.Bolt && e != null && e.Color.Packed == Palette.OldRoleBolt.Packed ? RowAction.Palette : RowAction.None }).ToList();
                }
                var win = new ColorsWindow(RowsOf, now, map.Count > 0);
                win.PickColor = start =>
                {
                    using (var dlg = new ColorSelectionDialog())
                    {
                        dlg.OriginalColor = new Color(start.R, start.G, start.B);
                        if (dlg.Show() != ItemSelectionDialogResult.Confirmed) return null;
                        var c = dlg.SelectedColor;
                        return new Rgb(c.Red, c.Green, c.Blue);
                    }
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
                if (otherMode) { toDelete.AddRange(map.Values.Select(v => v.FilterId)); removed += map.Count; map.Clear(); }
                foreach (var r in w.Rows.Where(r => r.Action == RowAction.Remove && map.ContainsKey(r.Target.Key)))
                { toDelete.Add(map[r.Target.Key].FilterId); map.Remove(r.Target.Key); removed++; }
                if (w.RemoveUnused && !otherMode) foreach (var o in orphans) { toDelete.Add(o.FilterId); map.Remove(o.Key); removed++; }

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
                        e.Color = ColorService.NextColor(r.Target, map, mode);
                        map[r.Target.Key] = e; changed++;
                    }
                    else { map[r.Target.Key] = ColorService.CreateFilter(doc, r.Target, ColorService.NextColor(r.Target, map, mode)); created++; }
                }
                if (w.ColorNew)
                    foreach (var r in w.Rows.Where(r => r.Target.Count > 0 && r.Action == RowAction.None && !map.ContainsKey(r.Target.Key)))
                    { map[r.Target.Key] = ColorService.CreateFilter(doc, r.Target, ColorService.NextColor(r.Target, map, mode)); created++; }

                if (mode == ColorMode.Role)
                    created += ColorService.CompleteRoles(doc, map, new HashSet<string>(w.Rows.Where(r => r.Action == RowAction.Remove).Select(r => r.Target.Key)));

                if (toDelete.Count > 0) doc.Delete(toDelete);
                ColorService.Save(doc, map, mode);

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
                if (w.ToActive && ColorService.CanColor(doc.ActiveView)) Add(doc.ActiveView);
                foreach (var h in coloured) holders[Ids.Value(h.Id)] = h;
                foreach (var h in holders.Values) { ColorService.ApplyTo(doc, h, map.Values, true); views++; }
                if (w.HiddenLine && ColorService.CanColor(doc.ActiveView)) ColorService.ShowColorsIn(doc.ActiveView);
                t.Commit();
            }
            Log.Write($"Colors window: {created} new, {changed} changed, {removed} removed, {views} views/templates updated");
            Msg.Info(Lang.T($"New colours: {created}\nChanged: {changed}\nRemoved: {removed}\nViews and templates updated: {views}"), Lang.T("Section Colors"));
        }
    }
}
