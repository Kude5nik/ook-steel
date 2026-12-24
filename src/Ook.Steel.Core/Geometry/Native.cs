using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace Ook.Steel.Core.Geometry
{
    /// <summary>Keeps the geometry that was read from Revit or made by the plugin until Revit does nothing else. .NET frees unused geometry on a thread of
    /// its own at any moment; when Revit changed its own geometry at the same time, it closed with "GeomTable.cpp" in the journal (23 and 24 December
    /// 2026, seen in the crash dumps). Here it is freed on request only, while Revit's thread waits.</summary>
    public static class Native
    {
        /// <summary>So many objects are kept in a long work before those no longer used are freed between two connections.</summary>
        const int Most = 5000;
        static List<object> _kept = new List<object>();

        /// <summary>Only on Revit's own thread, as everything that reads geometry.</summary>
        public static T Keep<T>(T o) where T : class { if (o != null) _kept.Add(o); return o; }

        /// <summary>Between two connections of a long work: frees when much has gathered.</summary>
        public static void Rest() { if (_kept.Count >= Most) Release(); }

        /// <summary>Frees what nobody uses any more; what is still in use stays kept. At the end of a command.</summary>
        public static void Release()
        {
            if (_kept.Count == 0) return;
            try
            {
                var weak = Let();
                GC.Collect(); GC.WaitForPendingFinalizers();
                foreach (var w in weak) if (w.Target is object o) _kept.Add(o);
            }
            catch (Exception ex) { Log.Write("Geometry not released: " + ex.Message); }
        }

        // of its own, so that no hidden local still holds an object during the collection
        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference[] Let() { var w = _kept.Select(o => new WeakReference(o)).ToArray(); _kept = new List<object>(); return w; }
    }
}
