using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Copings (Revit, Tools > Coping) of the COLUMN by the beams of a connection (Pavel 2026-12-25): the notch would leave plates and welds without
    /// steel behind them. Taken away before the build, given back with the beam. Copings by other beams at the column stay until these get a connection.</summary>
    internal static class ColumnCopes
    {
        const string Key = "colcopes";   // not "col.": ColumnTop clears those
        static List<long> Read(ConnectionRecord rec) => rec.State.S(Key).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(w => long.TryParse(w, out var v) ? v : 0).Where(v => v != 0).ToList();
        static void Write(ConnectionRecord rec, IEnumerable<long> ids) => rec.State[Key] = string.Join(",", ids.Distinct());

        /// <summary>True: the column changed, the joint has to be analysed again.</summary>
        public static bool Take(Document doc, Element column, IEnumerable<ElementId> beams, ConnectionRecord rec)
        {
            if (!(column is FamilyInstance col)) return false;
            var by = new HashSet<ElementId>(beams); var taken = new List<long>();
            foreach (var id in col.GetCopingIds().Where(by.Contains).ToList())
                try { col.RemoveCoping((FamilyInstance)doc.GetElement(id)); taken.Add(Ids.Value(id)); } catch (Exception ex) { Log.Write("Coping of the column not removed: " + ex.Message); }
            if (taken.Count == 0) return false;
            Write(rec, Read(rec).Concat(taken)); doc.Regenerate(); Log.Write($"Column {Ids.Value(col.Id)}: coping by {string.Join(",", taken)} taken away");
            return true;
        }

        /// <summary>The connection goes. A beam that still has another connection to this column leaves its coping in the care of that one.</summary>
        public static void Give(Document doc, ConnectionRecord rec)
        {
            var ids = Read(rec); if (ids.Count == 0) return;
            rec.State.Remove(Key); if (rec.Members.Count < 1 || !(doc.GetElement(rec.Members[0]) is FamilyInstance col)) return;
            foreach (var v in ids)
                try
                {
                    var id = Ids.Make(v); if (!(doc.GetElement(id) is FamilyInstance beam) || !rec.Members.Contains(id) || col.GetCopingIds().Contains(id)) continue;   // a copied connection names the members of the first one
                    if (ConnectionStore.All(doc).FirstOrDefault(r => r.Id != rec.Id && r.Members.Count > 1 && r.Members[0] == col.Id && r.Members.Contains(id)) is ConnectionRecord next) { Write(next, Read(next).Concat(new[] { v })); ConnectionStore.UpdateState(doc, next); continue; }
                    col.AddCoping(beam); Log.Write($"Column {Ids.Value(col.Id)}: coping by {v} given back");
                }
                catch (Exception ex) { Log.Write("Coping of the column not given back: " + ex.Message); }
            doc.Regenerate();
        }
    }
}
