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
    /// The largest one is embedded in the plugin (Resources/Cutter.rfa). From it one family with the sizes as instance parameters is made once per Revit
    /// version and kept beside the weld family: its void is as large as the part it cuts off (Pavel 2026-12-24). When that fails, a few fixed sizes.</summary>
    public static class CutterFamily
    {
        /// <summary>The largest cutter; the smaller ones add their size: "OOK_Cutter 300x60x150 Coarse".</summary>
        public const string Name = "OOK_Cutter";
        /// <summary>Size of the largest void along X and Z, and along Y (mm).</summary>
        public const double Length = 3000, Width = 2000;

        /// <summary>A smaller void: along X, across (Y, centred) and up from the plane (Z), mm.</summary>
        public sealed class Box
        {
            public readonly double L, W, H;
            public Box(double l, double w, double h) { L = l; W = w; H = h; }
            /// <summary>"Coarse": shown at the Coarse detail level only, so the cursor and a selection window do not catch it at Medium and Fine; it
            /// cuts at every level (CutterTest in Revit 2027, 2026-12-24).</summary>
            public string Family => $"{Name} {U.F(L)}x{U.F(W)}x{U.F(H)} Coarse";
            internal string Path => System.IO.Path.Combine(System.IO.Path.GetDirectoryName(WeldFamily.CachePath), Family + ".rfa");
        }

        /// <summary>The void with free sizes: it starts at the origin along X and along Y and goes up from the host plane.</summary>
        internal const string Sized = Name + " Sized Coarse";
        internal const string PL = "Cut Length", PW = "Cut Width", PH = "Cut Height";
        static string SizedPath => Path.Combine(Path.GetDirectoryName(WeldFamily.CachePath), Sized + ".rfa");
        /// <summary>Is it ready in the project or on this computer?</summary>
        internal static bool HasSized(Document doc) => Only == null && (FamilyService.Find(doc, new[] { Sized }) != null || File.Exists(SizedPath));

        /// <summary>From small to large: plates, flanges and webs of beam ends, column tops.</summary>
        static readonly Box[] Boxes = { new Box(300, 60, 150), new Box(300, 300, 150), new Box(600, 300, 300), new Box(1200, 600, 600) };

        /// <summary>Room round the part that is cut off, mm.</summary>
        internal const double Spare = 10;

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
            if (FamilyService.Find(doc, new[] { Sized }) != null || MakeSized(doc)) return;
            foreach (var b in Boxes) if (!Make(doc, b)) return;   // one failure is enough, the others would fail too
        }

        /// <summary>Must be called inside a transaction.</summary>
        internal static FamilySymbol Type(Document doc, Box box, bool sized = false)
        {
            var name = sized ? Sized : box?.Family ?? Name;
            var f = FamilyService.Find(doc, new[] { name });
            if (f == null)
            {
                doc.LoadFamily(sized ? SizedPath : box?.Path ?? FamilyService.ExtractResource("Cutter.rfa", Name + ".rfa"), out f);
                f = f ?? FamilyService.Find(doc, new[] { name }) ?? throw new OokException("Cutter family is not loaded: " + name);
                Log.Write("Loaded cutter family " + name);
            }
            var s = FamilyService.Symbols(f).First();
            if (!s.IsActive) s.Activate();
            return s;
        }

        /// <summary>Developer command "CutterTest": cuts the top of a column (the selected one or the first found) with every small cutter and logs the volume of
        /// the column at every detail level: the cutters are shown at the Coarse level only (Pavel 2026-12-24), the cut has to stay at Medium and Fine
        /// too. Rolled back.</summary>
        public static Autodesk.Revit.UI.Result Test(Autodesk.Revit.UI.UIApplication ui)
        {
            var doc = ui.ActiveUIDocument.Document;
            var col = ui.ActiveUIDocument.Selection.GetElementIds().Select(doc.GetElement).FirstOrDefault(Pairs.IsColumn) ?? new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_StructuralColumns).WhereElementIsNotElementType().FirstOrDefault(InstanceVoidCutUtils.CanBeCutWithVoid);
            if (col == null) { Log.Write("CUTTER: no column"); return Autodesk.Revit.UI.Result.Cancelled; }
            string Volumes() => string.Join(", ", new[] { ViewDetailLevel.Coarse, ViewDetailLevel.Medium, ViewDetailLevel.Fine }.Select(l =>
            {
                double v = 0; void Add(GeometryElement ge) { foreach (var o in ge) if (o is Solid s) v += s.Volume; else if (o is GeometryInstance gi) Add(Ook.Steel.Core.Geometry.Native.Keep(gi.GetInstanceGeometry())); }
                Add(Ook.Steel.Core.Geometry.Native.Keep(col.get_Geometry(new Options { DetailLevel = l }))); return $"{l} {v * Math.Pow(304.8, 3) / 1000:0} cm³";
            }));
            bool free = MakeSized(doc); Log.Write("CUTTER with free sizes " + (free ? "made" : "NOT made"));
            var boxes = new Box[] { null }.Concat(Boxes).ToArray(); bool made = true;
            foreach (var b in Boxes) made &= Make(doc, b);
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
                            Log.Write($"CUTTER {b?.Family ?? Sized}: {(cut ? "cut" : "NOT cut")}: {Volumes()}");
                        }
                        catch (Exception ex) { Log.Write($"CUTTER {b?.Family ?? Sized}: {ex.Message}"); }
                        finally { Only = null; Geometry.Place.WorkPlanes.Clear(); t.RollBack(); }
                    }
                tg.RollBack();
            }
            return Autodesk.Revit.UI.Result.Succeeded;
        }

        static bool _failed, _sizedFailed;

        /// <summary>The family with free sizes: the side faces of the void are locked to reference planes, two dimensions carry the parameters. It is
        /// measured with other sizes before it is saved.</summary>
        internal static bool MakeSized(Document doc)
        {
            if (File.Exists(SizedPath)) return true;
            if (_sizedFailed) return false;
            Document fd = null; var part = SizedPath + ".part.rfa";
            try
            {
                fd = doc.Application.OpenDocumentFile(FamilyService.ExtractBase("Cutter.rfa", "OOK_CutterBase_"));
                using (var t = new Transaction(fd, "Cutter " + Sized))
                {
                    SelfTest.Quiet(t); t.Start();
                    var old = new FilteredElementCollector(fd).OfClass(typeof(GenericForm)).Cast<GenericForm>().Where(g => !g.IsSolid).Select(g => g.Id).ToList();
                    if (old.Count != 1) throw new OokException($"{old.Count} voids in the embedded cutter instead of 1");
                    fd.Delete(old);
                    var fm = fd.FamilyManager; if (fm.CurrentType == null) fm.NewType(Sized); else if (fm.CurrentType.Name != Sized) fm.RenameCurrentType(Sized);
                    FamilyParameter Add(string n) => fm.AddParameter(n, GroupTypeId.Geometry, SpecTypeId.Length, true);
                    FamilyParameter pl = Add(PL), pw = Add(PW), ph = Add(PH);
                    double l = U.Ft(400), w = U.Ft(300), h = U.Ft(200);
                    fm.Set(pl, l); fm.Set(pw, w); fm.Set(ph, h);
                    var view = new FilteredElementCollector(fd).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().FirstOrDefault(v => !v.IsTemplate) ?? throw new OokException("no plan view in the family");
                    ReferencePlane Rp(XYZ a, XYZ b) => fd.FamilyCreate.NewReferencePlane(a, b, XYZ.BasisZ, view);
                    double e = U.Ft(100);
                    ReferencePlane x0 = Rp(new XYZ(0, -e, 0), new XYZ(0, w + e, 0)), x1 = Rp(new XYZ(l, -e, 0), new XYZ(l, w + e, 0)), y0 = Rp(new XYZ(-e, 0, 0), new XYZ(l + e, 0, 0)), y1 = Rp(new XYZ(-e, w, 0), new XYZ(l + e, w, 0));
                    x0.Pinned = true; y0.Pinned = true;
                    var pts = new[] { XYZ.Zero, new XYZ(l, 0, 0), new XYZ(l, w, 0), new XYZ(0, w, 0) }; var loop = new CurveArray();
                    for (int i = 0; i < 4; i++) loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % 4]));
                    var prof = new CurveArrArray(); prof.Append(loop);
                    var form = fd.FamilyCreate.NewExtrusion(false, prof, SketchPlane.Create(fd, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero)), h); form.StartOffset = 0;
                    form.SetVisibility(new FamilyElementVisibility(FamilyElementVisibilityType.Model) { IsShownInCoarse = true, IsShownInMedium = false, IsShownInFine = false });
                    fm.AssociateElementParameterToFamilyParameter(form.get_Parameter(BuiltInParameter.EXTRUSION_END_PARAM), ph);
                    fd.Regenerate();
                    // by its place: the normal of a face of a void may point either way
                    PlanarFace Side(XYZ n, double at) => Ook.Steel.Core.Geometry.Native.Keep(form.get_Geometry(new Options { ComputeReferences = true })).OfType<Solid>().SelectMany(s => s.Faces.OfType<PlanarFace>())
                        .FirstOrDefault(f => Math.Abs(f.FaceNormal.DotProduct(n)) > 0.999 && Math.Abs(f.Origin.DotProduct(n) - at) < U.Ft(1)) ?? throw new OokException("side face of the void not found");
                    foreach (var (n, at, rp) in new[] { (XYZ.BasisX, 0.0, x0), (XYZ.BasisX, l, x1), (XYZ.BasisY, 0.0, y0), (XYZ.BasisY, w, y1) }) fd.FamilyCreate.NewAlignment(view, rp.GetReference(), Side(n, at).Reference);
                    void Dim(ReferencePlane a, ReferencePlane b, Line at, FamilyParameter p) { var refs = new ReferenceArray(); refs.Append(a.GetReference()); refs.Append(b.GetReference()); fd.FamilyCreate.NewLinearDimension(view, at, refs).FamilyLabel = p; }
                    Dim(x0, x1, Line.CreateBound(new XYZ(0, -e, 0), new XYZ(l, -e, 0)), pl); Dim(y0, y1, Line.CreateBound(new XYZ(-e, 0, 0), new XYZ(-e, w, 0)), pw);
                    foreach (var (a, b, c) in new[] { (900.0, 60.0, 35.0), (50.0, 700.0, 500.0), (400.0, 300.0, 200.0) })
                    {
                        fm.Set(pl, U.Ft(a)); fm.Set(pw, U.Ft(b)); fm.Set(ph, U.Ft(c)); fd.Regenerate();
                        var q = Ook.Steel.Core.Geometry.Native.Keep(form.get_Geometry(new Options())).OfType<Solid>().SelectMany(s => s.Edges.Cast<Edge>().SelectMany(x => x.Tessellate())).ToList(); if (q.Count == 0) throw new OokException("the void has no geometry");
                        bool Is(double min, double max, double want) => Math.Abs(U.Mm(min)) < 0.1 && Math.Abs(U.Mm(max) - want) < 0.1;
                        if (!Is(q.Min(v => v.X), q.Max(v => v.X), a) || !Is(q.Min(v => v.Y), q.Max(v => v.Y), b) || !Is(q.Min(v => v.Z), q.Max(v => v.Z), c)) throw new OokException($"the void does not follow its sizes ({a} x {b} x {c})");
                    }
                    if (t.Commit() != TransactionStatus.Committed) throw new OokException("the void was not made");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(SizedPath));
                fd.SaveAs(part, new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1 }); fd.Close(false); fd = null;
                File.Move(part, SizedPath); Log.Write("Cutter family saved to " + SizedPath);
                return true;
            }
            catch (Exception ex)
            {
                _sizedFailed = true; Log.Write("Cutter family with free sizes, fixed sizes are used: " + ex);
                try { fd?.Close(false); } catch { }
                return false;
            }
        }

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
                    v.SetVisibility(new FamilyElementVisibility(FamilyElementVisibilityType.Model) { IsShownInCoarse = true, IsShownInMedium = false, IsShownInFine = false });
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
