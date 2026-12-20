using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core.UI
{
    static class Look
    {
        public static readonly FontFamily Font = new FontFamily("Segoe UI");
        public static Brush For(Severity l) => l == Severity.Error ? new SolidColorBrush(Color.FromRgb(0xc1, 0x12, 0x1f))
            : l == Severity.Warning ? new SolidColorBrush(Color.FromRgb(0xb3, 0x6b, 0x00))
            : l == Severity.Info ? Brushes.DimGray : new SolidColorBrush(Color.FromRgb(0x1b, 0x7a, 0x3a));
        public static string Mark(Severity l) => l == Severity.Error ? "✖" : l == Severity.Warning ? "▲" : l == Severity.Info ? "•" : "✔";
    }

    /// <summary>Step 1: pick a connection subtype from preview pictures.</summary>
    public class SubtypeWindow : Window
    {
        public IConnectionType Selected { get; private set; }

        /// <param name="reasons">Subtypes that do not fit the selected members, with the reason; shown greyed out.</param>
        public SubtypeWindow(string title, IEnumerable<IConnectionType> types, IDictionary<IConnectionType, string> reasons = null)
        {
            Title = Lang.T(title); FontFamily = Look.Font; SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; ResizeMode = ResizeMode.NoResize;
            var wrap = new WrapPanel { Margin = new Thickness(12), MaxWidth = 900 };
            foreach (var t in types)
            {
                string why = null; reasons?.TryGetValue(t, out why);
                var sp = new StackPanel();
                sp.Children.Add(t.Preview.ToElement(240));
                sp.Children.Add(new TextBlock { Text = Lang.T(t.Title), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, Width = 240 });
                sp.Children.Add(new TextBlock { Text = Lang.T(t.Description), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Width = 240, FontSize = 11 });
                if (why != null)
                    sp.Children.Add(new TextBlock { Text = Lang.T("Not for these members") + ": " + Lang.T(why), Foreground = new SolidColorBrush(Color.FromRgb(0xb0, 0x30, 0x30)), TextWrapping = TextWrapping.Wrap, Width = 240, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) });
                var b = new Button { Content = sp, Margin = new Thickness(6), Padding = new Thickness(8), Background = Brushes.White, Tag = t, IsEnabled = why == null };
                if (why != null) { b.Opacity = 0.55; ToolTipService.SetShowOnDisabled(b, true); b.ToolTip = Lang.T(why); }
                b.Click += (s, e) => { Selected = (IConnectionType)((Button)s).Tag; DialogResult = true; };
                wrap.Children.Add(b);
            }
            Content = new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 760 };
        }
    }

    public enum ParamResult { Cancel, Ok, Delete }

    /// <summary>Step 2: dimensions with defaults and live detailing checks.</summary>
    public class ParamWindow : Window
    {
        readonly List<FieldDef> _fields;
        readonly Func<ParamSet, List<Check>> _evaluate;
        readonly Dictionary<string, FrameworkElement> _inputs = new Dictionary<string, FrameworkElement>();
        readonly StackPanel _checks = new StackPanel();
        readonly Button _ok;
        public ParamSet Values { get; private set; }
        public ParamResult Result { get; private set; } = ParamResult.Cancel;

        public ParamWindow(IConnectionType type, List<FieldDef> fields, ParamSet initial, Func<ParamSet, List<Check>> evaluate, bool edit)
        {
            _fields = fields; _evaluate = evaluate; Values = new ParamSet(initial);
            Title = Lang.T(edit ? "Edit connection:" : "New connection:") + " " + Lang.T(type.Title);
            FontFamily = Look.Font; Width = 900; Height = 720; WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new DockPanel { Margin = new Thickness(12) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            if (edit)
            {
                var del = new Button { Content = Lang.T("Delete connection"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 24, 0) };
                del.Click += (s, e) => { Result = ParamResult.Delete; DialogResult = true; };
                buttons.Children.Add(del);
            }
            _ok = new Button { Content = Lang.T(edit ? "Rebuild" : "Create"), Padding = new Thickness(18, 4, 18, 4), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            _ok.Click += (s, e) => { Read(); Result = ParamResult.Ok; DialogResult = true; };
            var cancel = new Button { Content = Lang.T("Cancel"), Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
            buttons.Children.Add(_ok); buttons.Children.Add(cancel);
            root.Children.Add(buttons);

            var left = new StackPanel { Width = 330, Margin = new Thickness(0, 0, 12, 0) };
            left.Children.Add(type.Preview.ToElement(330));
            left.Children.Add(new TextBlock { Text = Lang.T("Detailing checks"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) });
            left.Children.Add(new ScrollViewer { Content = _checks, Height = 330, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            DockPanel.SetDock(left, Dock.Left);
            root.Children.Add(left);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            int row = 0; string group = null;
            void AddRow(UIElement a, UIElement b, UIElement c)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                if (a != null) { Grid.SetRow(a, row); Grid.SetColumn(a, 0); grid.Children.Add(a); }
                if (b != null) { Grid.SetRow(b, row); Grid.SetColumn(b, 1); grid.Children.Add(b); }
                if (c != null) { Grid.SetRow(c, row); Grid.SetColumn(c, 2); grid.Children.Add(c); }
                row++;
            }
            foreach (var f in fields)
            {
                if (f.Group != group)
                {
                    group = f.Group;
                    var h = new TextBlock { Text = Lang.T(group), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, row == 0 ? 0 : 10, 0, 2) };
                    Grid.SetColumnSpan(h, 3); AddRow(h, null, null);
                }
                var lbl = new TextBlock { Text = Lang.T(f.Label), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 2, 8, 2), TextWrapping = TextWrapping.Wrap };
                FrameworkElement input;
                var val = Values.S(f.Key);
                switch (f.Kind)
                {
                    case FieldKind.Choice:
                        var cb = new ComboBox { ItemsSource = f.Options.Select(Lang.T).ToList(), SelectedIndex = f.Options.Contains(val) ? f.Options.IndexOf(val) : (f.Options.Count > 0 ? 0 : -1), Margin = new Thickness(0, 2, 0, 2) };
                        cb.SelectionChanged += (s, e) => Refresh(); input = cb; break;
                    case FieldKind.Bool:
                        var ch = new CheckBox { IsChecked = Values.B(f.Key), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
                        ch.Checked += (s, e) => Refresh(); ch.Unchecked += (s, e) => Refresh(); input = ch; break;
                    case FieldKind.Info:
                        input = new TextBlock { Text = Lang.T(val), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray, Margin = new Thickness(4, 2, 0, 2) }; break;
                    default:
                        var tb = new TextBox { Text = U.TryParse(val, out var d) ? U.F(d) : val, Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(2) };
                        tb.TextChanged += (s, e) => Refresh(); input = tb; break;
                }
                _inputs[f.Key] = input;
                if (f.Kind == FieldKind.Info) { AddRow(lbl, input, null); Grid.SetColumnSpan(input, 2); continue; }
                AddRow(lbl, input, new TextBlock { Text = Lang.T(f.Unit), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray, Margin = new Thickness(4, 0, 0, 0) });
            }
            root.Children.Add(new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = root;
            Loaded += (s, e) => Refresh();
        }

        void Read()
        {
            foreach (var f in _fields)
            {
                var el = _inputs[f.Key];
                if (el is TextBox tb) Values[f.Key] = U.TryParse(tb.Text, out var d) ? d.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : tb.Text;
                else if (el is ComboBox cb) Values[f.Key] = cb.SelectedIndex >= 0 && cb.SelectedIndex < f.Options.Count ? f.Options[cb.SelectedIndex] : "";
                else if (el is CheckBox ch) Values.Set(f.Key, ch.IsChecked == true);
            }
        }

        bool _busy;
        void Refresh()
        {
            if (_busy) return; _busy = true;
            try
            {
                Read();
                List<Check> checks;
                try { checks = _evaluate(Values); }
                catch (Exception ex) { checks = new List<Check> { new Check(Severity.Error, ex.Message) }; }
                foreach (var f in _fields.Where(x => x.Kind == FieldKind.Info))
                    ((TextBlock)_inputs[f.Key]).Text = Lang.T(Values.S(f.Key));
                _checks.Children.Clear();
                foreach (var c in checks.OrderByDescending(x => x.Level))
                    _checks.Children.Add(new TextBlock { Text = Look.Mark(c.Level) + "  " + Lang.T(c.Text), Foreground = Look.For(c.Level), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 1) });
                _ok.IsEnabled = !checks.Any(c => c.Level == Severity.Error);
            }
            finally { _busy = false; }
        }
    }
}
