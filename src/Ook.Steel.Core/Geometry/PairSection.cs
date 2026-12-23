using System;
using System.Collections.Generic;
using System.Linq;

namespace Ook.Steel.Core.Geometry
{
    /// <summary>A column made of two channels, read from the faces of its cross section (Pavel 2026-12-23): toe to toe = a closed box with webs
    /// and flanges of different thickness, back to back = an I-section with a double web. Plain numbers (mm), no Revit types, so that it can be
    /// checked without Revit. x: across the webs, y: along them.</summary>
    public class PairSection
    {
        /// <summary>A face along the member: outward normal, a point on it, area and length (mm).</summary>
        public struct F { public double Nx, Ny, X, Y, Area, Len; }

        public bool Box;
        /// <summary>The web normals run along the second direction of the input.</summary>
        public bool Swapped;
        public double X0, X1, Y0, Y1;      // outer sizes
        public double W1, W2;              // web faces: box: inner faces of the webs, back to back: outer faces of the double web
        public double Web;                 // thickness of one web
        public double TfTop, TfBot;        // flange thickness at the distance Mid from the section centre
        public double Taper, Mid;          // slope of the inner flange faces; thicker toward the webs
        public double R;                   // web: flat part starts at tf + R
        public double Gap;                 // back to back: clear distance between the webs
        /// <summary>Two parts seen: the back or toe faces lie inside the section.</summary>
        public bool Parts;
        /// <summary>The two channels stand apart and are not closed by their flanges (battens, lacing).</summary>
        public bool Open;

        const double Tol = 0.5;

        /// <summary>Null: not such a section, or one the ordinary reading takes (rolled tube, I-section with parallel flanges).</summary>
        public static PairSection Read(IList<F> faces)
        {
            var a = Try(faces, false); var b = Try(faces.Select(f => new F { Nx = f.Ny, Ny = f.Nx, X = f.Y, Y = f.X, Area = f.Area, Len = f.Len }).ToList(), true);
            if (a == null || b == null) return a ?? b;
            if (a.Box != b.Box) return a.Box ? b : a;
            // a box with parallel walls both ways: the toes show which walls are the flanges, otherwise the thinner ones are the webs
            return a.Parts != b.Parts ? (a.Parts ? a : b) : a.Web <= b.Web ? a : b;
        }

        /// <summary>Faces at one position: total area, and the height of the largest one.</summary>
        class Group { public double Pos, Area, Width; }
        static List<Group> At(IEnumerable<F> faces, Func<F, double> pos)
        {
            var res = new List<Group>();
            foreach (var f in faces.OrderBy(pos))
            {
                double p = pos(f), w = f.Len > 0 ? f.Area / f.Len : 0; var g = res.LastOrDefault();
                if (g == null || p - g.Pos > Tol) res.Add(new Group { Pos = p, Area = f.Area, Width = w });
                else { g.Area += f.Area; g.Width = Math.Max(g.Width, w); }
            }
            return res;
        }

        static PairSection Try(IList<F> faces, bool swapped)
        {
            const double par = 0.9995;
            var px = At(faces.Where(f => f.Nx > par), f => f.X); var mx = At(faces.Where(f => f.Nx < -par), f => f.X);
            var py = At(faces.Where(f => f.Ny > par), f => f.Y); var my = At(faces.Where(f => f.Ny < -par), f => f.Y);
            if (px.Count == 0 || mx.Count == 0 || py.Count == 0 || my.Count == 0) return null;
            var s = new PairSection { Swapped = swapped, X0 = mx[0].Pos, X1 = px.Last().Pos, Y0 = my[0].Pos, Y1 = py.Last().Pos };
            double B = s.X1 - s.X0, H = s.Y1 - s.Y0, xc = (s.X0 + s.X1) / 2, big = 0.4 * px.Concat(mx).Max(g => g.Width);
            if (B < 20 || H < 20) return null;
            var bigP = px.Where(g => g.Width >= big).ToList(); var bigM = mx.Where(g => g.Width >= big).ToList();
            if (bigP.Count == 0 || bigM.Count == 0) return null;
            Group outR = bigP.Last(), outL = bigM.First();
            if (outR.Pos > s.X1 - Tol && outL.Pos < s.X0 + Tol)
            {
                // webs outside: inner faces look at each other
                var inR = bigM.Where(g => g.Pos > xc).OrderBy(g => g.Pos).LastOrDefault(); var inL = bigP.Where(g => g.Pos < xc).OrderBy(g => g.Pos).FirstOrDefault();
                if (inR == null || inL == null) return null;
                s.Box = true; s.W1 = inL.Pos; s.W2 = inR.Pos; double tr = s.X1 - s.W2, tl = s.W1 - s.X0; s.Web = Math.Min(tr, tl);
                if (s.Web < Tol || tr > 0.3 * B || tl > 0.3 * B) return null;
                s.Mid = B / 4; s.Parts = px.Concat(mx).Any(g => g.Width < big && g.Pos > s.W1 + Tol && g.Pos < s.W2 - Tol);
                if (!s.Flanges(faces, xc)) return null;
                if (!s.Parts && s.Taper < 0.005 && Math.Abs(tr - tl) < Tol && Math.Abs(s.Web - s.TfTop) < Tol && Math.Abs(s.Web - s.TfBot) < Tol) return null; // rolled tube
                double len = outR.Area / outR.Width, cover = Math.Min(py.Last().Area, my[0].Area) / len;
                s.Open = B - cover > Math.Max(3, 0.05 * B) + (H - outR.Width);  // rounded corners shorten both faces alike
                s.R = Math.Max(0, (H - s.TfTop - s.TfBot - inR.Width) / 2);
            }
            else if (outR.Pos < s.X1 - Tol && outL.Pos > s.X0 + Tol && outR.Pos > outL.Pos + Tol)
            {
                s.W1 = outL.Pos; s.W2 = outR.Pos;
                var backL = bigP.Where(g => g.Pos > s.W1 + Tol && g.Pos < s.W2 - Tol).OrderBy(g => g.Pos).FirstOrDefault();
                var backR = bigM.Where(g => g.Pos > s.W1 + Tol && g.Pos < s.W2 - Tol).OrderBy(g => g.Pos).LastOrDefault();
                if (Math.Abs((s.W1 + s.W2) / 2 - xc) > 0.05 * B + Tol) return null;     // not symmetrical: no I
                s.Mid = ((s.W2 - s.W1) / 2 + B / 2) / 2;
                if (!s.Flanges(faces, xc)) return null;
                s.Parts = backL != null && backR != null && backR.Pos > backL.Pos - Tol;
                if (s.Parts) { s.Gap = Math.Max(0, backR.Pos - backL.Pos); s.Web = Math.Min(s.W2 - backR.Pos, backL.Pos - s.W1); }
                else { s.Web = s.W2 - s.W1; if (s.Taper < 0.005) return null; }          // rolled I-section: ordinary reading
                double len = outR.Area / outR.Width, cover = Math.Min(py.Last().Area, my[0].Area) / len;
                s.Open = cover < 0.85 * (B - s.Gap) || s.Gap > 0.3 * B;
                s.R = Math.Max(0, (H - s.TfTop - s.TfBot - outR.Width) / 2);
            }
            else return null;
            if (s.R > H / 4) s.R = 0;
            return s;
        }

        /// <summary>Flange thickness and taper from the inner flange faces (parallel or sloped to the webs).</summary>
        bool Flanges(IList<F> faces, double xc)
        {
            double H = Y1 - Y0; Taper = 0;
            double Side(int sg)
            {
                double best = 0, area = 0;
                foreach (var f in faces.Where(f => -sg * f.Ny > 0.97))
                {
                    double k = -f.Nx / f.Ny, y0 = (f.Nx * f.X + f.Ny * f.Y) / f.Ny;    // y = y0 + k·x
                    double T(double x) => sg > 0 ? Y1 - (y0 + k * x) : y0 + k * x - Y0;
                    // thicker toward the web: that tells the half this face belongs to
                    double slope = -sg * k; int half = (slope >= 0) == Box ? 1 : -1;
                    double t = T(xc + half * Mid);
                    if (t < Tol || t > 0.3 * H || f.Area <= area) continue;
                    best = t; area = f.Area; Taper = Math.Max(Taper, Math.Abs(k));
                }
                return best;
            }
            TfTop = Side(1); TfBot = Side(-1);
            return TfTop > 0 && TfBot > 0;
        }

        /// <summary>Flange thickness at the distance x (mm) from the section centre.</summary>
        public static double At(double tf, double taper, double mid, bool box, double x) => Math.Max(1, tf + (box ? 1 : -1) * taper * (Math.Abs(x) - mid));
    }
}
