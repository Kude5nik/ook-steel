using System;
using System.Collections.Generic;
using System.Linq;
using Ook.Steel.Core;

namespace Ook.Steel.Colors
{
    /// <summary>RGB colour packed as 0xRRGGBB.</summary>
    public struct Rgb : IEquatable<Rgb>
    {
        public readonly byte R, G, B;
        public Rgb(int r, int g, int b) { R = (byte)Math.Max(0, Math.Min(255, r)); G = (byte)Math.Max(0, Math.Min(255, g)); B = (byte)Math.Max(0, Math.Min(255, b)); }
        public int Packed => (R << 16) | (G << 8) | B;
        public static Rgb FromPacked(int v) => new Rgb((v >> 16) & 255, (v >> 8) & 255, v & 255);
        public bool Equals(Rgb o) => Packed == o.Packed;
        public override bool Equals(object o) => o is Rgb r && Equals(r);
        public override int GetHashCode() => Packed;
        public override string ToString() => $"{R},{G},{B}";

        /// <summary>h in degrees, s and l in 0..1.</summary>
        public static Rgb FromHsl(double h, double s, double l)
        {
            h = ((h % 360) + 360) % 360 / 360.0;
            double q = l < 0.5 ? l * (1 + s) : l + s - l * s, p = 2 * l - q;
            double C(double t) { t = (t + 1) % 1; return t < 1 / 6.0 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2 / 3.0 ? p + (q - p) * (2 / 3.0 - t) * 6 : p; }
            return new Rgb((int)Math.Round(C(h + 1 / 3.0) * 255), (int)Math.Round(C(h) * 255), (int)Math.Round(C(h - 1 / 3.0) * 255));
        }
    }

    /// <summary>
    /// Muted palettes. Colours are handed out in order to new types and never reassigned, so a colour already
    /// in the model stays. The sequence is endless: after the curated part it keeps generating new muted shades.
    /// </summary>
    public static class Palette
    {
        public static readonly Rgb Weld = new Rgb(176, 74, 66);
        public static readonly Rgb Bolt = new Rgb(72, 76, 82);

        static readonly Rgb[] ProfileBase =
        {
            new Rgb(162,181,164), new Rgb(146,166,184), new Rgb(196,182,150), new Rgb(190,160,158),
            new Rgb(166,160,184), new Rgb(160,164,126), new Rgb(130,166,162), new Rgb(190,156,128),
            new Rgb(128,140,154), new Rgb(140,158,128), new Rgb(170,146,166), new Rgb(210,196,160),
            new Rgb(120,148,170), new Rgb(180,196,160), new Rgb(168,154,142), new Rgb(184,198,190),
        };
        static readonly Rgb[] PlateBase =
        {
            new Rgb(232,226,214), new Rgb(226,214,196), new Rgb(218,204,184), new Rgb(222,206,206), new Rgb(206,196,178),
            new Rgb(210,200,214), new Rgb(196,206,214), new Rgb(204,186,170), new Rgb(198,190,200), new Rgb(192,198,182),
            new Rgb(186,174,160), new Rgb(180,186,196), new Rgb(200,180,180), new Rgb(176,168,152), new Rgb(170,176,170),
        };

        // ---------- colours by part role (Pavel 2026-12-22, measured from his drawings) ----------
        public static readonly Rgb Red = new Rgb(239, 127, 117), Green = new Rgb(166, 193, 176), Dark = new Rgb(81, 83, 82),
            Extension = new Rgb(104, 104, 104), RoleBolt = new Rgb(48, 50, 54), RoleWeld = new Rgb(74, 120, 168);

        /// <summary>First bolt colour of the role mode (v99), too light (Pavel 2026-12-23): such models are offered the new one.</summary>
        public static readonly Rgb OldRoleBolt = new Rgb(140, 140, 140);

        public static Rgb Role(string role) =>
            role == PartRole.Rib ? Dark : role == PartRole.End || role == PartRole.Cap ? Green : role == PartRole.Haunch ? Extension : Red;

        /// <summary>Shades of grey close to the first one; different sections of one kind get neighbouring shades.</summary>
        static Rgb Grey(int first, int[] steps, int i)
        {
            int v = first + steps[i % steps.Length], round = i / steps.Length;
            return round == 0 ? new Rgb(v, v, v) : new Rgb(v - 2 * round, v, v + 2 * round);
        }
        public static Rgb Column(int i) => Grey(180, new[] { 0, 16, -14, 28, 8, -7, 22, 38 }, i);
        public static Rgb Beam(int i) => Grey(126, new[] { 0, -16, 14, -8, 7, 21, -22 }, i);

        /// <summary>i-th profile colour: 16 curated, then 32 more in two lightness rounds, then endless golden-angle shades.</summary>
        public static Rgb Profile(int i)
        {
            if (i < ProfileBase.Length) return ProfileBase[i];
            i -= ProfileBase.Length;
            if (i < 32)
            {
                int round = i / 16, k = (i % 16) * 7 % 16;            // stride 7 keeps neighbours apart
                double h = 15 + k * 22.5 + round * 11.25;
                return round == 0 ? Rgb.FromHsl(h, 0.20, 0.56) : Rgb.FromHsl(h, 0.22, 0.74);
            }
            i -= 32;
            double[] L = { 0.62, 0.70, 0.52, 0.78, 0.66, 0.58 };
            double[] S = { 0.18, 0.24, 0.15, 0.26, 0.21 };
            return Rgb.FromHsl(30 + i * 137.508, S[i % S.Length], L[(i / 7) % L.Length]);
        }

        public static Rgb Plate(int i)
        {
            if (i < PlateBase.Length) return PlateBase[i];
            i -= PlateBase.Length;
            double[] L = { 0.78, 0.72, 0.84, 0.68 };
            return Rgb.FromHsl(40 + i * 137.508, 0.16 + 0.06 * (i % 3) / 2.0, L[(i / 5) % L.Length]);
        }

        /// <summary>First colour of the sequence that is not already used (keeps existing assignments untouched).</summary>
        public static Rgb NextFree(Func<int, Rgb> seq, ISet<int> used)
        {
            for (int i = 0; i < 100000; i++) { var c = seq(i); if (!used.Contains(c.Packed)) return c; }
            return seq(0);
        }
    }
}
