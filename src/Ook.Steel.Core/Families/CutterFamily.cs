using System;
using System.Linq;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Families
{
    /// <summary>"OOK_Cutter": a face based family that holds only a box void (cut with voids when loaded). It cuts a member by a plane:
    /// a column top or a beam end to a slope, where coping and solid cuts do not work. Nothing of it is visible in the model.
    /// Local axes: the void starts at the origin along X, is centred on Y and goes up from the host plane along Z.
    /// Embedded in the plugin (Resources/Cutter.rfa).</summary>
    public static class CutterFamily
    {
        public const string Name = "OOK_Cutter";
        /// <summary>Size of the void along X and Z, and along Y (mm).</summary>
        public const double Length = 3000, Width = 2000;

        public static bool Is(Element e) => (e as FamilyInstance)?.Symbol?.FamilyName == Name;

        /// <summary>Loads the family (building it first if needed). OUTSIDE a transaction. A failure is only logged: the cut then falls
        /// back to a square one with a note.</summary>
        public static void Ensure(Document doc)
        {
            if (FamilyService.Find(doc, new[] { Name }) != null) return;
            try
            {
                var path = FamilyService.ExtractResource("Cutter.rfa", Name + ".rfa");
                using (var t = new Transaction(doc, "Load cutter family")) { t.Start(); doc.LoadFamily(path, out _); t.Commit(); }
            }
            catch (Exception ex) { Log.Write("Cutter family: " + ex); }
        }

        public static FamilySymbol Type(Document doc)
        {
            var f = FamilyService.Find(doc, new[] { Name }) ?? throw new OokException("Cutter family is not loaded.");
            var s = FamilyService.Symbols(f).First();
            if (!s.IsActive) s.Activate();
            return s;
        }
    }
}
