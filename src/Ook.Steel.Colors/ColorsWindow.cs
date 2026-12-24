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
        static readonly FontFamily Font = new FontFamily("Segoe UI");

        public ColorsWindow(Func<ColorMode, List<ColorRow>> rowsOf, ColorMode? now, bool coloured)
        {
            Title = Lang.T("Section Colors"); FontFamily = Font; Width = 860; Height = 700; MinWidth = 640; MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var root = new DockPanel { Margin = new Thickness(12) };

            // colours by part role are the default; the old rules stay as an option (Pavel 2026-12-22)
            var top = new StackPanel();
            _role = new RadioButton { IsChecked = now != ColorMode.Section, Content = Scheme("By part role", "One colour for every kind of part, the same in all models", RoleRibbon()) };
            _section = new RadioButton { IsChecked = now == ColorMode.Section, Content = Scheme("By section and thickness", "Every section and every plate thickness has a colour of its own", SectionRibbon()) };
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
            _active = Chk("Active view", true); _v3d = Chk("All 3D views", true); _plans = Chk("All plans", true); _sections = Chk("All sections and elevations", false);
            views.Children.Add(_active); views.Children.Add(_v3d); views.Children.Add(_plans); views.Children.Add(_sections);
            bottom.Children.Add(views);
            DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);

            root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1) });
            Content = root;
            void Show()
            {
                Rows = rowsOf(Mode).Where(r => r.Target.Count > 0).ToList();
                bool other = coloured && now != null && Mode != now;
                note.Text = other ? Lang.T("The colours in the model are replaced by the colours of this mode.")
                    : Rows.Any(r => r.Target.Role == "") ? Lang.T("Some plates have no role yet: they were built by an older version. Rebuild their connections to tell the parts apart.") : "";
                note.Visibility = note.Text == "" ? Visibility.Collapsed : Visibility.Visible;
                Rig(); Fill(); Update();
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

        static UIElement RoleRibbon()
        {
            var w = new WrapPanel();
            foreach (var (c, name) in new[] { (Palette.Column(0), "Columns"), (Palette.Beam(0), "Beams"), (Palette.Dark, "Stiffeners"), (Palette.Extension, "Haunches"), (Palette.Red, "Connection plates"), (Palette.Green, "End plates"), (Palette.RoleBolt, "Bolts"), (Palette.RoleWeld, "Welds") })
            {
                var sp = new StackPanel { Width = 92, Margin = new Thickness(0, 0, 4, 0) };
                sp.Children.Add(new Border { Height = 16, Background = Brush(c), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5) });
                sp.Children.Add(new TextBlock { Text = Lang.T(name), FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                w.Children.Add(sp);
            }
            return w;
        }

        static UIElement SectionRibbon()
        {
            var w = new WrapPanel();
            void Part(string name, IEnumerable<Rgb> colours, double each)
            {
                var sp = new StackPanel { Margin = new Thickness(0, 0, 4, 0) }; var line = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var c in colours) line.Children.Add(new Border { Width = each, Height = 16, Background = Brush(c), BorderBrush = Brushes.Gray, BorderThickness = new Thickness(0.5) });
                sp.Children.Add(line); sp.Children.Add(new TextBlock { Text = Lang.T(name), FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center }); w.Children.Add(sp);
            }
            Part("Sections", Enumerable.Range(0, 14).Select(Palette.Profile), 24); Part("Plates", Enumerable.Range(0, 9).Select(Palette.Plate), 24);
            Part("Bolts", new[] { Palette.Bolt }, 80); Part("Welds", new[] { Palette.Weld }, 80); return w;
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
                    row.Action = RowAction.SetColor; row.NewColor = c.Value; row.Pick.IsChecked = true; Update();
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
            _ok.IsEnabled = Rows.Count > 0;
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

        static void Put(Grid g, UIElement e, int col) { Grid.SetColumn(e, col); g.Children.Add(e); }
        static TextBlock Txt(string s, string tip = null) => new TextBlock { Text = s, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = tip ?? s };
        static SolidColorBrush Brush(Rgb c) => new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
    }
}
