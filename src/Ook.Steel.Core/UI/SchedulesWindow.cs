using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ook.Steel.Core.UI
{
    /// <summary>Button "Schedules": which schedules to make, the standard and the wording of the names, more columns.</summary>
    public class SchedulesWindow : Window
    {
        /// <summary>Ticked further columns.</summary>
        public List<string> More => _more.Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToList();
        /// <summary>Angles by total length in metres instead of every length.</summary>
        public bool Metres => _metres.IsChecked == true;
        readonly CheckBox _metres;
        readonly List<CheckBox> _more = new List<CheckBox>();
        readonly List<SchedulePlan> _plans; readonly Button _ok; readonly bool _metres0; readonly List<System.Action> _read = new List<System.Action>();

        public SchedulesWindow(List<SchedulePlan> plans, List<string> columns)
        {
            _plans = plans; Look.OwnByRevit(this);
            Title = Lang.T("Schedules"); FontFamily = Look.Font; Width = 640; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var root = new StackPanel { Margin = new Thickness(14) };
            TextBlock Txt(string s, Brush b = null) => new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = b ?? Brushes.Black };
            _ok = new Button { Padding = new Thickness(18, 4, 18, 4), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };

            var g = new Grid();
            foreach (var wd in new[] { 170.0, 190, 110, 0 }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = wd > 0 ? new GridLength(wd) : new GridLength(1, GridUnitType.Star) });
            void Put(FrameworkElement e, int r, int c) { while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); e.Margin = new Thickness(0, 4, 10, 4); Grid.SetRow(e, r); Grid.SetColumn(e, c); g.Children.Add(e); }
            // angles are bought by the metre: ticked unless the project already has angles that are counted one by one on purpose
            var angles = plans.First(p => p.Kind == Schedules.Angles); _metres0 = Schedules.ByMetres(angles.Parts);
            _metres = new CheckBox { IsChecked = _metres0 || !angles.Exists, IsEnabled = angles.Parts.Count > 0, Margin = new Thickness(0, 4, 0, 0),
                Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = Lang.T("Angles: total length in metres instead of every length") }, ToolTip = Lang.T("Writes the parameter Count by Metres of the angles; schedules of your own that use it follow.") };
            if (!_metres.IsEnabled) _metres.IsChecked = _metres0;
            int k = 0;
            foreach (var h in new[] { "Schedule", "Standard", "Name before the size", "Example" }) { var t = Txt(Lang.T(h)); t.FontWeight = FontWeights.SemiBold; Put(t, 0, k++); }
            int row = 1;
            foreach (var p in plans)
            {
                bool any = p.Parts.Count > 0;
                var tick = new CheckBox { Content = new TextBlock { Text = Lang.T(p.Kind) + (p.Exists ? " (" + Lang.T("made before") + ")" : ""), TextWrapping = TextWrapping.Wrap }, IsChecked = p.Make, IsEnabled = !p.Exists, VerticalAlignment = VerticalAlignment.Center,
                    ToolTip = p.Exists ? Lang.T("This schedule is in the project and stays as it is. Rename or delete it to get a new one.") : null };
                ToolTipService.SetShowOnDisabled(tick, true); Put(tick, row, 0);
                var std = new ComboBox { IsEditable = true, ItemsSource = p.Standards, Text = p.Standard, IsEnabled = any }; Put(std, row, 1);
                var ex = Txt("", Brushes.DimGray); Put(ex, row, 3);
                TextBox pre = null;
                if (p.Prefix != null) { pre = new TextBox { Text = p.Prefix, Padding = new Thickness(2), IsEnabled = any, VerticalContentAlignment = VerticalAlignment.Center }; Put(pre, row, 2); }
                else Put(Txt(Lang.T("no size"), Brushes.Gray), row, 2);
                void Read()
                {
                    p.Make = tick.IsChecked == true; p.Standard = (std.Text ?? "").Trim(); if (pre != null) p.Prefix = pre.Text;
                    ex.Text = !any ? Lang.T("none in the model") : p.Prefix == null ? p.Standard : p.Standard + ", " + p.Prefix + p.Example;
                    bool changed = _metres.IsChecked != _metres0 || _plans.Any(x => x.Standard != x.Standard0 || x.Prefix != x.Prefix0), make = _plans.Any(x => x.Make);
                    _ok.IsEnabled = make || changed; _ok.Content = Lang.T(make ? "Create schedules" : "Apply");
                }
                _read.Add(Read);
                tick.Checked += (s, e) => Read(); tick.Unchecked += (s, e) => Read(); if (pre != null) pre.TextChanged += (s, e) => Read();
                std.AddHandler(System.Windows.Controls.Primitives.TextBoxBase.TextChangedEvent, new TextChangedEventHandler((s, e) => Read()));
                std.SelectionChanged += (s, e) => { if (std.SelectedItem is string x) { std.Text = x; Read(); } };
                Read(); row++;
            }
            root.Children.Add(g); root.Children.Add(_metres); _metres.Checked += (s, e) => _read[0](); _metres.Unchecked += (s, e) => _read[0]();
            var note = Txt(Lang.T("A changed standard or name is written to all parts of this kind in the project. New parts take it over."), Brushes.DimGray); note.Margin = new Thickness(0, 6, 0, 0); root.Children.Add(note);

            var head = Txt(Lang.T("More columns: parameters of your project")); head.FontWeight = FontWeights.SemiBold; head.Margin = new Thickness(0, 14, 0, 4); root.Children.Add(head);
            var list = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(6) };
            // the plugin's own parameters first
            foreach (var c in columns.OrderBy(c => c.StartsWith("Ook ") ? 0 : 1))
            {
                var b = new CheckBox { Content = new TextBlock { Text = c, TextTrimming = TextTrimming.CharacterEllipsis }, Tag = c, ToolTip = c, Margin = new Thickness(0, 2, 6, 2) };
                _more.Add(b); list.Children.Add(b);
            }
            root.Children.Add(new Border { BorderBrush = Brushes.LightGray, BorderThickness = new Thickness(1), Child = new ScrollViewer { Content = list, MaxHeight = 190, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } });
            var note2 = Txt(Lang.T("Standard, name, size, count and mass are always there. A column is added where the parts have the parameter."), Brushes.DimGray); note2.Margin = new Thickness(0, 6, 0, 0); root.Children.Add(note2);

            _ok.Click += (s, e) => { foreach (var r in _read) r(); if (_ok.IsEnabled) DialogResult = true; };
            var bp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            bp.Children.Add(_ok); bp.Children.Add(new Button { Content = Lang.T("Cancel"), Padding = new Thickness(12, 4, 12, 4), IsCancel = true }); root.Children.Add(bp);
            Content = root;
        }
    }
}
