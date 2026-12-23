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
        public CheckBox Pick;
        public Border Swatch;
        public TextBlock Status;
    }

    /// <summary>Section Colors window: list of all types with their colours; changes are applied on OK in one transaction.</summary>
    public class ColorsWindow : Window
    {
        public List<ColorRow> Rows;
        /// <summary>By part role or by section and thickness.</summary>
        public ColorMode Mode => _section.IsChecked == true ? ColorMode.Section : ColorMode.Role;
        public bool ColorNew => Everything || _new.IsChecked == true;
        /// <summary>"Colour everything" was pressed: every placed type gets a colour, also those whose colour was removed before.</summary>
        public bool Everything { get; private set; }
        public bool ToActive => _active.IsChecked == true;
        public bool To3D => _v3d.IsChecked == true;
        public bool ToPlans => _plans.IsChecked == true;
        public bool ToSections => _sections.IsChecked == true;
        public bool RemoveUnused => _unused.IsChecked == true;
        public bool HiddenLine => _hlr.IsChecked == true;
        public Func<Rgb, Rgb?> PickColor;   // Revit colour dialog, set by the command

        readonly StackPanel _list = new StackPanel();
        readonly CheckBox _onlyUsed, _new, _active, _v3d, _plans, _sections, _unused, _hlr;
        readonly RadioButton _role, _section;
        static readonly FontFamily Font = new FontFamily("Segoe UI");

        public ColorsWindow(Func<ColorMode, List<ColorRow>> rowsOf, ColorMode? now, bool coloured)
        {
            Title = Lang.T("Section Colors"); FontFamily = Font; Width = 960; Height = 720;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var root = new DockPanel { Margin = new Thickness(12) };

            var top = new StackPanel();
            top.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, Margin = new Thickness(0, 0, 0, 8),
                Text = Lang.T("Every type of columns, framing and structural connections gets its own colour through a view filter. ") +
                       Lang.T("Materials and parameters are not changed. Existing colours stay as they are; new types get the next free colour of the palette.")
            });
            // colours by part role are the default; the old rules stay as an option (Pavel 2026-12-22)
            var modes = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 2) };
            modes.Children.Add(new TextBlock { Text = Lang.T("Colours") + ":", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 10, 0) });
            _role = new RadioButton { Content = Lang.T("By part role"), IsChecked = now != ColorMode.Section, Margin = new Thickness(0, 0, 16, 0), ToolTip = Lang.T("Columns light grey, beams grey, stiffeners and diaphragms dark, connection plates and angles red, end plates and cap plates green, welds blue") };
            _section = new RadioButton { Content = Lang.T("By section and thickness"), IsChecked = now == ColorMode.Section, ToolTip = Lang.T("Every section and every plate thickness has a colour of its own") };
            modes.Children.Add(_role); modes.Children.Add(_section);
            top.Children.Add(modes);
            var modeNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DarkOrange, Margin = new Thickness(0, 0, 0, 6) };
            top.Children.Add(modeNote);
            _onlyUsed = new CheckBox { Content = Lang.T("Show only types placed in the model"), IsChecked = true, Margin = new Thickness(0, 0, 0, 6) };
            _onlyUsed.Click += (s, e) => Fill();
            top.Children.Add(_onlyUsed);
            DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);

            var bottom = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var acts = new WrapPanel();
            acts.Children.Add(Btn("Select all", (s, e) => { foreach (var r in Visible()) r.Pick.IsChecked = true; }));
            acts.Children.Add(Btn("Select none", (s, e) => { foreach (var r in Rows) r.Pick.IsChecked = false; }));
            acts.Children.Add(Btn("Change colour…", (s, e) => ChangeColor()));
            acts.Children.Add(Btn("Palette colour", (s, e) => Mark(RowAction.Palette)));
            acts.Children.Add(Btn("Remove colour", (s, e) => Mark(RowAction.Remove)));
            acts.Children.Add(Btn("Undo changes", (s, e) => Mark(RowAction.None)));
            bottom.Children.Add(acts);

            _new = new CheckBox { Content = Lang.T("Give a colour to every placed type that has none"), IsChecked = false, Margin = new Thickness(0, 8, 0, 0) };
            bottom.Children.Add(_new);
            _unused = new CheckBox { Content = Lang.T("Delete colour filters of types that no longer exist"), IsChecked = false, Margin = new Thickness(0, 4, 0, 0) };
            bottom.Children.Add(_unused);
            bottom.Children.Add(new TextBlock { Text = Lang.T("Show the colours in:"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 2) });
            var views = new WrapPanel();
            _active = Chk("Active view", true); _v3d = Chk("All 3D views", true); _plans = Chk("All plans", true); _sections = Chk("All sections and elevations", false);
            views.Children.Add(_active); views.Children.Add(_v3d); views.Children.Add(_plans); views.Children.Add(_sections);
            bottom.Children.Add(views);
            _hlr = new CheckBox { Content = Lang.T("Switch the active view to Hidden Line (colours are not shown in Realistic style)"), IsChecked = true, Margin = new Thickness(0, 6, 0, 0) };
            bottom.Children.Add(_hlr);
            bottom.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, FontSize = 11, Margin = new Thickness(0, 4, 0, 0),
                Text = Lang.T("If a view template controls filters, the colours are added to the template. Colours show at Medium and Fine detail level.")
            });
            var okRow = new DockPanel { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
            var all = new Button { Content = Lang.T("Colour everything"), Padding = new Thickness(18, 5, 18, 5), FontWeight = FontWeights.SemiBold, ToolTip = Lang.T("Gives every section, plate, bolt and weld of the model that has no colour the standard one and closes the window") };
            all.Click += (s, e) => { Everything = true; foreach (var r in Rows.Where(r => r.Action == RowAction.Remove)) r.Action = RowAction.None; DialogResult = true; };
            DockPanel.SetDock(all, Dock.Left); okRow.Children.Add(all);
            var ok = new Button { Content = Lang.T("Apply"), Width = 100, Padding = new Thickness(4), IsDefault = true };
            ok.Click += (s, e) => DialogResult = true;
            var cancel = new Button { Content = Lang.T("Cancel"), Width = 100, Padding = new Thickness(4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
            DockPanel.SetDock(cancel, Dock.Right); DockPanel.SetDock(ok, Dock.Right); okRow.Children.Add(cancel); okRow.Children.Add(ok);
            bottom.Children.Add(okRow);
            DockPanel.SetDock(bottom, Dock.Bottom); root.Children.Add(bottom);

            root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1) });
            Content = root;
            void Show()
            {
                Rows = rowsOf(Mode);
                bool other = coloured && now != null && Mode != now;
                modeNote.Text = other ? Lang.T("The colours in the model are replaced by the colours of this mode.")
                    : Rows.Any(r => r.Target.Role == "" && r.Target.Count > 0) ? Lang.T("Some plates have no role yet: they were built by an older version. Rebuild their connections to tell the parts apart.") : "";
                modeNote.Visibility = modeNote.Text == "" ? Visibility.Collapsed : Visibility.Visible;
                Rig(); Fill();
            }
            _role.Checked += (s, e) => Show(); _section.Checked += (s, e) => Show();
            Show();
        }

        void Rig()
        {
            foreach (var r in Rows)
            {
                r.Pick = new CheckBox { VerticalAlignment = VerticalAlignment.Center };
                r.Swatch = new Border { Width = 44, Height = 18, BorderBrush = Brushes.Gray, BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
                r.Status = new TextBlock { Foreground = Brushes.DimGray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
                Paint(r);
            }
        }

        static CheckBox Chk(string t, bool on) => new CheckBox { Content = Lang.T(t), IsChecked = on, Margin = new Thickness(0, 0, 16, 0) };
        static Button Btn(string t, RoutedEventHandler h) { var b = new Button { Content = Lang.T(t), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0) }; b.Click += h; return b; }

        IEnumerable<ColorRow> Visible() => Rows.Where(r => _onlyUsed.IsChecked != true || r.Target.Count > 0);
        IEnumerable<ColorRow> Picked() => Visible().Where(r => r.Pick.IsChecked == true);

        static string GroupName(ColorGroup g) => Lang.T(g == ColorGroup.Profile ? "Sections" : g == ColorGroup.Plate ? "Plates" : g == ColorGroup.Bolt ? "Bolts" : "Welds");

        void Fill()
        {
            _list.Children.Clear();
            ColorGroup? last = null;
            foreach (var r in Visible())
            {
                if (last != r.Target.Group)
                {
                    last = r.Target.Group;
                    _list.Children.Add(new TextBlock { Text = GroupName(r.Target.Group), FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 8, 0, 2) });
                }
                var g = new Grid { Margin = new Thickness(6, 1, 6, 1) };
                foreach (var w in new[] { 26.0, 56, 170, 340, 170, 60, 110 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(w) });
                Detach(r.Pick); Detach(r.Swatch); Detach(r.Status);
                Put(g, r.Pick, 0); Put(g, r.Swatch, 1);
                Put(g, Txt(r.Target.CategoryName), 2); Put(g, Txt(r.Target.Role == null ? r.Target.Family : Lang.T(r.Target.Role == "" ? "Plates without a role" : RoleName(r.Target.Role))), 3);
                Put(g, Txt(r.Target.TypeName == "" ? r.Target.Role == null ? Lang.T("(all types)") : "" : r.Target.TypeName), 4);
                Put(g, Txt(r.Target.Count.ToString()), 5); Put(g, r.Status, 6);
                _list.Children.Add(g);
            }
        }

        static string RoleName(string role) =>
            role == PartRole.Rib ? "Stiffeners and diaphragms" : role == PartRole.Cover ? "Connection plates (cover, fin, seat)" : role == PartRole.Angle ? "Connection angles"
            : role == PartRole.End ? "End plates" : role == PartRole.Cap ? "Cap plates" : role == PartRole.Haunch ? "Haunch and stub plates" : role;

        static void Detach(FrameworkElement e) { if (e.Parent is Panel p) p.Children.Remove(e); }
        static void Put(Grid g, UIElement e, int col) { Grid.SetColumn(e, col); g.Children.Add(e); }
        static TextBlock Txt(string s) => new TextBlock { Text = s, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, ToolTip = s };

        static SolidColorBrush Brush(Rgb c) => new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));

        void Paint(ColorRow r)
        {
            switch (r.Action)
            {
                case RowAction.SetColor: r.Swatch.Background = Brush(r.NewColor); r.Status.Text = Lang.T("new colour"); break;
                case RowAction.Palette: r.Swatch.Background = Brushes.White; r.Status.Text = Lang.T("palette colour"); break;
                case RowAction.Remove: r.Swatch.Background = Brushes.White; r.Status.Text = Lang.T(r.Current.HasValue ? "remove colour" : "no colour"); break;
                default:
                    r.Swatch.Background = r.Current.HasValue ? (Brush)Brush(r.Current.Value) : Brushes.White;
                    r.Status.Text = r.Current.HasValue ? "" : Lang.T("no colour"); break;
            }
        }

        void Mark(RowAction a)
        {
            var picked = Picked().ToList();
            if (picked.Count == 0) { Msg.Info(Lang.T("Tick one or more types first."), Lang.T("Section Colors"), this); return; }
            if (a == RowAction.Remove) _new.IsChecked = false;   // else the removed types would get a colour again (Pavel 2026-12-22)
            foreach (var r in picked)
            {
                r.Action = a; Paint(r);
            }
        }

        void ChangeColor()
        {
            var picked = Picked().ToList();
            if (picked.Count == 0) { Msg.Info(Lang.T("Tick one or more types first."), Lang.T("Section Colors"), this); return; }
            var start = picked[0].Action == RowAction.SetColor ? picked[0].NewColor : picked[0].Current ?? Palette.Profile(0);
            var c = PickColor?.Invoke(start);
            if (c == null) return;
            foreach (var r in picked) { r.Action = RowAction.SetColor; r.NewColor = c.Value; Paint(r); }
        }
    }
}
