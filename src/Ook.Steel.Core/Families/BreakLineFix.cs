using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace Ook.Steel.Core.Families
{
    /// <summary>Developer command "BreakLineFix" (Revit 2022, the oldest version). Inside the break line family a zigzag stands on a straight line and
    /// hides it with a white rectangle, which also covers a piece of the member (Pavel 2026-12-25). The rectangle becomes a hair-thin strip along the
    /// line plus the inside of the teeth that dip into the member. The family gets a version number, so that projects with the older one are updated.
    /// Saved to the folder "english" next to the log; from there it goes to Resources.</summary>
    public static class BreakLineFix
    {
        /// <summary>Type parameter with the version of the family.</summary>
        public const string VersionName = "Break Line Version";
        public const int Version = 2;
        const double Hair = 0.12;   // mm on paper, half the height of the strip that hides the straight line

        static void Line(string s) => Log.Write("BREAKLINE " + s);

        internal class Overwrite : IFamilyLoadOptions
        {
            public bool OnFamilyFound(bool inUse, out bool overwrite) { overwrite = true; return true; }
            public bool OnSharedFamilyFound(Family f, bool inUse, out FamilySource source, out bool overwrite) { source = FamilySource.Family; overwrite = true; return true; }
        }

        static void Do(Document d, string what, Action a)
        {
            using (var t = new Transaction(d, what))
            {
                SelfTest.Quiet(t); t.Start(); a(); d.Regenerate();
                if (t.Commit() != TransactionStatus.Committed) throw new OokException(what + ": rolled back");
            }
        }

        public static Result Run(UIApplication ui)
        {
            Document fd = null;
            try
            {
                var dir = Path.Combine(Path.GetDirectoryName(Log.PathName), "english"); Directory.CreateDirectory(dir); var dst = Path.Combine(dir, "BreakLine.rfa");
                fd = ui.Application.OpenDocumentFile(FamilyService.ExtractResource("BreakLine.rfa", "src_BreakLine.rfa"));
                int done = 0;
                foreach (var nf in new FilteredElementCollector(fd).OfClass(typeof(Family)).Cast<Family>().Where(f => f.IsEditable && !string.IsNullOrEmpty(f.Name)).ToList())
                {
                    var nd = fd.EditFamily(nf);
                    try { if (Teeth(nd, nf.Name)) { nd.LoadFamily(fd, new Overwrite()); done++; } }
                    finally { nd.Close(false); }
                }
                if (done != 1) throw new OokException($"{done} zigzag families changed instead of 1");
                Do(fd, "version", () =>
                {
                    var fm = fd.FamilyManager; var p = fm.get_Parameter(VersionName) ?? fm.AddParameter(VersionName, GroupTypeId.IdentityData, SpecTypeId.Int.Integer, false);
                    foreach (var t in fm.Types.Cast<FamilyType>().ToList()) { if (!string.IsNullOrWhiteSpace(t.Name)) fm.CurrentType = t; fm.Set(p, Version); }
                });
                fd.SaveAs(dst, new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1, Compact = true });
                Line("saved: " + dst); return Result.Succeeded;
            }
            catch (Exception ex) { Line("FAILED: " + ex); return Result.Failed; }
            finally { try { fd?.Close(false); } catch { } }
        }

        /// <summary>The zigzag: visible lines that leave the axis y = 0, and a mask over them.</summary>
        static bool Teeth(Document nd, string name)
        {
            var curves = new FilteredElementCollector(nd).OfClass(typeof(CurveElement)).Cast<CurveElement>().Where(c => c.GeometryCurve is Line && c.GeometryCurve.IsBound).ToList();
            var masks = new FilteredElementCollector(nd).OfClass(typeof(FilledRegion)).Cast<FilledRegion>().ToList();
            foreach (var c in curves) Line($"{name}: {c.GetType().Name} {c.Id} {c.LineStyle?.Name} {Log.P(c.GeometryCurve.GetEndPoint(0))} .. {Log.P(c.GeometryCurve.GetEndPoint(1))}");
            foreach (var m in masks) Line($"{name}: region {m.Id} mask {m.IsMasking} " + string.Join(" | ", m.GetBoundaries().SelectMany(l => l).Select(l => Log.P(l.GetEndPoint(0)))));
            foreach (var d in new FilteredElementCollector(nd).OfClass(typeof(Dimension))) Line($"{name}: dimension {d.Id}");
            var mask = masks.Where(m => m.IsMasking).ToList(); if (mask.Count == 0) return false;
            // the border of the mask is drawn with invisible lines, the teeth with visible ones; both may lie on the border
            double eps = U.Ft(0.01); int hide = (int)BuiltInCategory.OST_InvisibleLines;
            bool Shown(CurveElement c) => !((c.LineStyle as GraphicsStyle)?.GraphicsStyleCategory is Category k && Ids.Value(k.Id) == hide);
            var teeth = curves.Where(Shown).Select(c => c.GeometryCurve).ToList();
            if (teeth.Count(t => Math.Abs(t.GetEndPoint(0).Y - t.GetEndPoint(1).Y) > eps) < 2) return false;     // the end piece ("Конец") has no teeth
            // one line from left to right
            var left = teeth.ToList(); var ends = teeth.SelectMany(t => new[] { t.GetEndPoint(0), t.GetEndPoint(1) }).ToList(); var at = ends.OrderBy(p => p.X).ThenBy(p => Math.Abs(p.Y)).First(); var way = new List<XYZ> { at };
            while (left.Count > 0)
            {
                var next = left.FirstOrDefault(t => t.GetEndPoint(0).DistanceTo(at) < eps || t.GetEndPoint(1).DistanceTo(at) < eps); if (next == null) break;
                at = next.GetEndPoint(0).DistanceTo(at) < eps ? next.GetEndPoint(1) : next.GetEndPoint(0); way.Add(at); left.Remove(next);
            }
            if (left.Count > 0 || way.Count < 4) throw new OokException($"{name}: the zigzag is not one line ({way.Count} points, {left.Count} lines left)");
            // the visible lines belong to the sketches of the masks and go with them: drawn again as lines of their own
            var ink = curves.First(c => Shown(c)).LineStyle; var hidden = curves.Select(c => c.LineStyle).FirstOrDefault(l => l != null && l.Id != ink.Id)?.Id ?? throw new OokException("No invisible line in the family.");
            // the inside of the teeth below the axis (the member lies there)
            var loops = new List<CurveLoop>(); var low = new List<XYZ>();
            void Close()
            {
                var pts = low.Where((p, i) => i == 0 || p.DistanceTo(low[i - 1]) > eps).ToList(); low.Clear(); if (pts.Count > 1 && pts[0].DistanceTo(pts[pts.Count - 1]) < eps) pts.RemoveAt(pts.Count - 1);
                if (pts.Count > 2) loops.Add(CurveLoop.Create(Enumerable.Range(0, pts.Count).Select(i => (Curve)Autodesk.Revit.DB.Line.CreateBound(pts[i], pts[(i + 1) % pts.Count])).ToList()));
            }
            for (int i = 0; i + 1 < way.Count; i++)
            {
                XYZ a = way[i], b = way[i + 1]; if (a.Y <= 0) low.Add(a);
                if (a.Y * b.Y < 0) { var x = a + (b - a) * (a.Y / (a.Y - b.Y)); low.Add(x); if (b.Y > 0) Close(); }
                else if (b.Y >= 0 && a.Y < 0) { low.Add(b); Close(); }
                else if (a.Y >= 0 && b.Y >= 0) low.Clear();
            }
            if (way[way.Count - 1].Y <= 0) low.Add(way[way.Count - 1]); Close();
            double x0 = way.Min(p => p.X), x1 = way.Max(p => p.X), h = U.Ft(Hair); var z = way[0].Z;
            double sl = U.Ft(0.42);   // slanted ends: Revit draws no line shorter than 0.8 mm
            var c4 = new[] { new XYZ(x0 - sl, -h, z), new XYZ(x1 - sl, -h, z), new XYZ(x1 + sl, h, z), new XYZ(x0 + sl, h, z) };
            Do(nd, "mask", () =>
            {
                // Revit 2022 cannot make a masking region by its API (2024 and later can): an opaque filled region without a pattern, or a white one, does the same
                var any = new FilteredElementCollector(nd).OfClass(typeof(FilledRegionType)).Cast<FilledRegionType>().FirstOrDefault() ?? throw new OokException("No filled region type in the family.");
                var type = (FilledRegionType)any.Duplicate("Ook Mask"); type.IsMasking = true;
                try { type.ForegroundPatternId = ElementId.InvalidElementId; type.BackgroundPatternId = ElementId.InvalidElementId; Line("mask without a pattern"); }
                catch (Exception ex)
                {
                    Line("white pattern: " + ex.Message); var white = new Color(255, 255, 255);
                    type.ForegroundPatternId = new FilteredElementCollector(nd).OfClass(typeof(FillPatternElement)).Cast<FillPatternElement>().First(f => f.GetFillPattern().IsSolidFill).Id;
                    type.ForegroundPatternColor = white; type.BackgroundPatternColor = white;
                }
                var view = mask[0].OwnerViewId; if (!(nd.GetElement(view) is View)) view = new FilteredElementCollector(nd).OfClass(typeof(View)).Cast<View>().First(v => !v.IsTemplate).Id;
                nd.Delete(mask.Select(m => m.Id).ToList());
                loops.Add(CurveLoop.Create(Enumerable.Range(0, 4).Select(i => (Curve)Autodesk.Revit.DB.Line.CreateBound(c4[i], c4[(i + 1) % 4])).ToList()));
                foreach (var l in loops)
                {
                    var r = FilledRegion.Create(nd, type.Id, view, new List<CurveLoop> { l }); r.SetLineStyleId(hidden);
                }
                // drawn last, over the masks
                for (int i = 0; i + 1 < way.Count; i++) nd.FamilyCreate.NewDetailCurve((View)nd.GetElement(view), Autodesk.Revit.DB.Line.CreateBound(way[i], way[i + 1])).LineStyle = ink;
            });
            Line($"{name}: {way.Count - 1} lines, mask replaced by {loops.Count} regions"); return true;
        }

        /// <summary>The loaded family is the present one.</summary>
        internal static bool IsNew(Family f) => FamilyService.Symbols(f).FirstOrDefault()?.LookupParameter(VersionName)?.AsInteger() >= Version;
    }
}
