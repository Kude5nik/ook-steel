using System;
using System.Collections.Generic;
using System.Linq;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Families;
using Ook.Steel.Core.Geometry;
using Ook.Steel.Core.Storage;
using Ook.Steel.Core.UI;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Column web panel reinforcement for rigid joints to an I-column flange (option shared by all rigid subtypes):
    /// a supplementary web plate (EN 1993-1-8 6.2.6.1(6)–(8)) on one side of the column web, or diagonal stiffeners
    /// (both sides of the web) across the panel between the beam flange levels.
    /// Parameters: webRf = None / Web plate / Diagonal stiffeners, trf = plate thickness.</summary>
    internal static class ColumnWeb
    {
        public const string None = "None", Plate = "Web plate", Diagonal = "Diagonal stiffeners";
        public static List<string> Options => new List<string> { None, Plate, Diagonal };

        /// <summary>Panel between the beam flange centre lines (heights relative to the beam line, plumb view) and the
        /// clear depth between the column flanges along col.D (mm from the column origin).</summary>
        static (double y0, double y1, double dLo, double dHi) Panel(BeamColumnCtx c)
        {
            var col = c.Col;
            return (c.yBot + c.tfBot / 2, c.yTop - c.tfTop / 2, U.Mm(col.DMin + col.TfMin), U.Mm(col.DMax - col.TfMax));
        }

        public static void Evaluate(List<Check> L, BeamColumnCtx c, ParamSet p, bool stiff)
        {
            string kind = p.S("webRf") ?? None; if (kind == None) return;
            double t = p.D("trf"), tw = U.Mm(c.Col.Tw);
            if (c.Round || !c.ToFlange) { L.Add(new Check(Severity.Error, "Column web reinforcement: only for beams to an I-column flange")); return; }
            var (y0, y1, dLo, dHi) = Panel(c);
            if (kind == Plate)
            {
                L.Add(Check.Rule(t >= tw - 1e-6, Severity.Warning, $"Supplementary web plate t = {U.F(t)} ≥ column web tw = {U.F(tw)} (EN 1993-1-8 6.2.6.1(8))"));
                L.Add(Check.Rule(dHi - dLo - 2 * c.ColR >= 60, Severity.Error, $"Room for a web plate between the column root radii: {U.F(dHi - dLo - 2 * c.ColR)} ≥ 60"));
                if (!stiff) L.Add(new Check(Severity.Info, "Web plate without stiffeners: it is extended 2·tf beyond the beam flanges"));
                L.Add(new Check(Severity.Info, "Web plate welded all round; it adds shear area of one web only (EN 1993-1-8 6.2.6.1(6))"));
            }
            else
            {
                L.Add(Check.Rule(stiff, Severity.Error, "Diagonal stiffeners need the horizontal stiffeners opposite the beam flanges"));
                double w = Math.Min(U.Mm(c.Col.WMax - c.Col.Web2), U.Mm(c.Col.Web1 - c.Col.WMin));
                L.Add(Check.Rule(t <= 2 * c.ColFaceTf + 1e-6, Severity.Info, $"Diagonal stiffener t = {U.F(t)}, outstand {U.F(w - c.ColR)}"));
                L.Add(new Check(Severity.Info, "Diagonal stiffeners: in the compression diagonal of the panel; direction depends on the moment sign (check by calculation)"));
            }
        }

        public static void Build(Document doc, BeamColumnCtx c, ParamSet p, bool welds, int kf, bool site, ConnectionRecord rec, List<string> notes)
        {
            string kind = p.S("webRf") ?? None; if (kind == None || c.Round || !c.ToFlange) return;
            var col = c.Col; var Up = c.Up;
            double t = p.D("trf"), r = c.ColR, tst = p.D("tst");
            bool stiff = p.B("stiff");
            var (y0, y1, dLo, dHi) = Panel(c);
            XYZ At(double d, double y, XYZ wOff) => col.Origin + col.D * U.Ft(d) + wOff + Up * (c.Pc + c.V * U.Ft(y) - col.Origin).DotProduct(Up);
            void W(Element host, XYZ start, XYZ dir, XYZ n, XYZ side, double len)
            {
                if (!welds || len < 10) return;
                try { rec.Parts.Add(Place.Weld(doc, host, start, dir, n, side, len, kf, site).Id); }
                catch (Exception ex) { Log.Write("Web reinforcement weld: " + ex.Message); notes.Add(ex.Message); }
            }

            if (kind == Plate)
            {
                // on the column web face on the beam side of the web axis (+W side if the beam is centred)
                int side = 1;
                var Wd = col.W * side; double web = U.Mm(col.Web2);
                double ya = stiff ? y0 + tst / 2 : y0 - 2 * Math.Max(c.tfTop, c.tfBot), yb = stiff ? y1 - tst / 2 : y1 + 2 * Math.Max(c.tfTop, c.tfBot);
                double da = dLo + r, len = dHi - dLo - 2 * r, h = yb - ya;
                var o = At(da, ya, Wd * U.Ft(web));
                var f = new LocalFrame { O = o, U = col.D, V = Up, N = Wd };
                FamilyInstance pl;
                try { pl = Place.Plate(doc, c.Column, f, len, h, t, f.P(len / 2, h / 2, 0)).As(PartRole.Rib); }
                catch (Exception ex) { Log.Write("Web plate: " + ex); notes.Add("web plate: " + ex.Message); return; }
                rec.Parts.Add(pl.Id);
                var top = o + Wd * U.Ft(t);
                // along the column flanges (at the root radius) and top/bottom
                W(pl, top, Up, Wd, -col.D, h);
                W(pl, top + col.D * U.Ft(len), Up, Wd, col.D, h);
                W(pl, top, col.D, Wd, -Up, len);
                W(pl, top + Up * U.Ft(h), col.D, Wd, Up, len);
                return;
            }

            // diagonal stiffeners, both sides of the web, between the horizontal stiffeners (no host face: sketch plane)
            if (!stiff) return;
            foreach (var side in new[] { 1, -1 })
            {
                var Wd = col.W * side;
                double web = side > 0 ? U.Mm(col.Web2) : -U.Mm(col.Web1), tip = side > 0 ? U.Mm(col.WMax) : -U.Mm(col.WMin);
                double w = tip - web - r;            // outstand clear of the root radius at the web
                double ya = y0 + tst / 2, yb = y1 - tst / 2, da = dLo + r, db = dHi - r;
                var pa = At(da, ya, Wd * U.Ft(web + r)); var pb = At(db, yb, Wd * U.Ft(web + r));
                var axis = (pb - pa).Normalize(); double L = U.Mm(pa.DistanceTo(pb));
                var nrm = axis.CrossProduct(Wd).Normalize();
                // shorten the ends so the square-cut corners stay clear of the horizontal stiffeners and flanges
                double sin = Math.Abs(axis.DotProduct(Up)), cos = Math.Abs(axis.DotProduct(col.D));
                double cut = t / 2 * Math.Max(cos / Math.Max(sin, 0.2), sin / Math.Max(cos, 0.2));
                var o = pa + axis * U.Ft(cut) - nrm * U.Ft(t / 2);
                double len = L - 2 * cut;
                var f = new LocalFrame { O = o, U = axis, V = Wd, N = nrm };
                FamilyInstance pl;
                try { pl = Place.Plate(doc, null, f, len, w, t, f.P(len / 2, w / 2, 0)).As(PartRole.Rib); }
                catch (Exception ex) { Log.Write("Diagonal stiffener: " + ex); notes.Add("diagonal stiffener: " + ex.Message); continue; }
                rec.Parts.Add(pl.Id);
                // to the web, both faces of the stiffener
                W(pl, o, axis, -nrm, Wd, len);
                W(pl, o + nrm * U.Ft(t), axis, nrm, Wd, len);
            }
        }
    }
}
