using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.Families
{
    /// <summary>English names of the parameters, types and materials inside the embedded families (Pavel 2026-12-23: no Russian or Ukrainian
    /// names for users of other languages). The names must differ from Revit's own parameters of the category ("Length", "Width", "Material").
    /// Shared parameters keep their GUID: in a project that already has the GUID under the old name Revit goes on showing the old name, so
    /// schedules made with it still work. Therefore, and for nodes of older builds, a parameter is always looked up with Get: new name, then old.</summary>
    public static class ParamNames
    {
        public const string PlateLength = "Part Length", PlateWidth = "Part Width", Standard = "Standard", ProfileName = "Profile Name", Profile = "Profile",
            Description = "Profile Description", MassPerMetre = "Mass per Metre", Grip = "Grip", BoltLength = "Bolt Length", BoltMass = "Bolt Mass",
            NutMass = "Nut Mass", WasherMass = "Washer Mass", LockNut = "Lock Nut", WasherHead = "Washer under Head", WasherNut = "Washer under Nut", ShowNut = "Show Nut", HoleDiameter = "Hole Diameter",
            ShankLength = "Shank Length", BoltGrade = "Bolt Grade", AssemblyMark = "Assembly Mark", StrengthClass = "Strength Class";

        /// <summary>Old name → English name.</summary>
        static readonly Dictionary<string, string> Map = new Dictionary<string, string>
        {
            // plates and angles
            ["Рзм.Длина"] = PlateLength, ["Рзм.Ширина"] = PlateWidth, ["Рзм.Толщина"] = "Plate Thickness",
            ["Мрк.Обозначение"] = Standard, ["Мрк.Наименование"] = ProfileName, ["КМ. Профиль"] = Profile, ["КМ._Профиль"] = Profile, ["КМ.ЗначокПрофиля"] = "Profile Symbol",
            ["КМ.ТипЭлемента"] = "Element Kind", ["КМ.ЭскизСечения"] = "Section Sketch", ["Орг.НаименованиеПрофиля"] = Description,
            ["Орг.СпособПодсчетаМассы"] = "Mass Method", ["О_МассаПогМетра"] = MassPerMetre,
            ["Мрк.МаркаКонструкции"] = "Assembly Mark", ["КМ.ГруппаКонструкций"] = "Member Group", ["Рзм.ДлинаБалкиИстинная"] = "True Length", ["Рзм.ПогМетрыВкл"] = "Count by Metres",
            ["О_Материал"] = "Part Material", ["Маса од., кг"] = "Unit Mass", ["Рзм.Диаметр"] = "Bolt Diameter", ["Тип 1"] = "Type 1",
            // break line
            ["Глубина"] = "Mask Depth", ["Количество разрывов"] = "Breaks", ["Количество разрывов расчетное"] = "Breaks Drawn", ["Несколько разрывов"] = "Several Breaks", ["Один разрыв"] = "One Break",
            ["Середина"] = "Middle", ["Смещение массива"] = "Array Offset", ["Шаг"] = "Break Step",
            // bolts
            ["ТолщинаКрепления"] = Grip, ["ДлинаБолта"] = BoltLength, ["МассаБолта"] = BoltMass, ["МассаГайки"] = NutMass, ["МассаШайбы"] = WasherMass,
            ["КонтрГайка"] = LockNut, ["ШайбаПодБолт"] = WasherHead, ["ШайбаПодГайкой"] = WasherNut, ["ДиаметрОтверстия"] = HoleDiameter,
            ["Болт"] = "Bolt Standard", ["Гайка"] = "Nut Standard", ["Шайба"] = "Washer Standard",
            ["Найменування болта"] = "Bolt Designation", ["Найменування гайки"] = "Nut Designation", ["Найменування шайби"] = "Washer Designation",
            ["Материал"] = "Bolt Material", ["ОбъемБолта"] = "Bolt Volume", ["Плотность"] = "Bolt Density", ["ЗазорГайки"] = "Nut Clearance",
            ["ДлинаНаГайки"] = "Length over Nut", ["ДлинаПодГайки"] = "Length under Nut", ["ВерхГайки"] = "Nut Top", ["ВерхШайбы"] = "Washer Top",
            ["ГраньГоловкиБолта"] = "Bolt Head Face", ["КМ.Масса"] = "Mass", ["Мтрл.КлассПрочности"] = "Strength Class", ["Мтрл.Материал"] = "Material Name",
            // profile inside the angles
            ["Высота по полке"] = "Leg Height", ["Ширина по полке"] = "Leg Width", ["Высота по оси"] = "Axis Height", ["Ширина по оси"] = "Axis Width",
            ["Сдвиг высота"] = "Height Offset", ["Сдвиг ширина"] = "Width Offset",
            // reference planes and materials
            ["Центр (Влево/Вправо)"] = "Center (Left/Right)", ["Центр (Вперед/Назад)"] = "Center (Front/Back)", ["По центру (Влево/Вправо)"] = "Center (Left/Right)", ["По центру (Вперед/Назад)"] = "Center (Front/Back)",
            ["Опорный уровень"] = "Ref. Level", ["Слева"] = "Left", ["Справа"] = "Right", ["Спереди"] = "Front", ["Сзади"] = "Back", ["Верх"] = "Top", ["Низ"] = "Bottom",
            ["Элемент слева"] = "Member Left", ["Элемент справа"] = "Member Right", ["Плоскость профиля"] = "Profile Plane",
            ["01_Метал: Сталь 235"] = "Steel S235", ["Сталь 235"] = "Steel S235", ["Металл - Сталь - 345 МПa"] = "Steel, 345 MPa", ["Металл - Сталь - 345 МПа"] = "Steel, 345 MPa", ["Металл"] = "Metal", ["Сталь"] = "Steel", ["По умолчанию"] = "Default",
        };

        static readonly Regex Cut = new Regex("^Вырез ([ABCDАВС])([12]?)$"), Depth = new Regex("^Аналитика ([ABCDАВС]) глуб\\.(плюс|минус)$"), Part = new Regex("^(Болт|Гайка|Шайба) [МM]?(\\d+)$");

        public static bool HasCyrillic(string s) => s != null && s.Any(c => c >= 'Ѐ' && c <= 'ӿ');

        /// <summary>English name for a name found in a family; the name itself when it has no Cyrillic letters, null when it is not known.</summary>
        public static string English(string old)
        {
            if (!HasCyrillic(old)) return old;
            if (Map.TryGetValue(old, out var en)) return en;
            var m = Cut.Match(old); if (m.Success) return "Corner Cut " + Latin(m.Groups[1].Value) + m.Groups[2].Value;
            m = Part.Match(old); if (m.Success) return (m.Groups[1].Value == "Болт" ? "Bolt" : m.Groups[1].Value == "Гайка" ? "Nut" : "Washer") + " M" + m.Groups[2].Value;
            m = Depth.Match(old); if (m.Success) return "Analytical " + Latin(m.Groups[1].Value) + " Depth " + (m.Groups[2].Value == "плюс" ? "Plus" : "Minus");
            return null;
        }
        static string Latin(string s) => s == "А" ? "A" : s == "В" ? "B" : s == "С" ? "C" : s;

        /// <summary>Old names of an English one.</summary>
        static IEnumerable<string> Old(string en) => Map.Where(x => x.Value == en).Select(x => x.Key);

        /// <summary>Parameter of a placed part or a type by its English name, or by the old name.</summary>
        public static Parameter Get(Element e, string en)
        {
            var p = e.LookupParameter(en); if (p != null) return p;
            foreach (var o in Old(en)) { p = e.LookupParameter(o); if (p != null) return p; }
            return null;
        }
        public static FamilyParameter Get(FamilyManager fm, string en) => fm.get_Parameter(en) ?? Old(en).Select(o => fm.get_Parameter(o)).FirstOrDefault(p => p != null);

        /// <summary>Corner cut of the plate family: the switch (leg 0) or leg 1 or 2 of corner A, B, C or D. The old legs have Cyrillic letters.</summary>
        public static Parameter CornerCut(Element plate, string corner, int leg = 0)
        {
            string n = leg == 0 ? "" : leg.ToString(), cyr = corner == "A" ? "А" : corner == "B" ? "В" : corner == "C" ? "С" : corner;
            return plate.LookupParameter("Corner Cut " + corner + n) ?? plate.LookupParameter("Вырез " + (leg == 0 ? corner : cyr) + n);
        }
    }
}
