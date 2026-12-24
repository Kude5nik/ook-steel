using System;
using System.Collections.Generic;
using Autodesk.Revit.DB;
using Ook.Steel.Core;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.BeamColumn
{
    /// <summary>Rigid joints of a tube (S1–S3, C1–C3 and their kinds for several beams) at the column top (Pavel 2026-12-24): the tube does not stick out
    /// above the upper diaphragm. That diaphragm is a full plate on the end of the tube, welded from below only, as in T6.</summary>
    static class TubeTop
    {
        /// <summary>The tick; joints built before it existed do not have it and stay as they are.</summary>
        public const string Key = "capD";

        /// <summary>The column ends at the beam top and nothing stands on it.</summary>
        static bool Suits(Document doc, BeamColumnCtx c) => Capped.AtColumnTop(doc, CapCtx.Of(c));

        public static void Default(Document doc, BeamColumnCtx c, ParamSet p) => p.Set(Key, c.Near?.Capped != true && Suits(doc, c));

        /// <summary>Puts the tick before the first field of the group; a column that goes on above the beam has no such choice.</summary>
        public static void Field(Document doc, BeamColumnCtx c, List<FieldDef> L, string group)
        {
            if (Suits(doc, c)) L.Insert(Math.Max(0, L.FindIndex(f => f.Group == group)), new FieldDef(group, Key, "Upper diaphragm on the end of the tube (the column ends under it)", FieldKind.Bool));
        }

        /// <summary>Lower face of the upper diaphragm (y: from the beam line) from the zero point on the column axis, mm.</summary>
        static double Height(BeamColumnCtx c, double y) => U.Mm((c.Pc - c.ColAxisPt).DotProduct(c.Up)) + y;

        public static void Evaluate(List<Check> L, BeamColumnCtx c, ParamSet p, double y)
        {
            if (!p.B(Key)) return;
            if (ColumnTop.Fixed(c.Column) is string why) L.Add(new Check(Severity.Error, why));
            if (c.Near?.Capped == true) L.Add(new Check(Severity.Error, "Another connection already has a cap plate on this column."));
            CapParts.ColumnLength(L, c, Height(c, y) - CapCtx.Of(c).Top);
            L.Add(new Check(Severity.Info, "The upper diaphragm closes the column top: a full plate on the end of the tube, welded from below"));
        }

        /// <summary>Sets the column end, before the parts of the joint are built.</summary>
        public static void Fit(Document doc, BeamColumnCtx c, ParamSet p, double y, ConnectionRecord rec)
        {
            if (!p.B(Key)) return;
            double z = Height(c, y); ColumnTop.Fit(doc, c, z, z, new (XYZ, XYZ, XYZ, bool)[0], rec);
        }

        public static void Restore(Document doc, ConnectionRecord rec) { if (!ColumnTop.Lengthened(rec)) ColumnTop.Restore(doc, rec); }
    }
}
