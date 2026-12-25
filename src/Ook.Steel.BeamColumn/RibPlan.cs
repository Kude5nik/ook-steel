using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Column stiffeners beside other connections (Pavel 2026-12-25: one stiffener met a neighbour and the plugin took all of them away). Every
    /// stiffener is looked at alone, at its beam flange and on its side of the column web: it stays where it is, else a flange plate of the neighbour does its work,
    /// else it moves away from the beam flange by up to 50 mm, else only this one is left out, and the window says so.
    /// Kept in the values of the connection as text: "1/1=45;-1/1=x" (top/bottom flange, side of the column web = mm up, x: left out, r: replaced).</summary>
    static class RibPlan
    {
        public const string Key = "ribAt", Key2 = "ribAt2";
        /// <summary>Largest distance from the beam flange (AISC Design Guide 13 after the tests of Graham 1959: 2 in.; EN 1993-1-8 wants the stiffener in line).</summary>
        public const double Most = 50;

        static string Entry(ParamSet p, int level, int side) =>
            (p?.S(Key) ?? "").Split(';').Select(x => x.Split('=')).Where(x => x.Length == 2 && x[0] == level + "/" + side).Select(x => x[1]).FirstOrDefault();

        /// <summary>How far this stiffener stands above its place, mm; null: it is not built.</summary>
        public static double? Shift(ParamSet p, int level, int side)
        {
            var e = Entry(p, level, side); if (e == null) return 0;
            return U.TryParse(e, out var v) ? v : (double?)null;
        }

        /// <summary>The stiffeners as they are built: each on its own side when the two sides differ.</summary>
        public static List<ColumnPlate> Of(List<ColumnPlate> plates, ParamSet p)
        {
            if (string.IsNullOrEmpty(p.S(Key))) return plates;
            var l = new List<ColumnPlate>();
            foreach (var r in plates)
            {
                if (r.Level == 0) { l.Add(r); continue; }
                foreach (int side in r.Side == 0 ? new[] { 1, -1 } : new[] { r.Side })
                    if (Shift(p, r.Level, side) is double v) { var q = r.Copy(); q.Side = side; q.Z += v; l.Add(q); }
            }
            return l;
        }

        /// <summary>Places for the stiffeners "own" among the neighbours. top, bottom: the column ends, mm along the column. Null: all stay where they are.</summary>
        public static string Make(List<ColumnPlate> own, Near near, double bottom, double top)
        {
            var res = new List<string>();
            foreach (var r in own.Where(r => r.Level != 0 && !r.OfBeam))
                foreach (int side in r.Side == 0 ? new[] { 1, -1 } : new[] { r.Side })
                {
                    bool Hit(double v, double free) => near.Beams.Any(b => b.side == side && r.Hi + v + r.Up(100) + free > b.lo + 0.5 && r.Lo + v - r.Down(100) - free < b.hi - 0.5);
                    if (!Hit(0, 0)) continue;
                    if (near.Plates.Any(q => q.OfBeam && q.Side == side && q.T >= 0.6 * r.T && Math.Abs(q.Z - r.Z) <= Most)) { res.Add($"{r.Level}/{side}=r"); continue; }
                    string place = "x";
                    if (!r.Leans)
                        for (int v = 5; v <= Most && place == "x"; v += 5)
                            foreach (int s in new[] { v, -v })
                            {
                                double lo = r.Lo + s - r.Leg - 2, hi = r.Hi + s + r.Leg + 2;
                                if (Hit(s, r.Leg + 2) || hi > top || lo < bottom) continue;
                                // clear of the other stiffeners on this side, with room to weld
                                if (own.Concat(near.Plates).Any(q => q != r && (q.Side == 0 || q.Side == side) && lo < q.Hi + q.Leg + 20 && hi > q.Lo - q.Leg - 20)) continue;
                                place = s.ToString(CultureInfo.InvariantCulture); break;
                            }
                    res.Add($"{r.Level}/{side}={place}");
                }
            return res.Count == 0 ? null : string.Join(";", res);
        }

        /// <summary>Every stiffener left out / every one left out has a flange plate in its place.</summary>
        public static (bool all, bool replaced) None(List<ColumnPlate> own, string plan)
        {
            if (plan == null) return (false, false);
            int n = own.Where(r => r.Level != 0 && !r.OfBeam).Sum(r => r.Side == 0 ? 2 : 1); var v = plan.Split(';').Select(x => x.Split('=')[1]).ToList();
            return (v.Count(x => x == "x" || x == "r") >= n, v.All(x => x == "r"));
        }
        public static bool Lost(string plan) => plan != null && plan.Split(';').Any(x => x.EndsWith("=x", StringComparison.Ordinal));
        public static bool Moved(string plan) => plan != null && plan.Split(';').Any(x => U.TryParse(x.Split('=')[1], out _));

        /// <summary>What the window says about it. rows: bolts through the column flange, mm from the beam line (their heads clear a moved stiffener); nut: half a head.</summary>
        public static void Evaluate(List<Check> L, BeamColumnCtx c, ParamSet p, List<ColumnPlate> own, IEnumerable<double> rows = null, double nut = 0)
        {
            if (!p.B("stiff") || string.IsNullOrEmpty(p.S(Key))) return;
            foreach (int level in new[] { 1, -1 })
            {
                string at = level > 0 ? "top" : "bottom"; var e = new[] { 1, -1 }.Select(s => (side: s, e: Entry(p, level, s))).Where(x => x.e != null).ToList();
                if (e.Any(x => x.e == "x")) L.Add(new Check(Severity.Warning, $"Column stiffener at the {at} flange left out {(e.Count(x => x.e == "x") == 2 ? "on both sides" : "on one side")} of the column web, it would meet the neighbouring beam: check the column web and flange by calculation, or take P1w for that beam"));
                if (e.Any(x => x.e == "r")) L.Add(new Check(Severity.Info, $"A flange plate of the neighbouring beam works as the column stiffener at the {at} flange"));
                foreach (var v in e.Where(x => U.TryParse(x.e, out _)).Select(x => { U.TryParse(x.e, out var d); return d; }).Distinct())
                    L.Add(new Check(Severity.Warning, $"Column stiffener at the {at} flange moved {(v > 0 ? "up" : "down")} by {U.F(Math.Abs(v))} mm, clear of the neighbouring beam: check the eccentricity by calculation (at most {U.F(Most)} mm)"));
            }
            var ys = rows?.Where(y => !double.IsNaN(y)).ToList(); if (ys == null || ys.Count == 0 || !Moved(p.S(Key))) return;
            double z = Between.Z(c, c.Pc);
            double free = own.Where(r => r.Level != 0).Select(r => ys.Min(y => Math.Abs(z + y - r.Z)) - r.T / 2 - r.Leg - nut).DefaultIfEmpty(99).Min();
            L.Add(Check.Rule(free >= 2 - 1e-6, Severity.Warning, $"Bolt heads clear the moved column stiffener and its welds: {U.F(Math.Round(free, 1))} ≥ 2"));
        }
    }
}
