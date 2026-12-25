using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ook.Steel.Core.UI
{
    /// <summary>
    /// "All connection types" (Pavel 2026-12-22): every subtype of every category with its picture, without picking members, one tab per
    /// category (Beam to Column now; beam to beam, bracing… later). Each card says how many such connections the model has and can select them.
    /// Two switches (Pavel 2026-12-25) show all of them at the middle or at the top of the column, with a level beam, one at an angle in plan, rising or falling.
    /// </summary>
    public class CatalogWindow : Window
    {
        /// <summary>Kind whose connections the user wants selected in the model, or null.</summary>
        public string SelectKind { get; private set; }
        const double CardW = 268;
        /// <summary>Tab titles of the categories (the part of the kind before the dot).</summary>
        static readonly Dictionary<string, string> Categories = new Dictionary<string, string> { ["BeamColumn"] = "Beam to Column" };

        public CatalogWindow(Window owner, IDictionary<string, int> inModel)
        {
            if (owner != null) { Owner = owner; WindowStartupLocation = WindowStartupLocation.CenterOwner; } else { Look.OwnByRevit(this); WindowStartupLocation = WindowStartupLocation.CenterScreen; }
            Look.FitScreen(this);
            Title = Lang.T("All connection types"); FontFamily = Look.Font; ResizeMode = ResizeMode.CanResize;
            var wa = SystemParameters.WorkArea;
            MinWidth = Math.Min(2 * CardW + 60, wa.Width - 16); MinHeight = 360;
            Width = Math.Max(MinWidth, Math.Min(3 * CardW + 104, wa.Width - 16)); Height = Math.Max(MinHeight, Math.Min(800, wa.Height - 16));
            var tabs = new TabControl { Margin = new Thickness(8) };
            var cards = new List<(IConnectionType t, Border card, Border picture, TextBlock note)>();
            var groups = Registry.Types.Values.GroupBy(t => t.Kind.Split('.')[0]).Select(g => (title: Lang.T(Categories.TryGetValue(g.Key, out var title) ? title : g.Key), types: g.ToList())).ToList();
            if (Registry.CommonNodes.Count > 0) groups.Add((Lang.T("Nodes for several beams"), Registry.CommonNodes.Cast<IConnectionType>().ToList()));
            foreach (var (name, g) in groups)
            {
                var wrap = new WrapPanel { Margin = new Thickness(8) };
                foreach (var t in g)
                {
                    inModel.TryGetValue(t.Kind, out var n);
                    var sp = new StackPanel { Width = 240 };
                    var picture = new Border(); var note = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0) }; bool common = t is CommonNode;
                    sp.Children.Add(picture); sp.Children.Add(note);
                    sp.Children.Add(new TextBlock { Text = (Registry.Code(t.Kind) is string code ? code + " · " : "") + Lang.T(t.Title), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap });
                    sp.Children.Add(Look.Joint(Registry.IsRigid(t)));
                    sp.Children.Add(new TextBlock { Text = Lang.T(t.Description), Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, FontSize = 11 });
                    if (!common && Registry.SlopeText(t.Kind, null) is string slope)
                        sp.Children.Add(new TextBlock { Text = Lang.T(slope), Foreground = Brushes.Black, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) });
                    if (Registry.Limits.TryGetValue(t.Kind, out var limit))
                        sp.Children.Add(new TextBlock { Text = Lang.T(limit), Foreground = Brushes.Black, TextWrapping = TextWrapping.Wrap, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) });
                    if (t is IMemberViews mv && mv.ChannelBeams)
                        sp.Children.Add(new TextBlock { Text = Lang.T("Also for channel beams"), Foreground = Brushes.DimGray, FontSize = 11, FontStyle = FontStyles.Italic, Margin = new Thickness(0, 2, 0, 0) });
                    var row = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
                    row.Children.Add(new TextBlock { Text = Lang.T("In the model") + ": " + n, FontSize = 12, VerticalAlignment = VerticalAlignment.Center,
                        Foreground = n > 0 ? new SolidColorBrush(Color.FromRgb(0x2a, 0x7a, 0x3a)) : Brushes.DimGray, FontWeight = n > 0 ? FontWeights.SemiBold : FontWeights.Normal });
                    if (n > 0)
                    {
                        var sel = new Button { Content = Lang.T("Select in model"), Padding = new Thickness(8, 2, 8, 2), HorizontalAlignment = HorizontalAlignment.Right, Tag = t.Kind };
                        sel.Click += (s, e) => { SelectKind = (string)((Button)s).Tag; DialogResult = true; };
                        row.Children.Add(sel);
                    }
                    if (!common) sp.Children.Add(row);   // the parts of a common node are counted with their own types
                    var card = new Border { Child = sp, Margin = new Thickness(6), Padding = new Thickness(8), Background = Brushes.White, BorderBrush = new SolidColorBrush(Color.FromRgb(0xc8, 0xcd, 0xd5)), BorderThickness = new Thickness(1) };
                    cards.Add((t, card, picture, note)); wrap.Children.Add(card);
                }
                int total = g.Sum(t => inModel.TryGetValue(t.Kind, out var c) ? c : 0);
                tabs.Items.Add(new TabItem
                {
                    Header = name + " (" + g.Count + ")",
                    Content = new ScrollViewer { Content = wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled }
                });
            }
            var root = new DockPanel();
            var close = new Button { Content = Lang.T("Close"), Padding = new Thickness(14, 4, 14, 4), IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(8, 0, 12, 10) };
            DockPanel.SetDock(close, Dock.Bottom); root.Children.Add(close);
            // all, pinned or rigid, as on the cards of the beam (Pavel 2026-12-24)
            var bar = new WrapPanel { Margin = new Thickness(16, 10, 12, 0) }; var filters = new List<System.Windows.Controls.Primitives.ToggleButton>();
            foreach (var (text, value) in new[] { ("All types", (bool?)null), ("Pinned", false), ("Rigid", true) })
            {
                var tb = new System.Windows.Controls.Primitives.ToggleButton { Content = Lang.T(text) + " (" + cards.Count(c => value == null || Registry.IsRigid(c.t) == value) + ")", IsChecked = value == null,
                    Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 4, 0), Focusable = false };
                tb.Click += (s, e) =>
                {
                    foreach (var o in filters) o.IsChecked = o == tb;
                    foreach (var c in cards) c.card.Visibility = value == null || Registry.IsRigid(c.t) == value ? Visibility.Visible : Visibility.Collapsed;
                };
                filters.Add(tb); bar.Children.Add(tb);
            }
            DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);

            // the position of all the pictures
            bool top = false; int way = 0;
            void Draw()
            {
                foreach (var c in cards)
                {
                    (Sketch card, string no, string note) s = (null, null, null);
                    try { if (Registry.Sample != null) s = Registry.Sample(c.t.Kind, top, way); } catch (Exception ex) { Log.Write($"Card {c.t.Kind}: {ex.Message}"); }
                    c.picture.Child = (s.card ?? Registry.Picture(c.t)).ToElement(240); c.picture.Opacity = s.no == null ? 1 : 0.25;
                    c.note.Text = Lang.T(s.no ?? s.note ?? ""); c.note.Foreground = s.no != null ? Brushes.Firebrick : Brushes.DimGray; c.note.Visibility = c.note.Text == "" ? Visibility.Collapsed : Visibility.Visible;
                }
            }
            void Switch(WrapPanel to, string label, string[] texts, Action<int> set)
            {
                to.Children.Add(new TextBlock { Text = Lang.T(label) + ":", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) }); var all = new List<System.Windows.Controls.Primitives.ToggleButton>();
                for (int i = 0; i < texts.Length; i++)
                {
                    int me = i; var tb = new System.Windows.Controls.Primitives.ToggleButton { Content = Lang.T(texts[i]), IsChecked = i == 0, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, i == texts.Length - 1 ? 24 : 4, 4), Focusable = false };
                    tb.Click += (s, e) => { foreach (var o in all) o.IsChecked = o == tb; set(me); Draw(); };
                    all.Add(tb); to.Children.Add(tb);
                }
            }
            if (Registry.Sample != null)
            {
                var place = new WrapPanel { Margin = new Thickness(16, 8, 12, 0) };
                Switch(place, "Place", new[] { "Middle of the column", "Column top" }, i => top = i == 1);
                Switch(place, "Beam", new[] { "Level", "At an angle in plan", "Rising from the column", "Falling from the column" }, i => way = i);
                DockPanel.SetDock(place, Dock.Top); root.Children.Add(place);
            }
            Shown = (t, w) => { top = t; way = w; Draw(); };
            Draw(); root.Children.Add(tabs);
            Content = root;
        }
        /// <summary>For the test pictures: sets the position.</summary>
        internal Action<bool, int> Shown;
    }
}
