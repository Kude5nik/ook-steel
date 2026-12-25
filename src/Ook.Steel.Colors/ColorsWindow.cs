using System;
using Ook.Steel.Core.UI;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ook.Steel.Core;

namespace Ook.Steel.Colors
{
    public enum RowAction { None, SetColor, Palette, Remove }

    public class ColorRow
    {
        public ColorTarget Target;
        public Rgb? Current;        // colour in the model now
        public RowAction Action;
        public Rgb NewColor;        // for SetColor
        public Rgb? Next;           // the colour the scheme gives (Action Palette)
        /// <summary>The user took the colour away in an earlier run.</summary>
        public bool Off;
        public CheckBox Pick;       // ticked: the type is coloured
        public Border Swatch;
    }

    /// <summary>Section Colors window (made shorter for Pavel 2026-12-24): a scheme with its colours, the list of the placed types, where to show them.
    /// The tick of a line gives or takes its colour, a click on the colour changes it; everything is applied in one transaction.</summary>
    public class ColorsWindow : Window
    {
        public List<ColorRow> Rows;
        /// <summary>By part role or by section and thickness.</summary>
        public ColorMode Mode => _section.IsChecked == true ? ColorMode.Section : ColorMode.Role;
        public bool ToActive => _active.IsChecked == true;
        public bool To3D => _v3d.IsChecked == true;
        public bool ToPlans => _plans.IsChecked == true;
        public bool ToSections => _sections.IsChecked == true;
        public Func<Rgb, Rgb?> PickColor;   // Revit colour dialog, set by the command

        readonly StackPanel _list = new StackPanel();
        readonly CheckBox _all, _active, _v3d, _plans, _sections;
        readonly RadioButton _role, _section;
        readonly Button _ok;
        bool _busy;
        /// <summary>The ribbon of each scheme shows the colours of the model (Pavel 2026-12-25); a kind of part that is not placed keeps the palette colour.</summary>
        readonly WrapPanel _roles = new WrapPanel(), _parts = new WrapPanel();
        /// <summary>The lines of a scheme that was shown: going to the other one and back loses no change.</summary>
        readonly Dictionary<ColorMode, List<ColorRow>> _seen = new Dictionary<ColorMode, List<ColorRow>>();
        static readonly FontFamily Font = new FontFamily("Segoe UI");

        public ColorsWindow(Func<ColorMode, List<ColorRow>> rowsOf, ColorMode? now, bool coloured, bool canActive = true, string template = null)
        {
            Look.OwnByRevit(this);   // without an owner it went behind Revit when the colour dialog closed (Pavel 2026-12-25)
            Title = Lang.T("Section Colors"); FontFamily = Font; Width = 860; Height = 700; MinWidth = 640; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var root = new DockPanel { Margin = new Thickness(12) };

            // colours by part role are the default; the old rules stay as an option (Pavel 2026-12-22)
            var top = new StackPanel();
            _role = new RadioButton { IsChecked = now != ColorMode.Section, Content = Scheme("By part role", "One colour for every kind of part, the same in all models", _roles) };
            _section = new RadioButton { IsChecked = now == ColorMode.Section, Content = Scheme("By section and thickness", "Every section and every plate thickness has a colour of its own", _parts) };
            foreach (var b in new[] { _role, _section }) { b.GroupName = "scheme"; b.Margin = new Thickness(0, 0, 0, 8); b.VerticalContentAlignment = VerticalAlignment.Top; top.Children.Add(b); }
            var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkOrange, Margin = new Thickness(0, 0, 0, 6) };
            top.Children.Add(note);
            var head = new DockPanel { Margin = new Thickness(7, 2, 0, 4) };
            _all = new CheckBox { Content = Lang.T("Colour all"), FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            _all.Click += (s, e) => { bool on = _all.IsChecked == true; _busy = true; foreach (var r in Rows) r.Pick.IsChecked = on; _busy = false; Update(); };
            DockPanel.SetDock(_all, Dock.Left); head.Children.Add(_all);
            head.Children.Add(new TextBlock { Text = Lang.T("Click a colour to change it"), Foreground = Brushes.DimGray, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 4, 0) });
            top.Children.Add(head);
            DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);

            var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            _ok = new Button { Content = Lang.T("Apply"), MinWidth = 100, Padding = new Thickness(10, 4, 10, 4), IsDefault = true, FontWeight = FontWeights.SemiBold };
            _ok.Click += (s, e) => DialogResult = true;
            var cancel = new Button { Content = Lang.T("Cancel"), MinWidth = 100, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Bottom }; buttons.Children.Add(_ok); buttons.Children.Add(cancel);
            DockPanel.SetDock(buttons, Dock.Right); bottom.Children.Add(buttons);
            var views = new WrapPanel { ToolTip = Lang.T("If a view template controls filters, the colours are added to the template. Colours show at Medium and Fine detail level.") };
            views.Children.Add(new TextBlock { Text = Lang.T("Show the colours in:"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 12, 4) });
            // only the open view by default (Pavel 2026-12-25); a sheet or a schedule cannot be coloured, then the 3D views are offered
            _active = Chk("Active view", canActive); _active.IsEnabled = canActive; _v3d = Chk("All 3D views", !canActive); _plans = Chk("All plans", false); _sections = Chk("All sections and elevations", false);
            views.Children.Add(_active); views.Children.Add(_v3d); views.Children.Add(_plans); views.Children.Add(_sections);
            var where = new StackPanel(); where.Children.Add(views);
            if (template != null)
            {
                var line = new TextBlock { Text = Lang.T("The view template of the active view controls its filters, so all views with this template get the colours:") + " " + template, TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 2, 12, 0) };
                void Tell() => line.Visibility = ToActive ? Visibility.Visible : Visibility.Collapsed;
                _active.Click += (s, e) => Tell(); Tell(); where.Children.Add(line);
            }
            bottom.Children.Add(where);
            DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);

            root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1) });
            Content = root;
            void Show()
            {
                bool anew = !_seen.TryGetValue(Mode, out var kept);
                Rows = anew ? rowsOf(Mode).Where(r => r.Target.Count > 0).ToList() : kept; _seen[Mode] = Rows;
                bool other = coloured && now != null && Mode != now;
                note.Text = other ? Lang.T("The colours in the model are replaced by the colours of this mode.")
                    : Rows.Any(r => r.Target.Role == "") ? Lang.T("Some plates have no role yet: they were built by an older version. Rebuild their connections to tell the parts apart.") : "";
                note.Visibility = note.Text == "" ? Visibility.Collapsed : Visibility.Visible;
                if (anew) Rig(); Fill(); Update();
            }
            _role.Checked += (s, e) => Show(); _section.Checked += (s, e) => Show();
            Show();
        }

        // ---------- the two schemes with their colours ----------
        static FrameworkElement Scheme(string title, string text, UIElement ribbon)
        {
            var sp = new StackPanel { Margin = new Thickness(4, 0, 0, 0) }; var line = new TextBlock { Margin = new Thickness(0, 0, 0, 4) };
            line.Inlines.Add(new System.Windows.Documents.Run(Lang.T(title)) { FontWeight = FontWeights.SemiBold });
            line.Inlines.Add(new System.Windows.Documents.Run("   " + Lang.T(text)) { Foreground = Brushes.DimGray });
            sp.Children.Add(line); sp.Children.Add(ribbon); return sp;
        }

        static bool IsColumn(ColorRow r) => r.Target.Group == ColorGroup.Profile && Ids.Value(r.Target.CategoryId) == (long)Autodesk.Revit.DB.BuiltInCategory.OST_StructuralColumns;
        static bool Plays(ColorRow r, params string[] roles) => r.Target.Group == ColorGroup.Plate && roles.Contains(r.Target.Role);

        List<ColorRow> Seen(ColorMode m, Func<ColorRow, bool> of) => _seen.TryGetValue(m, out var l) ? l.Where(of).ToList() : new List<ColorRow>();

        void Ribbons()
        {
            _roles.Children.Clear();
            void Kind(string name, Rgb usual, Func<ColorRow, bool> of)
            {
                var rows = Seen(ColorMode.Role, of); var line = new System.Windows.Controls.Primitives.UniformGrid { Rows = 1, Height = 16 };
                // several shades of one kind (columns, beams) stand side by side; two parts of one colour make one stripe
                var shades = rows.Count == 0 ? new List<Rgb?> { usual } : rows.Select(Shown).Distinct().Take(12).ToList();
                foreach (var c in shades) line.Children.Add(Patch(c));
                var sp = new StackPanel { Width = 92, Margin = new Thickness(0, 0, 4, 0) }; sp.Children.Add(line); sp.Children.Add(Under(name)); _roles.Children.Add(sp);
                Clickable(line, rows, shades.FirstOrDefault(c => c.HasValue) ?? usual, "Click to change the colour of all parts of this kind");
            }
            Kind("Columns", Palette.Column(0), IsColumn); Kind("Beams", Palette.Beam(0), r => r.Target.Group == ColorGroup.Profile && !IsColumn(r));
            Kind("Stiffeners", Palette.Dark, r => Plays(r, PartRole.Rib)); Kind("Haunches", Palette.Extension, r => Plays(r, PartRole.Haunch));
            Kind("Connection plates", Palette.Red, r => Plays(r, PartRole.Cover, PartRole.Angle, "")); Kind("End plates", Palette.Green, r => Plays(r, PartRole.End, PartRole.Cap));
            Kind("Bolts", Palette.RoleBolt, r => r.Target.Group == ColorGroup.Bolt); Kind("Welds", Palette.RoleWeld, r => r.Target.Group == ColorGroup.Weld);

            _parts.Children.Clear();
            // here every type has a colour of its own: a click changes the one that was clicked
            void Part(string name, ColorGroup g, IEnumerable<Rgb> usual, double wide)
            {
                var rows = Seen(ColorMode.Section, r => r.Target.Group == g); var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
                var free = usual.ToList(); double each = Math.Min(24, wide / Math.Max(1, rows.Count)); if (free.Count == 1) each = wide / Math.Max(1, rows.Count);
                if (rows.Count == 0) foreach (var c in free) line.Children.Add(new Border { Width = free.Count == 1 ? wide : 24, Height = 16, Child = Patch(c) });
                foreach (var r in rows)
                {
                    var p = new Border { Width = each, Height = 16, Child = Patch(Shown(r)) }; line.Children.Add(p);
                    Clickable(p, new List<ColorRow> { r }, Shown(r) ?? Palette.Profile(0), null); p.ToolTip = r.Target.Family + (r.Target.TypeName == "" ? "" : ": " + r.Target.TypeName) + "\n" + Lang.T("Change colour…");
                }
                var sp = new StackPanel { Margin = new Thickness(0, 0, 4, 0), MinWidth = 60 }; sp.Children.Add(line); sp.Children.Add(Under(name)); _parts.Children.Add(sp);
            }
            Part("Sections", ColorGroup.Profile, Enumerable.Range(0, 14).Select(Palette.Profile), 336); Part("Plates", ColorGroup.Plate, Enumerable.Range(0, 9).Select(Palette.Plate), 216);
            Part("Bolts", ColorGroup.Bolt, new[] { Palette.Bolt }, 80); Part("Welds", ColorGroup.Weld, new[] { Palette.Weld }, 80);
        }

        static Border Patch(Rgb? c) => new Border { Background = c.HasValue ? (Brush)Brush(c.Value) : Brushes.White, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5) };
        static TextBlock Under(string name) => new TextBlock { Text = Lang.T(name), FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };

        /// <summary>A click on a colour of the ribbon gives a new one to these lines. The ribbon of the scheme that is not chosen only shows its colours.</summary>
        void Clickable(FrameworkElement what, List<ColorRow> rows, Rgb start, string tip)
        {
            if (rows.Count == 0 || !ReferenceEquals(_seen.TryGetValue(Mode, out var l) ? l : null, Rows) || !Rows.Contains(rows[0])) return;
            what.Cursor = System.Windows.Input.Cursors.Hand; if (tip != null) what.ToolTip = Lang.T(tip);
            what.MouseLeftButtonDown += (s, e) => e.Handled = true;   // the ribbon lies in a radio button, which would catch the mouse
            what.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true; var c = PickColor?.Invoke(start); if (c == null) return;
                Give(rows, c.Value);
            };
        }

        void Give(List<ColorRow> rows, Rgb c)
        {
            _busy = true;
            foreach (var r in rows) { r.Action = RowAction.SetColor; r.NewColor = c; r.Pick.IsChecked = true; }
            _busy = false; Update();
        }

        // ---------- lines ----------
        void Rig()
        {
            foreach (var r in Rows)
            {
                var row = r;
                r.Pick = new CheckBox { VerticalAlignment = VerticalAlignment.Center, IsChecked = r.Current.HasValue || !r.Off, ToolTip = Lang.T("Ticked: the type is coloured") };
                r.Swatch = new Border { Width = 52, Height = 18, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center, Cursor = System.Windows.Input.Cursors.Hand, ToolTip = Lang.T("Change colour…") };
                if (!r.Current.HasValue && !r.Off) r.Action = RowAction.Palette;
                r.Pick.Checked += (s, e) => { if (row.Action != RowAction.SetColor) row.Action = row.Current.HasValue ? RowAction.None : RowAction.Palette; Update(); };
                r.Pick.Unchecked += (s, e) => { row.Action = row.Current.HasValue ? RowAction.Remove : RowAction.None; Update(); };
                r.Swatch.MouseLeftButtonUp += (s, e) =>
                {
                    var c = PickColor?.Invoke(Shown(row) ?? Palette.Profile(0)); if (c == null) return;
                    Give(new List<ColorRow> { row }, c.Value);
                };
            }
        }

        /// <summary>The colour the line will have.</summary>
        Rgb? Shown(ColorRow r) => r.Pick.IsChecked != true ? null : r.Action == RowAction.SetColor ? r.NewColor : r.Action == RowAction.Palette ? r.Next : r.Current;

        void Update()
        {
            if (_busy) return;
            foreach (var r in Rows) { var c = Shown(r); r.Swatch.Background = c.HasValue ? (Brush)Brush(c.Value) : Brushes.White; }
            int on = Rows.Count(r => r.Pick.IsChecked == true); _all.IsChecked = on == 0 ? false : on == Rows.Count ? true : (bool?)null;
            _ok.IsEnabled = Rows.Count > 0; Ribbons();
        }

        static CheckBox Chk(string t, bool on) => new CheckBox { Content = Lang.T(t), IsChecked = on, Margin = new Thickness(0, 5, 14, 3) };

        static string GroupName(ColorGroup g) => Lang.T(g == ColorGroup.Profile ? "Sections" : g == ColorGroup.Plate ? "Plates" : g == ColorGroup.Bolt ? "Bolts" : "Welds");

        void Fill()
        {
            _list.Children.Clear(); ColorGroup? last = null;
            foreach (var r in Rows)
            {
                if (last != r.Target.Group)
                {
                    last = r.Target.Group;
                    _list.Children.Add(new TextBlock { Text = GroupName(r.Target.Group), FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 8, 0, 2) });
                }
                var g = new Grid { Margin = new Thickness(6, 1, 6, 1) };
                foreach (var w in new[] { new GridLength(26), new GridLength(64), new GridLength(5, GridUnitType.Star), new GridLength(3, GridUnitType.Star), new GridLength(60) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
                Put(g, r.Pick, 0); Put(g, r.Swatch, 1);
                Put(g, Txt(r.Target.Role == null ? r.Target.Family : Lang.T(r.Target.Role == "" ? "Plates without a role" : RoleName(r.Target.Role)), r.Target.CategoryName), 2);
                Put(g, Txt(r.Target.TypeName == "" ? r.Target.Role == null ? Lang.T("(all types)") : "" : r.Target.TypeName), 3);
                var n = Txt(r.Target.Count.ToString(), Lang.T("Placed in the model")); n.HorizontalAlignment = HorizontalAlignment.Right; Put(g, n, 4);
                _list.Children.Add(g);
            }
            if (Rows.Count == 0) _list.Children.Add(new TextBlock { Text = Lang.T("There are no columns, beams or connection parts in this model."), Foreground = Brushes.DimGray, Margin = new Thickness(8) });
        }

        static string RoleName(string role) =>
            role == PartRole.Rib ? "Stiffeners and diaphragms" : role == PartRole.Cover ? "Connection plates (cover, fin, seat)" : role == PartRole.Angle ? "Connection angles"
            : role == PartRole.End ? "End plates" : role == PartRole.Cap ? "Cap plates" : role == PartRole.Haunch ? "Haunch and stub plates" : role;

        static void Put(Grid g, FrameworkElement e, int col) { (e.Parent as Panel)?.Children.Remove(e); Grid.SetColumn(e, col); g.Children.Add(e); }
        static TextBlock Txt(string s, string tip = null) => new TextBlock { Text = s, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip ?? s };
        static SolidColorBrush Brush(Rgb c) => new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
    }
}
