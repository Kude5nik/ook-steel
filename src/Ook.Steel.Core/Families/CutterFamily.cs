using System;
using System.IO;
using System.Linq;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Families
{
    /// <summary>"OOK_Cutter": a face based family that holds only a box void (cut with voids when loaded). It cuts a member by a plane:
    /// a column top or a beam end to a slope, where coping and solid cuts do not work. Nothing of it is visible in the model, but a selection
    /// window catches it, so the void should not be much larger than the part it cuts off (Pavel 2026-12-24).
    /// Local axes: the void starts at the origin along X, is centred on Y and goes up from the host plane along Z.
    /// The largest one is embedded in the plugin (Resources/Cutter.rfa); the smaller ones are made from it once per Revit version and kept
    /// beside the weld family.</summary>
    public static class CutterFamily
    {
        /// <summary>The largest cutter; the smaller ones add their size: "OOK_Cutter 300x60x150".</summary>
        public const string Name = "OOK_Cutter";
        /// <summary>Size of the largest void along X and Z, and along Y (mm).</summary>
        public const double Length = 3000, Width = 2000;

        /// <summary>A smaller void: along X, across (Y, centred) and up from the plane (Z), mm.</summary>
        public sealed class Box
        {
            public readonly double L, W, H;
            /// <summary>Test only: the void is shown at the Coarse detail level only.</summary>
            public readonly bool Coarse;
            public Box(double l, double w, double h, bool coarse = false) { L = l; W = w; H = h; Coarse = coarse; }
            public string Family => $"{Name} {U.F(L)}x{U.F(W)}x{U.F(H)}" + (Coarse ? " coarse" : "");
            internal string Path => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(WeldFamily.CachePath), Family + ".rfa");
        }

        /// <summary>From small to large: plates, flanges and webs of beam ends, column tops.</summary>
        static readonly Box[] Boxes = { new Box(300, 60, 150), new Box(300, 300, 150), new Box(600, 300, 300), new Box(1200, 600, 600) };

        /// <summary>Room round the part that is cut off, mm.</summary>
        const double Spare = 10;

        /// <summary>The smallest void that takes a part of this size and is ready in the project or on this computer; null: only the largest one.</summary>
        internal static Box Pick(double l, double w, double h) =>
            Only ?? Boxes.FirstOrDefault(b => b.L >= l + 2 * Spare && b.W >= w + 2 * Spare && b.H >= h + Spare && File.Exists(b.Path));

        /// <summary>Test only: this void and no other.</summary>
        internal static Box Only;

        public static bool Is(Element e) => (e as FamilyInstance)?.Symbol?.FamilyName is string f && (f == Name || f.StartsWith(Name + " ", StringComparison.Ordinal));

        /// <summary>Makes the smaller cutters on this computer when they are missing. OUTSIDE a transaction. A failure is only logged: the
        /// largest cutter is used then. The families come into the project with the cut itself (Type).</summary>
        public static void Ensure(Document doc)
        {
            foreach (var b in Boxes) if (!Make(doc, b)) return;   // one failure is enough, the others would fail too
        }

        /// <summary>Must be called inside a transaction.</summary>
        internal static FamilySymbol Type(Document doc, Box box)
        {
            var name = box?.Family ?? Name;
            var f = FamilyService.Find(doc, new[] { name });
            if (f == null)
            {
                doc.LoadFamily(box?.Path ?? FamilyService.ExtractResource("Cutter.rfa", Name + ".rfa"), out f);
                f = f ?? FamilyService.Find(doc, new[] { name }) ?? throw new OokException("Cutter family is not loaded: " + name);
                Log.Write("Loaded cutter family " + name);
            }
            var s = FamilyService.Symbols(f).First();
            if (!s.IsActive) s.Activate();
            return s;
        }

        /// <summary>Developer command "CutterTest": cuts the top of a column (the selected one or the first found) with the usual small cutter and with one
        /// that is shown at the Coarse level only (Pavel 2026-12-24), and logs the volume of the column at every detail level: the cut has to stay
        /// at Medium and Fine too. Rolled back.</summary>
        public static Autodesk.Revit.UI.Result Test(Autodesk.Revit.UI.UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document;
            var col = ui.ActiveUIDocument.Selection.GetElementIds().Select(doc.GetElement).FirstOrDefault(Pairs.IsColumn) ?? new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().FirstOrDefault(InstanceVoidCutUtils.CanBeCutWithVoid);
            if (col == null) { Log.Write("CUTTER: no column"); return Autodesk.Revit.UI.Result.Cancelled; }
            string Volumes() => string.Join(", ", new[] { ViewDetailLevel.Coarse, ViewDetailLevel.Medium, ViewDetailLevel.Fine }.Select(l =>
            {
                double v = 0; void Add(GeometryElement ge) { foreach (var o in ge) if (o is Solid s) v += s.Volume; else if (o is GeometryInstance gi) Add(gi.GetInstanceGeometry()); }
                Add(col.get_Geometry(new Options { DetailLevel = l })); return $"{l} {v * Math.Pow(304.8, 3) / 1000:0} cm³";
            }));
            var boxes = Boxes.Concat(new[] { new Box(600, 300, 300, true), new Box(1200, 600, 600, true) }).ToList(); bool made = true;
            foreach (var b in boxes) made &= Make(doc, b);
            Log.Write($"CUTTER column {Ids.Value(col.Id)}, families {(made ? "made" : "NOT made")}; whole: {Volumes()}");
            using (var tg = new TransactionGroup(doc, "Ook cutter test"))
            {
                tg.Start();
                foreach (var b in boxes)
                    using (var t = new Transaction(doc, "cut"))
                    {
                        SelfTest.Quiet(t); t.Start();
                        try
                        {
                            var (min, max) = Geometry.GeoUtil.Extents(col, XYZ.Zero, XYZ.BasisX, XYZ.BasisY, XYZ.BasisZ); var mid = new XYZ((min[0] + max[0]) / 2, (min[1] + max[1]) / 2, max[2] - U.Ft(100));
                            double a = 10 * Math.PI / 180; Only = b;
                            bool cut = Geometry.Place.CutByPlane(doc, col, mid, new XYZ(-Math.Sin(a), 0, Math.Cos(a)), new XYZ(Math.Cos(a), 0, Math.Sin(a)), false);
                            Log.Write($"CUTTER {b.Family}: {(cut ? "cut" : "NOT cut")}: {Volumes()}");
                        }
                        catch (Exception ex) { Log.Write($"CUTTER {b.Family}: {ex.Message}"); }
                        finally { Only = null; Geometry.Place.WorkPlanes.Clear(); t.RollBack(); }
                    }
                tg.RollBack();
            }
            foreach (var b in boxes.Where(b => b.Coarse && File.Exists(b.Path))) File.Delete(b.Path);
            return Autodesk.Revit.UI.Result.Succeeded;
        }

        static bool _failed;
        /// <summary>Opens the embedded cutter and gives it a void of this size.</summary>
        internal static bool Make(Document doc, Box box)
        {
            if (File.Exists(box.Path)) return true;
            if (_failed) return false;   // one try per session
            Document fd = null; var part = box.Path + ".part.rfa";
            try
            {
                fd = doc.Application.OpenDocumentFile(FamilyService.ExtractBase("Cutter.rfa", "OOK_CutterBase_"));
                using (var t = new Transaction(fd, "Cutter " + box.Family))
                {
                    SelfTest.Quiet(t); t.Start();
                    var old = new FilteredElementCollector(fd).OfClass(typeof(GenericForm)).Cast<GenericForm>().Where(g => !g.IsSolid).Select(g => g.Id).ToList();
                    if (old.Count != 1) throw new OokException($"{old.Count} voids in the embedded cutter instead of 1");
                    fd.Delete(old);
                    double l = U.Ft(box.L), w = U.Ft(box.W / 2);
                    var pts = new[] { new XYZ(0, -w, 0), new XYZ(l, -w, 0), new XYZ(l, w, 0), new XYZ(0, w, 0) };
                    var loop = new CurveArray();
                    for (int i = 0; i < 4; i++) loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % 4]));
                    var prof = new CurveArrArray(); prof.Append(loop);
                    var v = fd.FamilyCreate.NewExtrusion(false, prof, SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero)), U.Ft(box.H));
                    if (box.Coarse) v.SetVisibility(new FamilyElementVisibility(FamilyElementVisibilityType.Model) { IsShownInCoarse = true, IsShownInMedium = false, IsShownInFine = false });
                    var fm = fd.FamilyManager; if (fm.CurrentType != null && fm.CurrentType.Name != box.Family) fm.RenameCurrentType(box.Family);
                    if (t.Commit() != TransactionStatus.Committed) throw new OokException("the void was not made");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(box.Path));
                fd.SaveAs(part, new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1 });
                fd.Close(false); fd = null;
                File.Move(part, box.Path);   // a power cut never leaves half a family under the final name
                Log.Write("Cutter family saved to " + box.Path);
                return true;
            }
            catch (Exception ex)
            {
                _failed = true; Log.Write("Cutter family " + box.Family + ", the largest one is used: " + ex);
                try { fd?.Close(false); } catch { }
                return false;
            }
        }
    }
}
