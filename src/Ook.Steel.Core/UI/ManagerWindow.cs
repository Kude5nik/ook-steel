using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ook.Steel.Core.UI
{
    /// <summary>One line of the Connection Manager tree: a template of a subtype, the subtype's connections without a template,
    /// or the connections whose member was deleted.</summary>
    public class MgrRow
    {
        public string Kind;          // subtype
        public string Template;      // template name, null = connections without a template
        public bool Orphans;         // connections with a deleted member
        public int Count;
        public string Label;
        public bool IsTemplate => Template != null;
    }

    public class MgrGroup { public string Title; public List<MgrRow> Rows = new List<MgrRow>(); }

    /// <summary>Connection Manager: subtype → template → count; actions on the selected line.</summary>
    public class ManagerWindow : Window
    {
        readonly Func<List<MgrGroup>> _load;
        readonly Func<string, MgrRow, bool, bool> _act;   // action, row, only selected in model → close window
        readonly TreeView _tree = new TreeView { MinWidth = 330 };
        readonly TextBlock _info = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10), Width = 230 };
        readonly Dictionary<string, Button> _btn = new Dictionary<string, Button>();
        readonly CheckBox _onlySel; readonly Func<int> _selected; readonly Func<List<ScheduleOffer>> _schedules, _dims;

        public ManagerWindow(Func<List<MgrGroup>> load, Func<int> selectedInModel, int connections, bool checkShown, Func<string, MgrRow, bool, bool> act, Func<List<ScheduleOffer>> schedules, Func<List<ScheduleOffer>> dims)
        {
            _load = load; _act = act; _selected = selectedInModel; int picked = _selected();
            Look.OwnByRevit(this);
            Title = Lang.T("Connection Templates"); FontFamily = Look.Font; Width = 780; Height = 580;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            var root = new DockPanel { Margin = new Thickness(12) };
            var bottom = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(bottom, Dock.Bottom);
            var close = new Button { Content = Lang.T("Close"), Padding = new Thickness(14, 4, 14, 4), IsCancel = true };
            close.Click += (s, e) => DialogResult = false;
            DockPanel.SetDock(close, Dock.Right);
            bottom.Children.Add(close);
            var files = new StackPanel { Orientation = Orientation.Horizontal };
            files.Children.Add(Btn("catalog", "All connection types…", false));
            files.Children.Add(Btn("export", "Export templates…", false));
            files.Children.Add(Btn("import", "Import templates…", false));
            bottom.Children.Add(files);
            root.Children.Add(bottom);

            _schedules = schedules; _dims = dims; var check = CheckBar(connections, checkShown); DockPanel.SetDock(check, Dock.Top); root.Children.Add(check);

            _onlySel = new CheckBox
            {
                Content = OnlyText(picked),
                IsChecked = picked > 0, Visibility = picked > 0 ? Visibility.Visible : Visibility.Collapsed,
                Margin = new Thickness(0, 0, 0, 8)
            };
            _onlySel.Checked += (s, e) => Update(); _onlySel.Unchecked += (s, e) => Update();
            DockPanel.SetDock(_onlySel, Dock.Top);
            root.Children.Add(_onlySel);

            var right = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
            right.Children.Add(_info);
            right.Children.Add(Btn("select", "Select in model"));
            right.Children.Add(Btn("edit", "Edit template…"));
            right.Children.Add(Btn("replace", "Replace with…"));
            right.Children.Add(Btn("detach", "Detach from template"));
            right.Children.Add(Btn("rename", "Rename template…"));
            right.Children.Add(Btn("delete", "Delete template"));
            right.Children.Add(Btn("remove", "Delete connections…"));
            DockPanel.SetDock(right, Dock.Right);
            root.Children.Add(right);
            root.Children.Add(_tree);
            Content = root;

            _tree.SelectedItemChanged += (s, e) => Update();
            Fill(null);
        }

        /// <summary>The check of all connections (it was a ribbon button before, Pavel 2026-12-23): a large button with a traffic light, and beside it, while
        /// the view shows the colours, the button that removes them.</summary>
        FrameworkElement CheckBar(int connections, bool shown)
        {
            var bar = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            var light = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0x33, 0x38, 0x3e)), Margin = new Thickness(0, 0, 12, 0) };
            foreach (var c in new[] { Color.FromRgb(214, 64, 52), Color.FromRgb(232, 186, 40), Color.FromRgb(96, 170, 96) })
                light.Children.Add(new System.Windows.Shapes.Ellipse { Width = 11, Height = 11, Margin = new Thickness(4, 2.5, 4, 2.5), Fill = new SolidColorBrush(c) });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = Lang.T(shown ? "Check all connections again" : "Check all connections"), FontSize = 15, FontWeight = FontWeights.SemiBold });
            text.Children.Add(new TextBlock { Text = Lang.T("Colours them in the open view: green, yellow, red"), FontSize = 11, Foreground = Brushes.DimGray });
            var inside = new StackPanel { Orientation = Orientation.Horizontal }; inside.Children.Add(light); inside.Children.Add(text);
            var b = Btn("check", "", false); b.Content = inside; b.Padding = new Thickness(10, 6, 16, 6); b.IsEnabled = connections > 0; bar.Children.Add(b);
            if (shown)
            {
                var off = Btn("uncheck", "Switch off the check colours", false); off.VerticalContentAlignment = VerticalAlignment.Center; off.Padding = new Thickness(14, 4, 14, 4); bar.Children.Add(off);
            }
            var add = new Button { Content = Lang.T("Add schedule") + " ▾", Padding = new Thickness(14, 4, 14, 4), HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center, IsEnabled = connections > 0,
                ToolTip = Lang.T("Schedules of bolts, plates, angles and welds. The menu shows what your own schedules already list.") };
            add.Click += (s, e) => Menu(add, _schedules, "schedule:");
            var two = new System.Windows.Controls.Primitives.UniformGrid { Columns = 1 }; bar.Children.Add(two); two.Children.Add(add); add.Margin = new Thickness(0, 0, 0, 4);
            var dim = new Button { Content = Lang.T("Add dimensions") + " ▾", Padding = new Thickness(14, 4, 14, 4), HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = Lang.T("Bolts, plates and gaps in the open view made with Node Views. Choose the dimension type.") + " " + Lang.T("They stand outside the picture. In crowded nodes move some of them by hand; your own dimensions stay when the views are updated.") };
            dim.Click += (s, e) => Menu(dim, _dims, "dims:");
            two.Children.Add(dim);
            return bar;
        }

        static string OnlyText(int n) => Lang.T("Only connections selected in the model") + " (" + n + ")";
        bool Only => _onlySel.IsChecked == true && _onlySel.Visibility == Visibility.Visible;

        void Menu(Button at, Func<List<ScheduleOffer>> load, string prefix)
        {
            List<ScheduleOffer> offers;
            try { offers = load(); } catch (Exception ex) { if (!(ex is OokException)) Log.Write("Menu " + prefix + " " + ex); Msg.Info(Lang.T(ex.Message), null, this); return; }
            var menu = new ContextMenu { PlacementTarget = at, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
            foreach (var o in offers)
            {
                if (o == offers[offers.Count - 1]) menu.Items.Add(new Separator());
                var item = new MenuItem { Header = new TextBlock { Text = o.Label }, IsEnabled = o.Enabled }; string key = prefix + o.Key;
                item.Click += (s, e) => Do(key); menu.Items.Add(item);
            }
            menu.IsOpen = true;
        }

        void Do(string key)
        {
            var row = (_tree.SelectedItem as TreeViewItem)?.Tag as MgrRow;
            bool closeIt;
            try { closeIt = _act(key, row, Only); }
            catch (Exception ex) { if (!(ex is OokException)) Log.Write(ex.ToString()); Msg.Info(Lang.T(ex.Message), null, this); return; }
            if (closeIt) { DialogResult = true; return; }
            Look.KeepModal(this);
            int n = _selected(); _onlySel.Content = OnlyText(n); // selected connections may have been deleted
            if (n == 0) { _onlySel.IsChecked = false; _onlySel.Visibility = Visibility.Collapsed; }
            Fill(row);
        }

        Button Btn(string key, string text, bool stack = true)
        {
            var b = new Button { Content = Lang.T(text), Padding = new Thickness(10, 4, 10, 4), Margin = stack ? new Thickness(0, 0, 0, 6) : new Thickness(0, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Left };
            b.Click += (s, e) => Do(key);
            _btn[key] = b;
            return b;
        }

        /// <summary>Reloads the tree and keeps the same line selected if it still exists.</summary>
        void Fill(MgrRow keep)
        {
            _tree.Items.Clear();
            TreeViewItem select = null;
            foreach (var g in _load())
            {
                var gi = new TreeViewItem { Header = g.Title + "   (" + g.Rows.Sum(r => r.Count) + ")", IsExpanded = true, FontWeight = FontWeights.SemiBold };
                foreach (var r in g.Rows)
                {
                    var ri = new TreeViewItem { Header = r.Label + "   (" + r.Count + ")", Tag = r, FontWeight = FontWeights.Normal };
                    if (r.Orphans) ri.Foreground = new SolidColorBrush(Color.FromRgb(0xb0, 0x30, 0x30));
                    gi.Items.Add(ri);
                    if (keep != null && r.Kind == keep.Kind && r.Template == keep.Template && r.Orphans == keep.Orphans) select = ri;
                }
                _tree.Items.Add(gi);
            }
            if (_tree.Items.Count == 0) _tree.Items.Add(new TreeViewItem { Header = Lang.T("There are no Ook connections or templates in this model."), IsEnabled = false });
            if (select != null) select.IsSelected = true;
            Update();
        }

        void Update()
        {
            var r = (_tree.SelectedItem as TreeViewItem)?.Tag as MgrRow;
            bool any = r != null && r.Count > 0;
            _btn["select"].IsEnabled = any;
            _btn["edit"].IsEnabled = r != null && r.IsTemplate && r.Count > 0;
            _btn["replace"].IsEnabled = any && !r.Orphans;
            _btn["detach"].IsEnabled = any && r.IsTemplate;
            _btn["rename"].IsEnabled = r != null && r.IsTemplate;
            _btn["delete"].IsEnabled = r != null && r.IsTemplate && r.Count == 0;
            _btn["remove"].IsEnabled = any || r == null && Only;   // no line picked: all connections selected in the model
            foreach (var k in new[] { "select", "edit", "replace", "detach", "rename", "delete" })
                _btn[k].Visibility = r != null && r.Orphans && k != "select" ? Visibility.Collapsed : Visibility.Visible;
            _info.Text = r == null && Only ? Lang.T("Select a line on the left, or delete all connections selected in the model.")
                : r == null ? Lang.T("Select a line on the left.")
                : r.Orphans ? Lang.T("A beam or column of these connections was deleted. Their plates, bolts and welds are still in the model.")
                : r.IsTemplate ? (r.Count == 0 ? Lang.T("No connection uses this template yet. It is offered when you place a connection.") : Lang.T("Edit the template to rebuild all its connections at once."))
                : Lang.T("Connections without a template. Each one is edited on its own (Edit Connection).");
        }
    }

    /// <summary>Simple list choice dialog.</summary>
    public static class Pick
    {
        public static int One(Window owner, string title, string label, IList<string> options)
        {
            var w = new Window { Title = title, Owner = owner, Width = 520, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = Look.Font };
            var sp = new StackPanel { Margin = new Thickness(12) };
            sp.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap });
            var lb = new ListBox { Height = 300, ItemsSource = options };
            if (options.Count > 0) lb.SelectedIndex = 0;
            sp.Children.Add(lb);
            var bp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = Lang.T("Cancel"), Width = 80, IsCancel = true };
            ok.Click += (s, e) => w.DialogResult = lb.SelectedIndex >= 0;
            lb.MouseDoubleClick += (s, e) => { if (lb.SelectedIndex >= 0) w.DialogResult = true; };
            bp.Children.Add(ok); bp.Children.Add(cancel); sp.Children.Add(bp);
            w.Content = sp;
            return w.ShowDialog() == true ? lb.SelectedIndex : -1;
        }
    }
}
