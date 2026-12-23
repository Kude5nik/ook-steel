using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace Ook.Steel.Core.UI
{
    /// <summary>Node Views: name of the node (or of any objects), sides of the ViewCube, limits, scale. Sides are the cube's own English words in every language (Pavel).</summary>
    public class NodeViewsWindow : Window
    {
        public NodeViewOptions Options { get; }
        static readonly int[] Scales = { 5, 10, 15, 20 };
        readonly TextBox _name = new TextBox { Padding = new Thickness(3) };
        readonly TextBox _own = new TextBox { Width = 50, Padding = new Thickness(2), VerticalContentAlignment = VerticalAlignment.Center };
        readonly List<RadioButton> _scales = new List<RadioButton>();
        readonly Dictionary<string, CheckBox> _sides = new Dictionary<string, CheckBox>();
        readonly CheckBox _v3d, _rot, _box, _dims; readonly ComboBox _dimType;
        readonly TextBlock _rotText = new TextBlock { TextWrapping = TextWrapping.Wrap };
        readonly Func<bool, double> _angle; readonly bool _hasColumn;
        readonly TextBlock _msg = new TextBlock { TextWrapping = TextWrapping.Wrap, MinHeight = 34, Margin = new Thickness(0, 10, 0, 0) };
        readonly Button _ok;
        readonly Func<string, string> _nameProblem;
        readonly Func<string, bool> _hasSet;
        readonly Dictionary<string, Polygon> _faces = new Dictionary<string, Polygon>();
        bool _ready;

        /// <param name="angle">turn of the views in plan for "limits from the section box" off/on</param>
        /// <param name="hasSet">views with this name were made earlier for the same objects (they are updated)</param>
        /// <param name="box">the open 3D view has a section box; <paramref name="boxOnly"/>: nothing else was selected, so the box is the only limit</param>
        public NodeViewsWindow(NodeViewOptions o, Func<bool, double> angle, bool hasColumn, Func<string, string> nameProblem, Func<string, bool> hasSet, bool box, bool boxOnly, List<Autodesk.Revit.DB.DimensionType> dimTypes, Autodesk.Revit.DB.ElementId dimDefault)
        {
            Options = o; _nameProblem = nameProblem; _hasSet = hasSet; _angle = angle; _hasColumn = hasColumn;
            Look.OwnByRevit(this);
            Title = Lang.T("Node views"); FontFamily = Look.Font; Width = 460; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var root = new StackPanel { Margin = new Thickness(14) };
            TextBlock Head(string s) => new TextBlock { Text = Lang.T(s), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) };

            var h0 = Head("Node name"); h0.Margin = new Thickness(0, 0, 0, 4); root.Children.Add(h0);
            _name.Text = o.Name; _name.TextChanged += (s, e) => Check(); root.Children.Add(_name);

            root.Children.Add(Head("Views (sides of the Revit ViewCube)"));
            var row = new DockPanel();
            var cube = Cube(); cube.Margin = new Thickness(0, 0, 18, 0); DockPanel.SetDock(cube, Dock.Left); row.Children.Add(cube);
            var g = new Grid { VerticalAlignment = VerticalAlignment.Center };
            g.ColumnDefinitions.Add(new ColumnDefinition()); g.ColumnDefinitions.Add(new ColumnDefinition());
            CheckBox Box(string text, bool on, int r, int c)
            {
                while (g.RowDefinitions.Count <= r) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var b = new CheckBox { Content = text, IsChecked = on, Margin = new Thickness(0, 4, 8, 4) };
                b.Checked += (s, e) => Check(); b.Unchecked += (s, e) => Check();
                Grid.SetRow(b, r); Grid.SetColumn(b, c); g.Children.Add(b); return b;
            }
            int k = 0;
            foreach (var pair in new[] { ("Front", "Back"), ("Right", "Left"), ("Top", "Bottom") })
            {
                _sides[pair.Item1] = Box(pair.Item1, o.Sides.Contains(pair.Item1), k, 0);
                _sides[pair.Item2] = Box(pair.Item2, o.Sides.Contains(pair.Item2), k++, 1);
            }
            _v3d = Box("3D", o.View3D, k, 0);
            row.Children.Add(g); root.Children.Add(row);

            _box = new CheckBox { IsChecked = box && (o.UseBox || boxOnly), IsEnabled = !boxOnly, Margin = new Thickness(0, 8, 0, 0),
                Content = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = Lang.T("Take the limits from the section box of the 3D view") + (boxOnly ? " (" + Lang.T("nothing else is selected") + ")" : "") },
                Visibility = box ? Visibility.Visible : Visibility.Collapsed };
            _box.Checked += (s, e) => Check(); _box.Unchecked += (s, e) => Check();
            root.Children.Add(_box);
            _rot = new CheckBox { IsChecked = o.Rotate, Margin = new Thickness(0, 8, 0, 0), Content = _rotText };
            _rot.Checked += (s, e) => Check(); _rot.Unchecked += (s, e) => Check();
            root.Children.Add(_rot);

            root.Children.Add(Head("View scale"));
            var sc = new WrapPanel();
            foreach (var n in Scales)
            {
                var r = new RadioButton { Content = "1:" + n, IsChecked = o.Scale == n, GroupName = "scale", Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
                r.Checked += (s, e) => Check(); _scales.Add(r); sc.Children.Add(r);
            }
            var own = new RadioButton { Content = Lang.T("Other scale") + " 1:", IsChecked = !Scales.Contains(o.Scale), GroupName = "scale", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) };
            own.Checked += (s, e) => Check(); _scales.Add(own); sc.Children.Add(own);
            _own.Text = Scales.Contains(o.Scale) ? "" : o.Scale.ToString();
            _own.GotKeyboardFocus += (s, e) => own.IsChecked = true; _own.TextChanged += (s, e) => Check();
            sc.Children.Add(_own); root.Children.Add(sc);

            _dims = new CheckBox { IsChecked = o.Dims && dimTypes.Count > 0, IsEnabled = dimTypes.Count > 0, Margin = new Thickness(0, 14, 0, 0), Content = Lang.T("Dimensions: bolts, plates, gap"),
                ToolTip = Lang.T("They stand outside the picture. In crowded nodes move some of them by hand; your own dimensions stay when the views are updated.") };
            _dimType = new ComboBox { ItemsSource = dimTypes, DisplayMemberPath = "Name", Margin = new Thickness(18, 6, 0, 0), SelectedItem = dimTypes.FirstOrDefault(t => t.Id == o.DimType) ?? dimTypes.FirstOrDefault(t => t.Id == dimDefault) ?? dimTypes.FirstOrDefault() };
            _dims.Checked += (s, e) => Check(); _dims.Unchecked += (s, e) => Check(); _dimType.SelectionChanged += (s, e) => Check();
            root.Children.Add(_dims); root.Children.Add(_dimType);

            root.Children.Add(_msg);
            var bp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
            _ok = new Button { Padding = new Thickness(18, 4, 18, 4), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            _ok.Click += (s, e) => { if (Check()) DialogResult = true; };
            bp.Children.Add(_ok); bp.Children.Add(new Button { Content = Lang.T("Cancel"), Padding = new Thickness(12, 4, 12, 4), IsCancel = true });
            root.Children.Add(bp);
            Content = root;
            _ready = true; Check();
            Loaded += (s, e) => { _name.Focus(); _name.SelectAll(); };
        }

        int ScaleValue()
        {
            int i = _scales.FindIndex(r => r.IsChecked == true);
            if (i >= 0 && i < Scales.Length) return Scales[i];
            return int.TryParse(_own.Text.Trim(), out var n) && n >= 1 && n <= 1000 ? n : 0;
        }

        /// <summary>Reads the window into Options; shows what will be made or what is wrong.</summary>
        bool Check()
        {
            if (!_ready) return false;
            Options.Name = _name.Text.Trim(); Options.Scale = ScaleValue(); Options.View3D = _v3d.IsChecked == true;
            Options.UseBox = _box.Visibility == Visibility.Visible && _box.IsChecked == true;
            Options.Dims = _dims.IsChecked == true; Options.DimType = (_dimType.SelectedItem as Autodesk.Revit.DB.DimensionType)?.Id; _dimType.IsEnabled = Options.Dims;
            double a = _angle(Options.UseBox);
            _rot.Visibility = Math.Abs(a) < 0.1 ? Visibility.Collapsed : Visibility.Visible;
            Options.Rotate = _rot.Visibility == Visibility.Visible && _rot.IsChecked == true;
            _rotText.Text = Lang.T(Options.UseBox ? "Turn the views like the section box" : _hasColumn ? "Turn the views to the column" : "Turn the views to the objects") + " (" + U.F(Math.Round(a, 1)) + "°)";
            Options.Sides = NodeViews.AllSides.Where(s => _sides[s].IsChecked == true).ToList();
            foreach (var f in _faces) f.Value.Fill = new SolidColorBrush(Options.Sides.Contains(f.Key) ? Color.FromRgb(0xf3, 0xb9, 0xbd) : Color.FromRgb(0xf2, 0xf4, 0xf7));
            string err = _nameProblem(Options.Name) ?? (Options.Scale == 0 ? "Type a scale from 1 to 1000." : Options.Sides.Count == 0 && !Options.View3D ? "Tick at least one view." : null);
            bool update = err == null && _hasSet(Options.Name);
            _ok.IsEnabled = err == null; _ok.Content = Lang.T(update ? "Update views" : "Create views");
            _msg.Text = err != null ? Lang.T(err) : update ? Lang.T("Views with this name were made for these objects before: they are updated. Type another name to make a new set.")
                : Lang.T("View names") + ": " + string.Join(", ", Options.Sides.Select((s, i) => Options.Name + " " + (char)('A' + i)).Concat(Options.View3D ? new[] { Options.Name + " 3D" } : new string[0]));
            _msg.Foreground = err != null ? Look.For(Severity.Error) : Brushes.DimGray;
            return err == null;
        }

        /// <summary>Small ViewCube seen from its Front–Right–Top corner; ticked sides are coloured.</summary>
        FrameworkElement Cube()
        {
            var c = new Canvas { Width = 130, Height = 124 };
            // corners: front face lower left (6,44); x to the right, y down, depth up-right
            Point P(double x, double y, double d) => new Point(6 + x * 80 + d * 36, 38 + y * 80 - d * 32);
            void Face(string side, Point a, Point b, Point e, Point f)
            {
                // a = left top, b = right top, e = right bottom, f = left bottom of the text on the face
                var p = new Polygon { Points = new PointCollection { a, b, e, f }, Stroke = new SolidColorBrush(Color.FromRgb(0x5b, 0x6b, 0x7d)), StrokeThickness = 1.2, StrokeLineJoin = PenLineJoin.Round };
                _faces[side] = p; c.Children.Add(p);
                // the text lies in the face: unit square → parallelogram
                var t = new TextBlock { Text = side.ToUpperInvariant(), FontSize = 15, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Color.FromRgb(0x1f, 0x2d, 0x3d)), Width = 80, Height = 80, TextAlignment = TextAlignment.Center, Padding = new Thickness(0, 29, 0, 0), IsHitTestVisible = false };
                t.RenderTransform = new MatrixTransform((b.X - a.X) / 80, (b.Y - a.Y) / 80, (f.X - a.X) / 80, (f.Y - a.Y) / 80, a.X, a.Y);
                c.Children.Add(t);
                p.Cursor = System.Windows.Input.Cursors.Hand;
                p.MouseLeftButtonUp += (s, ev) => _sides[side].IsChecked = _sides[side].IsChecked != true;
            }
            Face("Front", P(0, 0, 0), P(1, 0, 0), P(1, 1, 0), P(0, 1, 0));
            Face("Right", P(1, 0, 0), P(1, 0, 1), P(1, 1, 1), P(1, 1, 0));
            Face("Top", P(0, 0, 1), P(1, 0, 1), P(1, 0, 0), P(0, 0, 0));
            return c;
        }
    }
}
