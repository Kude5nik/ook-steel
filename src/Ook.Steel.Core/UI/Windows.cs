using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Ook.Steel.Core.Storage;

namespace Ook.Steel.Core.UI
{
    public static class Look
    {
        /// <summary>Revit's main window (from UIApplication). Process.MainWindowHandle can point to another top-level window, e.g. a pyRevit output window, which hid our dialogs.</summary>
        public static IntPtr RevitHwnd;
        static IntPtr Main() => RevitHwnd != IntPtr.Zero ? RevitHwnd : System.Diagnostics.Process.GetCurrentProcess().MainWindowHandle;
        public static readonly FontFamily Font = new FontFamily("Segoe UI");
        public static Brush For(Severity l) => l == Severity.Error ? new SolidColorBrush(Color.FromRgb(0xc1, 0x12, 0x1f))
            : l == Severity.Warning ? new SolidColorBrush(Color.FromRgb(0xb3, 0x6b, 0x00))
            : l == Severity.Info ? Brushes.DimGray : new SolidColorBrush(Color.FromRgb(0x1b, 0x7a, 0x3a));
        /// <summary>Keeps plugin windows above Revit (a Revit TaskDialog closing must not drop them behind the main window).</summary>
        public static void OwnByRevit(Window w)
        {
            try { var h = Main(); if (h != IntPtr.Zero) new System.Windows.Interop.WindowInteropHelper(w).Owner = h; }
            catch { }
            FitScreen(w); NeverMinimized(w);
        }
        const int Style = -16, MinimizeBox = 0x20000;
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr hWnd, int index);
        [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SetWindowLongW")] static extern int SetWindowLong(IntPtr hWnd, int index, int value);
        /// <summary>Revit waits while a plugin window is open: a window that is out of sight looks like a hung Revit (Pavel 2026-12-25). No minimize button, and
        /// whatever minimizes it all the same brings it back.</summary>
        static void NeverMinimized(Window w)
        {
            void Strip() { try { var h = new System.Windows.Interop.WindowInteropHelper(w).Handle; if (h != IntPtr.Zero) SetWindowLong(h, Style, GetWindowLong(h, Style) & ~MinimizeBox); } catch (Exception ex) { Log.Write("Minimize button: " + ex.Message); } }
            w.SourceInitialized += (s, e) => Strip();
            w.StateChanged += (s, e) => { if (w.WindowState == WindowState.Minimized) w.Dispatcher.BeginInvoke(new Action(() => { w.WindowState = WindowState.Normal; w.Activate(); })); };
        }
        /// <summary>Never larger than the screen work area (small laptop screens at 125-150 % scaling); content scrolls instead.</summary>
        public static void FitScreen(Window w)
        {
            var a = SystemParameters.WorkArea;
            w.MaxWidth = Math.Max(400, a.Width - 16); w.MaxHeight = Math.Max(300, a.Height - 16);
        }
        /// <summary>A Revit TaskDialog re-enables the Revit window when it closes, even under our modal window; disable it again.</summary>
        public static void KeepModal(Window w)
        {
            try { var h = Main(); if (h != IntPtr.Zero) EnableWindow(h, false); w.Activate(); }
            catch { }
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool EnableWindow(IntPtr hWnd, bool enable);
        /// <summary>Label of a connection card: pinned (teal) or rigid (violet), colours that no status or part uses.</summary>
        public static UIElement Joint(bool rigid) => new Border
        {
            Background = new SolidColorBrush(rigid ? Color.FromRgb(0x6a, 0x3d, 0x9a) : Color.FromRgb(0x00, 0x6d, 0x77)), CornerRadius = new CornerRadius(3), Padding = new Thickness(7, 1, 7, 2),
            Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock { Text = Lang.T(rigid ? "Rigid" : "Pinned"), Foreground = Brushes.White, FontWeight = FontWeights.SemiBold, FontSize = 12 }
        };
        /// <summary>A failed check in two lines: kind and what has happened, then the numbers. built: a connection that stands in the model already, "cannot be built" would be wrong there.</summary>
        public static StackPanel Said(Check c, bool built = false)
        {
            var m = Plain.Of(c); var (head, detail) = Plain.Say(c.Text); var sp = new StackPanel();
            var t = new TextBlock { Foreground = For(c.Level), TextWrapping = TextWrapping.Wrap };
            t.Inlines.Add(new System.Windows.Documents.Run(Plain.Mark(m) + "  " + Lang.T(built && m == Meaning.Build ? "Error" : Plain.Word(m)) + ": ") { FontWeight = FontWeights.SemiBold }); t.Inlines.Add(new System.Windows.Documents.Run(head)); sp.Children.Add(t);
            if (detail != null) sp.Children.Add(new TextBlock { Text = detail, Foreground = Brushes.DimGray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(18, 0, 0, 0) });
            return sp;
        }
        public static string Mark(Severity l) => l == Severity.Error ? "✖" : l == Severity.Warning ? "▲" : l == Severity.Info ? "•" : "✔";
    }

    /// <summary>The subtype used last in each category, kept between Revit sessions (per Windows user).</summary>
    static class LastSubtype
    {
        static string PathName => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ook", "SteelConnections", "last-subtypes.txt");
        static string Category(string kind) => kind.Split('.')[0];
        static List<string> Read()
        {
            try { return System.IO.File.Exists(PathName) ? System.IO.File.ReadAllLines(PathName).Where(l => l.Trim().Length > 0).ToList() : new List<string>(); }
            catch (Exception ex) { Log.Write("Last subtype: " + ex.Message); return new List<string>(); }
        }
        /// <summary>Window pictures (UiShots): this subtype is shown as the last one instead of the stored choice.</summary>
        public static string Preview;
        public static bool Is(string kind) => Preview != null ? kind == Preview : Read().Contains(kind);
        public static void Set(string kind)
        {
            try
            {
                var l = Read().Where(k => Category(k) != Category(kind)).ToList(); l.Add(kind);
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PathName));
                System.IO.File.WriteAllLines(PathName, l);
            }
            catch (Exception ex) { Log.Write("Last subtype: " + ex.Message); }
        }
    }

    /// <summary>A node type of the project that suits the selected members (first row of the window).</summary>
    public class ReadyCard { public string Name, Sizes, Title, Count, Places, Why, Note; public bool ByHand; public Func<Sketch> Picture; public object Tag; }

    /// <summary>Step 1: pick a connection subtype from preview pictures.</summary>
    public class SubtypeWindow : Window
    {
        public IConnectionType Selected { get; private set; }
        /// <summary>A type of the project was chosen instead: it is placed at once, without the sizes window.</summary>
        public object Ready { get; private set; }
        /// <summary>Card width with its margin and padding (picture 240 + 2·8 + 2·6).</summary>
        const double CardW = 268;
        static double _lastW, _lastH;
        /// <summary>Olive (Pavel 2026-12-23).</summary>
        static readonly Brush BestBrush = new SolidColorBrush(Color.FromRgb(0x6b, 0x73, 0x2e));
        static readonly Brush LastBrush = new SolidColorBrush(Color.FromRgb(0x0b, 0x4a, 0x85));

        /// <summary>"Already in the project" (Pavel 2026-12-24): types of nodes with the same sections, above the recommended ones. The first four are shown,
        /// the rest on demand, so that the row does not push the others away.</summary>
        UIElement ReadyRow(IList<ReadyCard> ready)
        {
            const int First = 4;
            var part = new StackPanel(); var wrap = new WrapPanel { Margin = new Thickness(6, 0, 6, 0) }; var rest = new List<UIElement>();
            part.Children.Add(new TextBlock { Text = Lang.T("Already in the project") + " (" + ready.Count + ")", FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(14, 10, 12, 0) });
            part.Children.Add(new TextBlock { Text = Lang.T("Placed at once with the same sizes, without the sizes window."), Foreground = Brushes.Gray, FontSize = 11, Margin = new Thickness(14, 0, 12, 4) });
            foreach (var c in ready)
            {
                var sp = new StackPanel(); sp.Children.Add(c.Picture().ToElement(240));
                sp.Children.Add(new TextBlock { Text = c.Name, FontWeight = FontWeights.Bold, FontSize = 15, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, Width = 240 });
                sp.Children.Add(new TextBlock { Text = c.Title, TextWrapping = TextWrapping.Wrap, Width = 240 });
                sp.Children.Add(new TextBlock { Text = c.Count + (c.Places == null ? "" : " · " + c.Places), Foreground = LastBrush, FontWeight = FontWeights.SemiBold, FontSize = 12, Width = 240, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
                if (!string.IsNullOrEmpty(c.Sizes)) sp.Children.Add(new TextBlock { Text = c.Sizes, FontSize = 12, Width = 240, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
                if (c.ByHand) sp.Children.Add(new TextBlock { Text = Lang.T("Corrected by hand"), Foreground = new SolidColorBrush(Color.FromRgb(0xa8, 0x5a, 0x00)), FontSize = 11, Width = 240, Margin = new Thickness(0, 4, 0, 0) });
                if (c.Note != null) sp.Children.Add(new TextBlock { Text = Plain.Mark(Meaning.Norm) + " " + Lang.T(Plain.Word(Meaning.Norm)) + ": " + c.Note, Foreground = Look.For(Severity.Error), TextWrapping = TextWrapping.Wrap, Width = 240, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) });
                if (c.Why != null) sp.Children.Add(new TextBlock { Text = Lang.T("Not here") + ": " + Lang.T(c.Why), Foreground = new SolidColorBrush(Color.FromRgb(0xb0, 0x30, 0x30)), TextWrapping = TextWrapping.Wrap, Width = 240, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) });
                var b = new Button { Content = sp, Margin = new Thickness(6), Padding = new Thickness(7), Background = Brushes.White, BorderBrush = LastBrush, BorderThickness = new Thickness(2), Tag = c.Tag, IsEnabled = c.Why == null, Opacity = c.Why == null ? 1 : 0.55 };
                b.Click += (s, e) => { Ready = ((Button)s).Tag; DialogResult = true; };
                if (wrap.Children.Count >= First) { b.Visibility = Visibility.Collapsed; rest.Add(b); }
                wrap.Children.Add(b);
            }
            part.Children.Add(wrap);
            if (rest.Count > 0)
            {
                var more = new Button { Content = Lang.T("Show all") + " (" + ready.Count + ")", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(14, 2, 12, 6), HorizontalAlignment = HorizontalAlignment.Left };
                more.Click += (s, e) => { foreach (var x in rest) x.Visibility = Visibility.Visible; more.Visibility = Visibility.Collapsed; }; part.Children.Add(more);
            }
            return part;
        }

        /// <param name="reasons">Subtypes that do not fit the selected members, with the reason; shown greyed out.</param>
        /// <param name="ctxOf">Geometry context of a subtype that fits: its picture shows the picked beam section (channel).</param>
        /// <param name="usedKind">Replacing a connection: the subtype it has now, shown with a label and not offered.</param>
        /// <param name="sameKind">Several beams at one column: the subtype of the previous beam, shown first.</param>
        /// <param name="notes">Subtypes that fit beside the other connections only with a change: a line on the card, never recommended.</param>
        /// <param name="mixed">Mass placement: the beams of these places slope differently, the picture shows them level.</param>
        /// <param name="counts">Mass placement: how many places each subtype fits, shown under its picture.</param>
        public SubtypeWindow(string title, IEnumerable<IConnectionType> types, IDictionary<IConnectionType, string> reasons = null, IDictionary<IConnectionType, string> counts = null,
            Func<IConnectionType, object> ctxOf = null, string usedKind = null, string sameKind = null, IDictionary<IConnectionType, string> notes = null, IList<ReadyCard> ready = null, Func<IConnectionType, bool> mixed = null)
        {
            Look.OwnByRevit(this);
            Title = Lang.T(title); FontFamily = Look.Font;
            // resizable: the cards wrap to the window width (2…5 and more in a row); the size is kept for the next time
            WindowStartupLocation = WindowStartupLocation.CenterScreen; ResizeMode = ResizeMode.CanResize;
            var wa = SystemParameters.WorkArea;
            MinWidth = Math.Min(2 * CardW + 60, wa.Width - 16); MinHeight = 360;
            Width = Math.Max(MinWidth, Math.Min(_lastW > 0 ? _lastW : 3 * CardW + 60, wa.Width - 16));
            Height = Math.Max(MinHeight, Math.Min(_lastH > 0 ? _lastH : 800, wa.Height - 16));
            Closing += (s, e) => { _lastW = ActualWidth; _lastH = ActualHeight; };
            // recommended, then the others that fit (the one used last first), then the greyed ones (Pavel 2026-12-23)
            var groups = new[] { "Recommended", "Other suitable types", "Not suitable for these members" }.Select(g => (title: g, wrap: new WrapPanel { Margin = new Thickness(6, 0, 6, 0) })).ToArray();
            Button last = null;
            Dictionary<string, string> best = null;
            try { best = Registry.Recommend?.Invoke(types.Where(x => (reasons == null || !reasons.ContainsKey(x)) && (usedKind == null || x.Kind != usedKind) && notes?.ContainsKey(x) != true).ToList(), x => ctxOf?.Invoke(x)); }
            catch (Exception ex) { Log.Write("Recommend: " + ex); }
            var cards = new List<(IConnectionType t, Button card, int group)>();
            foreach (var t in types.OrderBy(x => Registry.Rare.Contains(x.Kind) ? 1 : 0))   // the usual European types first (Pavel 2026-12-23)
            {
                bool used = usedKind != null && t.Kind == usedKind, isLast = !used && (sameKind != null ? t.Kind == sameKind : LastSubtype.Is(t.Kind));
                string why = null; reasons?.TryGetValue(t, out why);
                var sp = new StackPanel();
                sp.Children.Add(Registry.Picture(t, why == null ? ctxOf?.Invoke(t) : null, mixed?.Invoke(t) == true).ToElement(240));
                sp.Children.Add(new TextBlock { Text = (Registry.Code(t.Kind) is string code ? code + " · " : "") + Registry.TitleFor(t, why == null ? ctxOf?.Invoke(t) : null), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0), TextWrapping = TextWrapping.Wrap, Width = 240 });
                sp.Children.Add(Look.Joint(Registry.IsRigid(t)));
                // the rest is in the tooltip (Pavel 2026-12-23); mass placement (counts): many beams, so only the slope limit
                var tip = new List<string> { Lang.T(t.Description) };
                if (Registry.SlopeText(t.Kind, why == null && counts == null ? ctxOf?.Invoke(t) : null) is string slope) tip.Add(Lang.T(slope));
                if (Registry.Limits.TryGetValue(t.Kind, out var limit)) tip.Add(Lang.T(limit));
                if (used)
                    sp.Children.Add(new TextBlock { Text = Lang.T("Already used"), Foreground = LastBrush, FontWeight = FontWeights.Bold, Width = 240, FontSize = 13, Margin = new Thickness(0, 4, 0, 0) });
                string pick = null; best?.TryGetValue(t.Kind, out pick);
                if (pick != null)
                {
                    var rt = new TextBlock { Foreground = BestBrush, TextWrapping = TextWrapping.Wrap, Width = 240, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
                    rt.Inlines.Add(new System.Windows.Documents.Run(Lang.T("Recommended") + ": ") { FontWeight = FontWeights.Bold });
                    rt.Inlines.Add(new System.Windows.Documents.Run(Lang.T(pick)));
                    sp.Children.Add(rt);
                }
                else if (Registry.Rare.Contains(t.Kind))
                    sp.Children.Add(new TextBlock { Text = Lang.T("Less usual in Europe"), Foreground = Brushes.Gray, Width = 240, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) });
                if (isLast)
                    sp.Children.Add(new TextBlock { Text = Lang.T(sameKind != null ? "Already chosen for another beam" : "Last used"), Foreground = LastBrush, FontWeight = FontWeights.SemiBold, Width = 240, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) });
                if (why == null && notes != null && notes.TryGetValue(t, out var note))
                    sp.Children.Add(new TextBlock { Text = Lang.T(note), Foreground = new SolidColorBrush(Color.FromRgb(0xa8, 0x5a, 0x00)), TextWrapping = TextWrapping.Wrap, Width = 240, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) });
                if (why == null && counts != null && counts.TryGetValue(t, out var cnt))
                    sp.Children.Add(new TextBlock { Text = cnt, Foreground = new SolidColorBrush(Color.FromRgb(0x2a, 0x7a, 0x3a)), FontWeight = FontWeights.SemiBold, Width = 240, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });
                if (why != null && !used)
                    sp.Children.Add(new TextBlock { Text = Lang.T("Not for these members") + ": " + Lang.T(why), Foreground = new SolidColorBrush(Color.FromRgb(0xb0, 0x30, 0x30)), TextWrapping = TextWrapping.Wrap, Width = 240, FontSize = 11, Margin = new Thickness(0, 4, 0, 0) });
                var b = new Button { Content = sp, Margin = new Thickness(6), Padding = new Thickness(8), Background = Brushes.White, Tag = t, IsEnabled = why == null && !used };
                if (used) { b.BorderBrush = LastBrush; b.BorderThickness = new Thickness(2); b.Padding = new Thickness(7); b.Opacity = 0.8; }
                else if (why != null) { b.Opacity = 0.55; }
                b.ToolTip = new TextBlock { Text = string.Join("\n\n", tip), TextWrapping = TextWrapping.Wrap, MaxWidth = 360 };
                ToolTipService.SetShowOnDisabled(b, true); ToolTipService.SetShowDuration(b, 60000);
                if (isLast) { b.BorderBrush = LastBrush; b.BorderThickness = new Thickness(2); b.Padding = new Thickness(7); last = b; }
                if (pick != null) { b.BorderBrush = BestBrush; b.BorderThickness = new Thickness(3); b.Padding = new Thickness(6); }
                b.Click += (s, e) => { Selected = (IConnectionType)((Button)s).Tag; LastSubtype.Set(Selected.Kind); DialogResult = true; };
                int gi = pick != null || sameKind != null && isLast && why == null ? 0 : why == null || used ? 1 : 2; cards.Add((t, b, gi));
                var into = groups[gi].wrap.Children;
                if (isLast && why == null) into.Insert(0, b); else into.Add(b);
            }
            var page = new StackPanel { Margin = new Thickness(6) };
            if (ready != null && ready.Count > 0) page.Children.Add(ReadyRow(ready));
            var parts = new List<(StackPanel part, TextBlock head, int group)>();
            for (int gi = 0; gi < groups.Length; gi++)
            {
                if (groups[gi].wrap.Children.Count == 0) continue;
                var part = new StackPanel();
                var head = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(14, 10, 12, 4) };
                part.Children.Add(head); part.Children.Add(groups[gi].wrap); page.Children.Add(part); parts.Add((part, head, gi));
            }
            var scroll = new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var root = new DockPanel();
            // filter: all, pinned or rigid; both the filter and the tick start afresh every time, people should see what else there is (Pavel)
            bool? rigid = null, onTop = null; bool hideUnfit = false;
            void Apply()
            {
                foreach (var c in cards) c.card.Visibility = (rigid == null || Registry.IsRigid(c.t) == rigid) && (onTop == null || Registry.OnTop.Contains(c.t.Kind) == onTop) ? Visibility.Visible : Visibility.Collapsed;
                foreach (var (part, head, gi) in parts)
                {
                    int n = cards.Count(c => c.group == gi && c.card.Visibility == Visibility.Visible);
                    head.Text = Lang.T(groups[gi].title) + " (" + n + ")";
                    part.Visibility = n == 0 || gi == 2 && hideUnfit ? Visibility.Collapsed : Visibility.Visible;
                }
            }
            var bar = new WrapPanel { Margin = new Thickness(20, 10, 12, 4) };
            var filters = new List<ToggleButton>();
            foreach (var (text, value) in new[] { ("All types", (bool?)null), ("Pinned", false), ("Rigid", true) })
            {
                var tb = new ToggleButton { Content = Lang.T(text) + " (" + cards.Count(c => value == null || Registry.IsRigid(c.t) == value) + ")", IsChecked = value == null, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 4, 0), Focusable = false };
                tb.Click += (s, e) => { rigid = value; foreach (var o in filters) o.IsChecked = o == tb; Apply(); scroll.ScrollToTop(); };
                filters.Add(tb); bar.Children.Add(tb);
            }
            if (cards.Any(c => c.group == 2))
            {
                var hide = new CheckBox { Content = Lang.T("Hide unsuitable types"), Margin = new Thickness(16, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                hide.Checked += (s, e) => { hideUnfit = true; Apply(); }; hide.Unchecked += (s, e) => { hideUnfit = false; Apply(); };
                bar.Children.Add(hide);
            }
            bar.Children.Add(new TextBlock { Text = Lang.T("Point at a card for its description"), Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) });
            DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
            // the beam can lie on the column or frame into its side: the column top then follows the picked type
            if (cards.Any(c => c.group < 2 && Registry.OnTop.Contains(c.t.Kind)) && cards.Any(c => c.group < 2 && !Registry.OnTop.Contains(c.t.Kind)))
            {
                var row = new WrapPanel { Margin = new Thickness(20, 2, 12, 4) }; var places = new List<ToggleButton>();
                row.Children.Add(new TextBlock { Text = Lang.T("Where is the beam?"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
                foreach (var (text, value) in new[] { ("Either way", (bool?)null), ("At the side of the column", false), ("On top of the column", true) })
                {
                    var tb = new ToggleButton { Content = Lang.T(text), IsChecked = value == null, Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 4, 0), Focusable = false };
                    tb.Click += (s, e) => { onTop = value; foreach (var o in places) o.IsChecked = o == tb; Apply(); scroll.ScrollToTop(); };
                    places.Add(tb); row.Children.Add(tb);
                }
                DockPanel.SetDock(row, Dock.Top); root.Children.Add(row);
            }
            Apply();
            root.Children.Add(scroll); Content = root;
            // Enter takes the subtype used last when it fits these members; the page still starts with the recommended ones
            // (the focus used to scroll the page down to that card, Pavel 2026-12-23: until the window is up, nothing may scroll it)
            bool up = false;
            page.RequestBringIntoView += (s, e) => { if (!up) e.Handled = true; };
            Loaded += (s, e) =>
            {
                if (last != null && last.IsEnabled) last.Focus();
                Dispatcher.BeginInvoke(new Action(() => { scroll.ScrollToTop(); up = true; }), System.Windows.Threading.DispatcherPriority.ContextIdle);
            };
            PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.Escape) { DialogResult = false; e.Handled = true; } };
        }
    }

    public enum ParamResult { Cancel, Ok, Delete, Replace, Back }

    /// <summary>What the dimensions window needs to offer templates: the subtype's list, member-based defaults, and saving.</summary>
    public class TemplateHost
    {
        public string Kind, Code;
        public List<ConnTemplate> List = new List<ConnTemplate>();
        public Func<ParamSet> Defaults;               // values computed from the members of this connection
        public Action<ConnTemplate> Save;             // writes a template to the project (own transaction)
        // several beams at one column, set one after another (Flow.CreateEach)
        public ConnTemplate Start;                    // values and Auto ticks of the previous beam with the same type; no name = no template
        public string Step, OkText;                   // "Beam 2 of 3" before the title; text of the main button
        // "What can be done" (Remedy); null: not offered here
        public Func<Check, List<(IConnectionType type, string why)>> Others;   // types that pass where this one does not
        public Func<Check, double?> Deeper;           // beam depth from which on the check would pass
    }

    /// <summary>Step 2: dimensions with defaults and live detailing checks; template list on top, "Auto" tick per value.</summary>
    public class ParamWindow : Window
    {
        readonly List<FieldDef> _fields;
        readonly Func<ParamSet, List<Check>> _evaluate;
        readonly Dictionary<string, FrameworkElement> _inputs = new Dictionary<string, FrameworkElement>();
        readonly Dictionary<string, CheckBox> _auto = new Dictionary<string, CheckBox>();
        readonly StackPanel _checks = new StackPanel();
        readonly TextBlock _sum = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        ScrollViewer _checksScroll;
        TextBlock _more;
        bool _allChecks; // false: only errors and warnings are listed
        Border _checksBox;
        // dimension sketches
        IList<(string name, Sketch sketch)> _views;
        /// <summary>Numbers of the plates now in the pictures, and the labels that carry them.</summary>
        Dictionary<string, int> _numbers = new Dictionary<string, int>(); readonly Dictionary<string, TextBlock> _names = new Dictionary<string, TextBlock>();
        void Number()
        {
            _numbers = FieldDef.Numbers(_fields, Values, _views.SelectMany(v => v.sketch.WithCounts(CountOf).Plates));
            foreach (var f in _fields) if (_names.TryGetValue(f.Key, out var t)) t.Text = f.Named(_numbers);
        }
        int _view;
        string _active;
        Border _sketchHost;
        readonly List<ToggleButton> _tabs = new List<ToggleButton>();
        readonly Dictionary<string, Border> _rows = new Dictionary<string, Border>();
        readonly Button _ok, _anyway;
        readonly TextBlock _fixNote = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Look.For(Severity.Ok), Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
        /// <summary>Why the main button is off (Pavel 2026-12-24), at the button.</summary>
        readonly TextBlock _why = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right, Foreground = Look.For(Severity.Error), FontSize = 12, Margin = new Thickness(0, 8, 0, -4), Visibility = Visibility.Collapsed };
        /// <summary>Rows lit up by a click on a failed check.</summary>
        readonly List<string> _lit = new List<string>();
        readonly TemplateHost _host;
        ComboBox _tplBox;
        TextBlock _tplNote;
        bool _loading;
        CheckBox _same;
        /// <summary>"Apply to all the same connections" is ticked.</summary>
        public bool ApplyToSame => _same?.IsChecked == true;
        readonly AutoSize _size;
        /// <summary>Allowed range under a plate size field; the note after a typed size was brought back into it.</summary>
        readonly Dictionary<string, TextBlock> _ranges = new Dictionary<string, TextBlock>();
        readonly Dictionary<string, (double lo, double hi, string loWhy, string hiWhy)> _limits = new Dictionary<string, (double, double, string, string)>();
        /// <summary>A number is being typed: it is taken over and checked when the user leaves the field or presses Enter, never in the
        /// middle of it (Pavel 2026-12-23: "1" of "100" was already an error).</summary>
        bool _pending;
        /// <summary>The size was moved into its range by the very click on the main button: the user sees it first, the next click builds.</summary>
        bool _held;
        readonly System.Windows.Threading.DispatcherTimer _limiting = new System.Windows.Threading.DispatcherTimer(System.Windows.Threading.DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };
        string _typed;
        /// <summary>Pale blue behind the main sizes.</summary>
        static readonly Brush MainBrush = new SolidColorBrush(Color.FromRgb(0xe6, 0xef, 0xf8));
        readonly bool _edit, _tplEdit;
        bool _mass; // many places: without a template every value starts as Auto (each place gets its own defaults)
        public ParamSet Values { get; private set; }
        public HashSet<string> AutoKeys => new HashSet<string>(_auto.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key));
        public ParamResult Result { get; private set; } = ParamResult.Cancel;
        /// <summary>With Result = Back: the type chosen in "What can be done"; its sizes window comes next.</summary>
        public IConnectionType Go { get; private set; }
        /// <summary>Failed checks that no sizes can meet: "What can be done" stands in the place of "Fix".</summary>
        readonly HashSet<string> _stuck = new HashSet<string>();
        readonly bool _rigid;
        const string NoTemplate = "(no template)";

        public ParamWindow(IConnectionType type, List<FieldDef> fields, ParamSet initial, Func<ParamSet, List<Check>> evaluate, bool edit, TemplateHost host = null, int places = 0, string templateNote = null, int same = 0, bool replacing = false, object ctx = null, bool back = false)
        {
            _fields = fields; _evaluate = evaluate; _host = host; Values = new ParamSet(initial); _mass = places > 0; _edit = edit; _tplEdit = templateNote != null;
            _size = new AutoSize(fields, evaluate) { Usual = () => _host.Defaults() }; _rigid = Registry.IsRigid(type);
            _limiting.Tick += (s, e) => { _limiting.Stop(); ShowLimits(); };
            Closed += (s, e) => _limiting.Stop();
            Look.OwnByRevit(this);
            bool tplEdit = templateNote != null; // editing a template itself (Node Manager)
            Title = tplEdit ? Lang.T("Template") + " " + Values.S(Templates.Key) + " · " + Lang.T(type.Title) :
                Lang.T(replacing ? "Replace with:" : edit ? "Edit connection:" : places > 0 ? "New connections:" : "New connection:") + " " + (places > 0 ? places + " × " : "") + (host?.Code != null ? host.Code + " · " : "") + Registry.TitleFor(type, ctx);
            if (host?.Step != null) Title = host.Step + " · " + Title;
            FontFamily = Look.Font; WindowStartupLocation = WindowStartupLocation.CenterScreen;
            var wa = SystemParameters.WorkArea; Width = Math.Min(1180, wa.Width - 16); Height = Math.Min(740, wa.Height - 16); MinWidth = 640; MinHeight = 420;

            var root = new DockPanel { Margin = new Thickness(12) };
            var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            DockPanel.SetDock(buttons, Dock.Bottom);
            if (back)
            {
                var bk = new Button { Content = Lang.T("← Back"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 24, 0), ToolTip = Lang.T("Back to the connection types; the selected members are kept") };
                bk.Click += (s, e) => { Result = ParamResult.Back; DialogResult = true; };
                buttons.Children.Add(bk);
            }
            if (edit)
            {
                var del = new Button { Content = Lang.T("Delete connection"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 24, 0) };
                del.Click += (s, e) => { Result = ParamResult.Delete; DialogResult = true; };
                buttons.Children.Add(del);
                var rep = new Button { Content = Lang.T("Replace with another…"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 24, 0) };
                rep.Click += (s, e) => { Result = ParamResult.Replace; DialogResult = true; };
                buttons.Children.Add(rep);
            }
            _ok = new Button { Content = host?.OkText ?? (tplEdit ? Lang.T("Save and rebuild") : Lang.T(replacing ? "Replace connection" : edit ? "Rebuild" : "Create") + (places > 0 ? " (" + places + ")" : "")), Padding = new Thickness(18, 4, 18, 4), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            _ok.Click += (s, e) => { if (_held) { _held = false; return; } Take(); if (Limit(null) || !_ok.IsEnabled) return; Read(); Values.Remove(Check.ForceKey); Result = ParamResult.Ok; DialogResult = true; };
            // only a norm is not met: the user decides (Pavel 2026-12-23); the connection keeps its red status
            _anyway = new Button { Content = Lang.T("Build anyway"), Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0), Visibility = Visibility.Collapsed,
                ToolTip = Lang.T("Only norm requirements are not met. The connection is built and keeps the red status.") };
            _anyway.Click += (s, e) => { if (_held) { _held = false; return; } Take(); if (Limit(null) || _anyway.Visibility != Visibility.Visible) return; Read(); Values.Set(Check.ForceKey, true); Result = ParamResult.Ok; DialogResult = true; };
            var cancel = new Button { Content = Lang.T("Cancel"), Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
            buttons.Children.Add(_anyway); buttons.Children.Add(_ok); buttons.Children.Add(cancel);
            root.Children.Add(buttons);
            DockPanel.SetDock(_why, Dock.Bottom); root.Children.Add(_why);
            ToolTipService.SetShowOnDisabled(_ok, true);
            if (same > 0)
            {
                // about 2 s per connection (self test log, Revit 2022)
                string time = same * 2 < 60 ? same * 2 + " " + Lang.T("seconds") : Math.Ceiling(same * 2 / 60.0) + " " + Lang.T("minutes");
                _same = new CheckBox { Margin = new Thickness(0, 10, 0, 0), Content = Lang.T("Apply to all the same connections in the model") + ": +" + same + " (≈ " + time + ")",
                    ToolTip = Lang.T("The same = same subtype, same column and beam types, same sizes of the connection. Where the checks fail, the old connection stays.") };
                DockPanel.SetDock(_same, Dock.Bottom); root.Children.Add(_same);
            }

            // detailing checks: a summary line and the list of errors and warnings; passed checks and notes on demand
            var sumBar = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            _more = new TextBlock { Text = Lang.T("Show all checks"), Foreground = new SolidColorBrush(Color.FromRgb(0x0b, 0x4a, 0x85)), TextDecorations = TextDecorations.Underline, Cursor = System.Windows.Input.Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(_more, Dock.Right); sumBar.Children.Add(_more); sumBar.Children.Add(_sum);
            _checksBox = new Border { Visibility = Visibility.Collapsed, BorderBrush = Brushes.Gainsboro, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(0, 4, 0, 0),
                Child = _checksScroll = new ScrollViewer { Content = _checks, VerticalScrollBarVisibility = ScrollBarVisibility.Auto } };
            _more.MouseLeftButtonUp += (s, e) => ToggleChecks();
            DockPanel.SetDock(_checksBox, Dock.Bottom); root.Children.Add(_checksBox);
            DockPanel.SetDock(_fixNote, Dock.Bottom); root.Children.Add(_fixNote);
            DockPanel.SetDock(sumBar, Dock.Bottom); root.Children.Add(sumBar);
            if (places > 0)
            {
                var mn = new TextBlock { Text = Lang.T("Shown for the first place. Every place is checked before building; Auto values are taken from its own members."), Foreground = Brushes.DimGray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
                DockPanel.SetDock(mn, Dock.Bottom); root.Children.Add(mn);
            }

            var head = About.Header(type.Kind);
            DockPanel.SetDock(head, Dock.Top); root.Children.Add(head);
            PreviewKeyDown += (s, e) => { if (e.Key == System.Windows.Input.Key.F1) { About.Open(About.Video(type.Kind)); e.Handled = true; } };
            if (tplEdit)
            {
                var note = new TextBlock { Text = templateNote, Foreground = Brushes.DimGray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
                DockPanel.SetDock(note, Dock.Top);
                root.Children.Add(note);
            }
            else if (host != null)
            {
                // one row: Template [list]  note
                var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
                bar.Children.Add(new TextBlock { Text = Lang.T("Template"), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 8, 0) });
                _tplBox = new ComboBox { Width = 160, Margin = new Thickness(0, 0, 8, 0) };
                bar.Children.Add(_tplBox);
                _tplNote = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray, Margin = new Thickness(12, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
                bar.Children.Add(_tplNote);
                DockPanel.SetDock(bar, Dock.Top);
                root.Children.Add(bar);
                FillTemplates(Values.S(Templates.Key));
                // templates live in Node Manager, node types do their work here (Pavel 2026-12-24): only a connection that follows one shows it
                bar.Visibility = CurrentTemplate != null ? Visibility.Visible : Visibility.Collapsed;
                _tplBox.SelectionChanged += (s, e) => { if (!_loading) ApplyTemplate(_tplBox.SelectedItem as string); };
            }

            // left: dimension sketch (views with tabs) or the subtype picture
            // fixed width = the sketch: the tab row wraps instead of widening the left side (Pavel 2026-12-21: pictures on the left,
            // more room for the parameters)
            double sw = Math.Max(300, Math.Min(640, Width - 490));
            var left = new DockPanel { Margin = new Thickness(0, 0, 12, 0), Width = sw, HorizontalAlignment = HorizontalAlignment.Left };
            _views = (ctx != null && type is IMemberViews mv ? mv.DimViewsFor(ctx) : (type as IDimViews)?.DimViews) ?? new List<(string, Sketch)>();
            if (_views.Count > 0)
            {
                var tabs = new WrapPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4), MaxWidth = sw };
                for (int vi = 0; vi < _views.Count; vi++)
                {
                    int idx = vi;
                    var tbn = new ToggleButton { Content = Lang.T(_views[vi].name), Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 4, 4), Focusable = false };
                    tbn.Click += (s, e) => { _view = idx; DrawSketch(); };
                    _tabs.Add(tbn); tabs.Children.Add(tbn);
                }
                tabs.Children.Add(new TextBlock { Text = Lang.T("Click a field: its size lights up here"), Foreground = Brushes.Gray, FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 0, 4), TextWrapping = TextWrapping.Wrap, MaxWidth = sw });
                DockPanel.SetDock(tabs, Dock.Top); left.Children.Add(tabs);
            }
            _sketchHost = new Border { Width = sw, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Left };
            left.Children.Add(_sketchHost);
            if (_views.Count == 0) _sketchHost.Child = Registry.Picture(type, ctx).ToElement(Math.Min(sw, 400));
            else DrawSketch();
            DockPanel.SetDock(left, Dock.Left);
            root.Children.Add(left);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(host != null ? 52 : 0) });
            int row = 0; string group = null;
            List<UIElement> last = null;
            void AddRow(UIElement a, UIElement b, UIElement c, UIElement d = null)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                if (a != null) { Grid.SetRow(a, row); Grid.SetColumn(a, 0); grid.Children.Add(a); }
                if (b != null) { Grid.SetRow(b, row); Grid.SetColumn(b, 1); grid.Children.Add(b); }
                if (c != null) { Grid.SetRow(c, row); Grid.SetColumn(c, 2); grid.Children.Add(c); }
                if (d != null) { Grid.SetRow(d, row); Grid.SetColumn(d, 3); grid.Children.Add(d); }
                last = new[] { a, b, c, d }.Where(x => x != null).ToList();
                row++;
            }
            _extra = new CheckBox { IsChecked = _showExtra, Margin = new Thickness(4, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            _extra.Checked += (s, e) => { _showExtra = true; ShowRows(); }; _extra.Unchecked += (s, e) => { _showExtra = false; ShowRows(); };
            Grid.SetColumnSpan(_extra, 3);
            if (host == null) AddRow(_extra, null, null);
            else
            {
                var ah = new TextBlock { Text = Lang.T("Auto"), Foreground = Brushes.DimGray, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center,
                    ToolTip = Lang.T("Ticked: the value is taken from the beam and column sizes of each connection. Unticked: the value is fixed in the template.") };
                AddRow(_extra, null, null, ah);
            }
            var autoNow = AutoFrom(Values.S(Templates.Key));
            foreach (var f in fields)
            {
                if (f.Group != group)
                {
                    group = f.Group;
                    var h = new TextBlock { Text = Lang.T(group), FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, row == 0 ? 0 : 10, 0, 2) };
                    Grid.SetColumnSpan(h, 3); AddRow(h, null, null); _heads.Add((h, group));
                }
                var lblText = new TextBlock { Text = Lang.T(f.Label), VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, FontWeight = f.Main ? FontWeights.SemiBold : FontWeights.Normal };
                var lblRow = new DockPanel(); _names[f.Key] = lblText;
                var sym = new TextBlock { Text = f.Sym ?? "", Width = 30, FontStyle = FontStyles.Italic, FontWeight = FontWeights.Bold, Foreground = new SolidColorBrush(Color.FromRgb(0x1f, 0x4e, 0x79)), VerticalAlignment = VerticalAlignment.Center };
                if (_views.Count > 0) { DockPanel.SetDock(sym, Dock.Left); lblRow.Children.Add(sym); }
                lblRow.Children.Add(lblText);
                var lbl = new Border { Child = lblRow, Padding = new Thickness(4, 2, 8, 2), Margin = new Thickness(4, 1, 4, 1), CornerRadius = new CornerRadius(3), Background = f.Main ? MainBrush : null };
                _rows[f.Key] = lbl;
                FrameworkElement input;
                var val = Values.S(f.Key);
                string key = f.Key;
                switch (f.Kind)
                {
                    case FieldKind.Choice:
                        var cb = new ComboBox { ItemsSource = f.Options.Select(Lang.T).ToList(), SelectedIndex = f.Pick(val), Margin = new Thickness(0, 2, 0, 2) };
                        cb.SelectionChanged += (s, e) => UserChanged(key); input = cb; break;
                    case FieldKind.Bool:
                        var ch = new CheckBox { IsChecked = Values.B(f.Key), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 4, 0, 4) };
                        ch.Checked += (s, e) => UserChanged(key); ch.Unchecked += (s, e) => UserChanged(key); input = ch; break;
                    case FieldKind.Info:
                        input = new TextBlock { Text = Lang.T(val), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray, Margin = new Thickness(4, 2, 0, 2) }; break;
                    default:
                        var tb = new TextBox { Text = U.TryParse(val, out var d) ? U.F(d) : val, Margin = new Thickness(0, 2, 0, 2), Padding = new Thickness(2) };
                        tb.TextChanged += (s, e) => UserChanged(key, true); input = tb;
                        tb.LostKeyboardFocus += (s, e) => { _held = false; Take(); if (f.Inner != null && Limit(key)) _held = e.NewFocus == _ok || e.NewFocus == _anyway; };
                        // the first Enter takes the number over, the next one presses the main button
                        tb.PreviewKeyDown += (s, e) => { if (e.Key != System.Windows.Input.Key.Enter || !_pending) return; e.Handled = true; Take(); if (f.Inner != null) Limit(key); tb.SelectAll(); };
                        break;
                }
                _inputs[f.Key] = input;
                input.GotKeyboardFocus += (s, e) => SetActive(key);
                if (f.Kind == FieldKind.Info) { AddRow(lbl, input, null); _cells[f.Key] = last; Grid.SetColumnSpan(input, 2); continue; }
                CheckBox auto = null;
                if (host != null)
                {
                    auto = new CheckBox { IsChecked = autoNow.Contains(f.Key), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    auto.Checked += (s, e) => AutoTicked(key);
                    auto.Unchecked += (s, e) => UserChanged(key);
                    _auto[f.Key] = auto;
                }
                FrameworkElement cell = input;
                if (f.Inner != null && host != null)
                {
                    var rng = new TextBlock { Foreground = Brushes.DimGray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 0, 0, 2) };
                    _ranges[f.Key] = rng;
                    var st = new StackPanel(); st.Children.Add(input); st.Children.Add(rng); cell = st;
                }
                AddRow(lbl, cell, new TextBlock { Text = Lang.T(f.Unit), VerticalAlignment = VerticalAlignment.Center, Foreground = Brushes.DimGray, Margin = new Thickness(4, 0, 0, 0) }, auto);
                _cells[f.Key] = last;
            }
            root.Children.Add(new ScrollViewer { Content = grid, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = root;
            Loaded += (s, e) => { Refresh(); _limiting.Start(); };
        }

        /// <summary>The cells of every field and the group headings, for hiding.</summary>
        readonly Dictionary<string, List<UIElement>> _cells = new Dictionary<string, List<UIElement>>();
        readonly List<(UIElement head, string group)> _heads = new List<(UIElement, string)>();
        CheckBox _extra;
        /// <summary>"Show additional sizes", kept while Revit runs.</summary>
        static bool _showExtra;
        /// <summary>Additional fields that were set by hand: they stay in sight until the window closes.</summary>
        readonly HashSet<string> _kept = new HashSet<string>();
        /// <summary>Hides the fields of parts that are switched off, and the additional ones without the tick. Values holds the present input.</summary>
        void ShowRows()
        {
            var shown = new HashSet<string>(); int more = 0;
            foreach (var f in _fields)
            {
                bool on = f.Applies(_fields, Values);
                if (on && f.Extra)
                {
                    more++;
                    if (f.Kind == FieldKind.Number && _auto.TryGetValue(f.Key, out var a) && a.IsChecked != true
                        || f.Kind == FieldKind.Choice && f.Options.Count > 0 && !f.Options[0].Any(char.IsDigit) && Values.S(f.Key) != f.Options[0]) _kept.Add(f.Key);
                    on = _showExtra || _kept.Contains(f.Key);
                }
                if (on) shown.Add(f.Key);
                foreach (var c in _cells[f.Key]) c.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            }
            foreach (var (head, g) in _heads) head.Visibility = _fields.Any(f => f.Group == g && shown.Contains(f.Key)) ? Visibility.Visible : Visibility.Collapsed;
            _extra.Content = Lang.T("Show additional sizes") + " (" + more + ")"; _extra.Visibility = more > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>Highlights the focused field's dimension; shows the view where it is dimensioned.</summary>
        void SetActive(string key)
        {
            Unlit(); if (_active == key) return;
            if (_active != null && _rows.TryGetValue(_active, out var o)) o.Background = _fields.First(x => x.Key == _active).Main ? MainBrush : null;
            _active = key;
            if (_rows.TryGetValue(key, out var r)) r.Background = new SolidColorBrush(Color.FromRgb(0xff, 0xf1, 0xe8));
            if (_views.Count == 0) return;
            if (!_views[_view].sketch.DimKeys.Contains(key))
            {
                int i = _views.ToList().FindIndex(v => v.sketch.DimKeys.Contains(key));
                if (i >= 0) _view = i;
            }
            DrawSketch();
        }

        void DrawSketch()
        {
            if (_views.Count == 0) return;
            Number(); for (int i = 0; i < _tabs.Count; i++) _tabs[i].IsChecked = i == _view;
            // a long list of checks leaves less height: the whole drawing gets smaller, its lower half is not cut off
            _sketchHost.Child = new Viewbox { StretchDirection = StretchDirection.DownOnly, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Child = new Border { BorderBrush = Brushes.Gainsboro, BorderThickness = new Thickness(1), Child = _views[_view].sketch.WithCounts(CountOf).ToElement(_sketchHost.Width - 2, _active, SizeOf, id => _numbers.TryGetValue(id, out var no) ? no : (int?)null) } };
        }

        /// <summary>Present size of a field for the sketch ("70", "M20"); null when it is empty or not a size.</summary>
        string SizeOf(string key)
        {
            var f = _fields.FirstOrDefault(x => x.Key == key); if (f == null || !_inputs.TryGetValue(key, out var i) || !f.Applies(_fields, Values)) return null;
            if (i is ComboBox cb) return cb.SelectedIndex >= 0 && cb.SelectedIndex < f.Options.Count && f.Options[cb.SelectedIndex].Any(char.IsDigit) ? f.Options[cb.SelectedIndex] : null;
            return i is TextBox tb && U.TryParse(tb.Text, out var d) ? U.F(d) : null;
        }

        /// <summary>Whole number now in a field (bolt rows), for the sketch; null when it is not a number.</summary>
        int? CountOf(string key) =>
            _inputs.TryGetValue(key, out var i) && i is TextBox tb && U.TryParse(tb.Text, out var d) && d >= 0 && d < 1000 ? (int?)(int)Math.Round(d)
            : U.TryParse(Values.S(key), out var v) ? (int?)(int)Math.Round(v) : null;

        /// <summary>Auto ticks: from the template if there is one, otherwise sizes (numbers) follow the members and choices are fixed.</summary>
        HashSet<string> AutoFrom(string tplName)
        {
            var t = _host?.List.FirstOrDefault(x => x.Name == tplName);
            if (t != null) return AutoOf(t);
            if (_host?.Start != null) return AutoOf(_host.Start);
            var auto = new HashSet<string>(_fields.Where(f => f.Kind == FieldKind.Number || (_mass && f.Kind != FieldKind.Info)).Select(f => f.Key));
            if (_edit && _host != null)
            {
                // an existing connection: only the values that are what the plugin would choose are automatic, typed ones stay
                var def = _host.Defaults();
                auto.RemoveWhere(k => _fields.First(f => f.Key == k).Inner == null && !SameShown(Values.S(k), def.S(k)));
                bool Gives(HashSet<string> a) { var q = _size.Solve(new ParamSet(def), Values, a); return _fields.All(f => f.Kind == FieldKind.Info || SameShown(Values.S(f.Key), q.S(f.Key))); }
                try
                {
                    // what was set by hand is kept with the connection since v137; it counts as long as it still gives these sizes
                    if (Values.TryGetValue(HandKey, out var hand))
                    {
                        var by = new HashSet<string>(hand.Split(',')); var kept = new HashSet<string>(_fields.Where(f => f.Kind != FieldKind.Info && !by.Contains(f.Key)).Select(f => f.Key));
                        if (Gives(kept)) return kept;
                    }
                    // older ones: bolts and edges that follow from a plate size typed by hand are automatic, the plate size is not (Pavel 2026-12-26: a plate
                    // made 600 long could not be made shorter, its edge of 135 counted as typed)
                    foreach (var f in _fields.Where(x => x.Inner != null && x.Inner.Any(k => _fields.Any(g => g.Key == k) && !auto.Contains(k))))
                    {
                        var a = new HashSet<string>(auto.Concat(f.Inner.Where(k => _fields.Any(g => g.Key == k)))); if (f.Centre != null) a.Add(f.Centre); a.Remove(f.Key);
                        if (Gives(a)) auto = a;
                    }
                    // the same for every other number that the plugin finds again by itself from the rest; the minor sizes first, so that the main one stays typed
                    var time = System.Diagnostics.Stopwatch.StartNew();
                    foreach (var f in _fields.Where(x => x.Kind == FieldKind.Number && x.Inner == null && !auto.Contains(x.Key)).OrderBy(x => x.Main).ToList())
                    {
                        if (time.ElapsedMilliseconds > 1500) break;
                        var a = new HashSet<string>(auto) { f.Key }; if (Gives(a)) auto = a;
                    }
                    _guess.UnionWith(_fields.Where(f => f.Kind == FieldKind.Number && !auto.Contains(f.Key)).Select(f => f.Key));
                }
                catch (Exception ex) { Log.Write("Sizes set by hand: " + ex); }
            }
            return auto;
        }
        /// <summary>Fields without the Auto tick, kept with the connection for the next Edit.</summary>
        const string HandKey = "_hand";
        /// <summary>Sizes of a connection built before v137 that only seem to be typed by hand: they give way when a size typed now does not fit them.</summary>
        readonly HashSet<string> _guess = new HashSet<string>(); string _last;

        /// <summary>Auto values of a template; plate sizes it does not name (older templates) follow the bolts.</summary>
        HashSet<string> AutoOf(ConnTemplate t) =>
            new HashSet<string>(t.Auto.Concat(_fields.Where(f => f.Inner != null && !t.Values.ContainsKey(f.Key)).Select(f => f.Key)));
        /// <summary>Equal as shown in the window (two decimals).</summary>
        internal static bool SameShown(string a, string b) => U.TryParse(a, out var x) && U.TryParse(b, out var y) ? Math.Abs(x - y) < 0.0051 : (a ?? "") == (b ?? "");

        void FillTemplates(string select)
        {
            _loading = true;
            var items = new List<string> { Lang.T(NoTemplate) };
            items.AddRange(_host.List.Select(t => t.Name));
            _tplBox.ItemsSource = items;
            _tplBox.SelectedItem = !string.IsNullOrEmpty(select) && items.Contains(select) ? select : items[0];
            _loading = false;
        }

        ConnTemplate CurrentTemplate => _host?.List.FirstOrDefault(t => t.Name == (_tplBox?.SelectedItem as string));

        void ApplyTemplate(string name)
        {
            var t = _host.List.FirstOrDefault(x => x.Name == name);
            var p = t != null ? _size.Solve(_host.Defaults(), t.Values, AutoOf(t)) : new ParamSet(Values) { [Templates.Key] = "" };
            if (t == null) p.Remove(Templates.Key); else p[Templates.Key] = t.Name;
            _loading = true;
            try
            {
                foreach (var f in _fields.Where(x => x.Kind != FieldKind.Info)) SetInput(f, p.S(f.Key));
                if (t != null) { var ta = AutoOf(t); foreach (var kv in _auto) kv.Value.IsChecked = ta.Contains(kv.Key); }
            }
            finally { _loading = false; }
            Values = p;
            Refresh(); _limiting.Start();
        }

        void SetInput(FieldDef f, string val)
        {
            switch (_inputs[f.Key])
            {
                case ComboBox cb: cb.SelectedIndex = f.Pick(val); break;
                case CheckBox ch: ch.IsChecked = val == "1" || val.Equals("true", StringComparison.OrdinalIgnoreCase); break;
                case TextBox tb: tb.Text = U.TryParse(val, out var d) ? U.F(d) : val; break;
            }
        }

        void SetAuto(string key, bool on)
        {
            if (!_auto.TryGetValue(key, out var a) || a.IsChecked == on) return;
            bool was = _loading; _loading = true; a.IsChecked = on; _loading = was;
        }

        /// <summary>A value typed or picked by hand is no longer automatic, and stays so until the user ticks Auto: the plugin never ticks it
        /// itself (Pavel 2026-12-23). Values still automatic follow; sizes set by hand that do not add up are reported (Conflicts).</summary>
        void UserChanged(string key, bool typing = false)
        {
            if (_loading) return;
            SetAuto(key, false); _guess.Remove(key); _last = key;
            // a plate size with a single size behind it (P7: length and edge beyond the beam) is one size in two fields: the last one typed counts, the other follows
            foreach (var f in _fields.Where(x => x.Inner?.Length == 1)) if (f.Key == key) SetAuto(f.Inner[0], true); else if (f.Inner[0] == key) SetAuto(f.Key, true);
            _typed = typing ? key : null; _fixNote.Visibility = Visibility.Collapsed;
            if (_ranges.TryGetValue(key, out var r)) r.Foreground = Brushes.DimGray;
            if (!typing) { Solve(); return; }
            _pending = true;
            // nothing is judged until the number is complete; the main button takes it over itself
            _sum.Inlines.Clear(); _sum.Inlines.Add(new System.Windows.Documents.Run(Lang.T("Press Enter or go to another field to check the size")) { Foreground = Brushes.DimGray });
            _checksBox.Visibility = _anyway.Visibility = _why.Visibility = Visibility.Collapsed; _ok.IsEnabled = true; _ok.ToolTip = null;
        }

        /// <summary>Takes over the number that was typed: fits the Auto values to it and checks everything.</summary>
        void Take()
        {
            if (!_pending) return;
            // bolt rows are whole: what is built is what the field says
            if (_typed != null && _fields.First(f => f.Key == _typed).Count && _inputs[_typed] is TextBox tb && U.TryParse(tb.Text, out var n) && Math.Abs(n) < 1e6 && tb.Text != U.F(Math.Round(n)))
            { bool was = _loading; _loading = true; try { tb.Text = U.F(Math.Round(n)); } finally { _loading = was; } }
            Solve();
        }

        /// <summary>Button beside a failed check: moves the nearest sizes until it passes and says what was changed.</summary>
        void Fix(string text)
        {
            _pending = false; Read(); ParamSet q = null;
            Mouse(true);
            if (_conflicts.TryGetValue(text, out var plate))
            {
                // the plate takes the size that its bolts give; it stays a size set by hand
                Mouse(false); _loading = true;
                try { SetInput(plate.f, U.F(plate.real)); } finally { _loading = false; }
                _fixNote.Foreground = Look.For(Severity.Ok); _fixNote.Text = Lang.T("Changed") + ": " + $"{plate.f.Named(_numbers)} {U.F(plate.typed)} → {U.F(plate.real)}";
                _typed = null; Refresh(); _fixNote.Visibility = Visibility.Visible; return;
            }
            if (_slips.TryGetValue(text, out var slip))
            {
                Mouse(false); string old = Values.S(slip.Key), usual = _usual.S(slip.Key); _loading = true;
                try { SetInput(slip, usual); } finally { _loading = false; }
                _typed = null; Solve(); _fixNote.Foreground = Look.For(Severity.Ok); _fixNote.Text = Lang.T("Changed") + ": " + $"{slip.Named(_numbers)} {old} → {slip.Shown(usual)}"; _fixNote.Visibility = Visibility.Visible; return;
            }
            List<Check> clash = null; var sets = new List<ParamSet>();
            try { sets = _size.Repair(new ParamSet(Values), text, AutoKeys, out clash); }
            catch (Exception ex) { Log.Write("Fix: " + ex); }
            finally { Mouse(false); }
            List<FieldDef> Moved(ParamSet p) => _fields.Where(f => f.Inner == null && (f.Kind == FieldKind.Number || f.Kind == FieldKind.Choice) && !SameShown(Values.S(f.Key), p.S(f.Key))).ToList();
            string Says(ParamSet p) => string.Join("; ", Moved(p).Select(f => $"{f.Named(_numbers)} {Shown(Values.S(f.Key))} → {Shown(p.S(f.Key))}"));
            sets = sets.Where(p => Moved(p).Count > 0).ToList();
            if (sets.Count > 1)
            {
                // several ways: the user takes the one that suits
                int pick = Remedy.Choose(this, _evaluate(new ParamSet(Values)).FirstOrDefault(c => c.Text == text), sets.Select(Says).ToList());
                if (pick < 0) return;
                q = sets[pick];
            }
            else q = sets.FirstOrDefault();
            var changed = q == null ? new List<FieldDef>() : Moved(q);
            if (changed.Count == 0)
            {
                _fixNote.Foreground = Look.For(Severity.Warning); _fixNote.Text = Lang.T("Sizes alone cannot fix this: change the option it names or the subtype.");
                Check bad = null; try { bad = _evaluate(new ParamSet(Values)).FirstOrDefault(c => c.Text == text); } catch (Exception ex) { Log.Write("Fix: " + ex.Message); }
                if (bad != null && !_tplEdit)
                {
                    _stuck.Add(AutoSize.Rule(bad)); Refresh(); _fixNote.Visibility = Visibility.Visible;
                    if (Remedy.Ask(this, bad, _host, _rigid, clash) is IConnectionType go) { Go = go; Result = _edit ? ParamResult.Replace : ParamResult.Back; DialogResult = true; }
                    return;
                }
            }
            else
            {
                _fixNote.Foreground = Look.For(Severity.Ok);
                _fixNote.Text = Lang.T("Changed") + ": " + Says(q);
                _loading = true; _typed = null;
                try
                {
                    // the new values stay as they are, set by hand; so does a plate size set by hand, brought to what the bolts now give
                    foreach (var f in changed)
                    {
                        SetInput(f, q.S(f.Key)); SetAuto(f.Key, false); _kept.Add(f.Key);
                        foreach (var s in _fields.Where(x => x.Inner != null && x.Inner.Contains(f.Key))) SetInput(s, q.S(s.Key));
                    }
                }
                finally { _loading = false; }
                Refresh(); _limiting.Stop(); _limiting.Start();
            }
            _fixNote.Visibility = Visibility.Visible;
        }
        static string Shown(string v) => U.TryParse(v, out var d) ? U.F(d) : v;
        static void Mouse(bool wait) => System.Windows.Input.Mouse.OverrideCursor = wait ? System.Windows.Input.Cursors.Wait : null;

        /// <summary>Ticking Auto gives the value back to the plugin.</summary>
        void AutoTicked(string key) { if (!_loading) { _typed = null; Solve(); } }

        /// <summary>Fits every Auto value to the ones set by hand and to the checks.</summary>
        void Solve()
        {
            _pending = false;
            if (_host == null) { Refresh(); return; }
            Read();
            if (_typed == null || !(_inputs[_typed] is TextBox tb) || U.TryParse(tb.Text, out _))
                try
                {
                    var auto = AutoKeys; var q = _size.Solve(_host.Defaults(), Values, auto);
                    _loading = true;
                    foreach (var f in _fields.Where(x => x.Kind != FieldKind.Info && auto.Contains(x.Key))) SetInput(f, q.S(f.Key));
                }
                catch (Exception ex) { Log.Write("Auto sizes: " + ex); }
                finally { _loading = false; }
            Refresh();
            if (_guess.Count > 0 && _conflicts.Count > 0)
            {
                var give = _conflicts.Values.SelectMany(c => c.f.Inner.Concat(new[] { c.f.Key })).Where(k => k != _last && _guess.Remove(k)).ToList();
                foreach (var k in give) SetAuto(k, true);
                if (give.Count > 0) { Solve(); return; }
            }
            _limiting.Stop(); _limiting.Start();
        }

        /// <summary>Allowed range of every plate size, seen with the other values as they are now.</summary>
        void ShowLimits()
        {
            foreach (var f in _fields.Where(x => x.Inner != null && _ranges.ContainsKey(x.Key))) LimitsOf(f);
        }
        /// <summary>All bolt values of a plate size are automatic, so the bolts can follow it within a range.</summary>
        bool BoltsFollow(FieldDef f) => f.Inner.All(k => !_auto.TryGetValue(k, out var a) || a.IsChecked == true);
        /// <summary>"350…760"; only the ends that something really stops.</summary>
        static string Span(double lo, double hi) => double.IsInfinity(hi) ? lo > 0 ? "≥ " + U.F(lo) : "" : lo > 0 ? $"{U.F(lo)}…{U.F(hi)}" : "≤ " + U.F(hi);
        void LimitsOf(FieldDef f)
        {
            try
            {
                if (!BoltsFollow(f)) { _limits.Remove(f.Key); _ranges[f.Key].Text = ""; _ranges[f.Key].ToolTip = null; return; }
                var auto = AutoKeys; auto.Add(f.Key);
                var p = _size.Solve(_host.Defaults(), Values, auto);
                var r = _size.Range(p, f, auto); _limits[f.Key] = r;
                if (_ranges[f.Key].Foreground == Brushes.DimGray) _ranges[f.Key].Text = Span(r.lo, r.hi);
                _ranges[f.Key].ToolTip = string.Join("\n", new[] { r.loWhy, r.hiWhy }.Where(x => x != null).Select(Lang.T));
            }
            catch (Exception ex) { Log.Write("Plate size limits: " + ex); }
        }

        /// <summary>Brings a typed plate size back into its range and says what limits it, only while all its bolt values are automatic
        /// (sizes set by hand are never changed, Conflicts reports them). True when a value was changed.</summary>
        bool Limit(string key)
        {
            if (_host == null) return false;
            bool changed = false;
            foreach (var f in _fields.Where(x => x.Inner != null && (key == null || x.Key == key) && _auto.TryGetValue(x.Key, out var a) && a.IsChecked != true && BoltsFollow(x)).ToList())
            {
                if (_limiting.IsEnabled || !_limits.ContainsKey(f.Key)) LimitsOf(f);
                if (!_limits.TryGetValue(f.Key, out var r)) continue;
                Read(); double v = Values.D(f.Key), w = Math.Max(r.lo, Math.Min(r.hi, v));
                if (Math.Abs(v - w) < 0.51) continue;
                _loading = true; try { SetInput(f, U.F(w)); } finally { _loading = false; }
                _typed = null; Solve(); changed = true;
                var why = v < w ? r.loWhy : r.hiWhy;
                _ranges[f.Key].Foreground = Look.For(Severity.Warning);
                _ranges[f.Key].Text = Span(r.lo, r.hi) + ". " + Lang.T("Set to the nearest allowed size") + (why == null ? "" : ". " + Lang.T(why));
            }
            return changed;
        }

        /// <summary>The values a template keeps: what is in the window, without derived (info) values.</summary>
        public ParamSet TemplateValues()
        {
            var v = new ParamSet();
            foreach (var f in _fields.Where(x => x.Kind != FieldKind.Info)) v[f.Key] = Values.S(f.Key);
            return v;
        }

        /// <summary>True when the window differs from its template (a fixed value or an Auto tick changed).</summary>
        public bool DiffersFromTemplate(ConnTemplate t)
        {
            if (t == null) return false;
            var auto = AutoKeys; var ta = AutoOf(t);
            foreach (var f in _fields.Where(x => x.Kind != FieldKind.Info))
            {
                if (auto.Contains(f.Key) != ta.Contains(f.Key)) return true;
                if (!auto.Contains(f.Key) && !Same(Values.S(f.Key), t.Values.S(f.Key))) return true;
            }
            return false;
        }

        internal static bool Same(string a, string b) =>
            U.TryParse(a, out var x) && U.TryParse(b, out var y) ? Math.Abs(x - y) < 1e-6 : (a ?? "") == (b ?? "");

        void Read()
        {
            foreach (var f in _fields)
            {
                var el = _inputs[f.Key];
                if (el is TextBox tb) Values[f.Key] = U.TryParse(tb.Text, out var d) ? d.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : tb.Text;
                else if (el is ComboBox cb) Values[f.Key] = cb.SelectedIndex >= 0 && cb.SelectedIndex < f.Options.Count ? f.Options[cb.SelectedIndex] : "";
                else if (el is CheckBox ch) Values.Set(f.Key, ch.IsChecked == true);
            }
            if (_auto.Count > 0) Values[HandKey] = string.Join(",", _auto.Where(kv => kv.Value.IsChecked != true).Select(kv => kv.Key));
            if (_tplBox != null)
            {
                var t = CurrentTemplate;
                if (t != null) Values[Templates.Key] = t.Name; else Values.Remove(Templates.Key);
            }
        }

        /// <summary>Errors and warnings only ↔ every check.</summary>
        /// <summary>Window pictures (UiShots): types a number as the user does and leaves the field (done) or not; returns what the window shows.</summary>
        internal string Type(string key, string text, bool done)
        {
            var tb = (TextBox)_inputs[key]; tb.Text = text;
            if (done) { Take(); Limit(key); }
            return $"{text}{(done ? " + Enter" : "")} → field {tb.Text}, present size {Values.S(key)}, button {(_ok.IsEnabled ? "on" : "off")}, \"{string.Concat(_sum.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text))}\"";
        }
        /// <summary>Test (UiSizes): the fields set by hand.</summary>
        internal string ByHand => string.Join(",", _fields.Where(f => f.Kind == FieldKind.Number && _auto.TryGetValue(f.Key, out var a) && a.IsChecked != true).Select(f => f.Key));
        /// <summary>Test (UiFields): sets a field as the user does; every value in the window; the fields without Auto.</summary>
        internal void Put(string key, string v) { if (_inputs[key] is TextBox) Type(key, U.TryParse(v, out var d) ? U.F(d) : v, true); else SetInput(_fields.First(f => f.Key == key), v); }
        internal bool TickAuto(string key) { if (!_auto.TryGetValue(key, out var a)) return false; a.IsChecked = true; return true; }
        internal bool Shows(string key) => _inputs[key].IsEnabled && _fields.First(f => f.Key == key).Applies(_fields, Values);
        internal Dictionary<string, string> Now() { Read(); return _fields.Where(f => f.Kind != FieldKind.Info).ToDictionary(f => f.Key, f => Values.S(f.Key)); }
        internal HashSet<string> Hand() => new HashSet<string>(_auto.Where(kv => kv.Value.IsChecked != true).Select(kv => kv.Key));
        /// <summary>Test (UiFields): the size as the model takes it; the note under a plate size.</summary>
        internal string Taken(string key) { Read(); var p = new ParamSet(Values); _evaluate(p); return p.S(key); }
        internal string Note(string key) => _ranges.TryGetValue(key, out var r) ? r.Text : "";
        internal string Failed() { Read(); return string.Join(" | ", _evaluate(new ParamSet(Values)).Where(c => c.Level == Severity.Error).Select(c => c.Text)); }
        internal bool Agrees => _conflicts.Count == 0;
        internal bool Ready { get { Read(); return _ok.IsEnabled && _conflicts.Count == 0; } }
        internal (double lo, double hi)? RangeOf(string key) { LimitsOf(_fields.First(f => f.Key == key)); return _limits.TryGetValue(key, out var r) ? (r.lo, r.hi) : ((double, double)?)null; }
        internal void ToggleChecks() { _allChecks = !_allChecks; Refresh(); }

        /// <summary>Text of a failed "sizes add up" check → the plate size, what was typed and what the bolts give.</summary>
        readonly Dictionary<string, (FieldDef f, double typed, double real)> _conflicts = new Dictionary<string, (FieldDef, double, double)>();
        /// <summary>Text of a failed check about a number that cannot be a size → its field.</summary>
        readonly Dictionary<string, FieldDef> _slips = new Dictionary<string, FieldDef>(); ParamSet _usual;
        void Slips(List<Check> checks, Dictionary<string, string> typed)
        {
            _slips.Clear(); if (_host == null) return; _usual = _usual ?? _host.Defaults();
            foreach (var f in _fields.Where(f => typed.ContainsKey(f.Key) && f.Applies(_fields, Values) && !(_auto.TryGetValue(f.Key, out var a) && a.IsChecked == true)).Reverse())
            {
                double usual = _usual.D(f.Key); if (!(f.Slip(typed[f.Key], usual) is string what)) continue;
                var c = new Check(Severity.Error, f.Named(_numbers) + ": " + (string.IsNullOrWhiteSpace(typed[f.Key]) ? "" : "«" + typed[f.Key].Trim() + "» ") + Lang.T(what) + (f.Inner == null || usual > 0 ? ". " + Lang.T("Usual here") + ": " + U.F(usual) : ""));
                checks.Insert(0, c); _slips[c.Text] = f;
            }
        }
        /// <summary>Plate sizes set by hand that differ from what the bolt rows, pitches and edges give.</summary>
        void Conflicts(List<Check> checks, Dictionary<string, double> typed)
        {
            _conflicts.Clear();
            foreach (var f in _fields.Where(x => x.Inner != null && typed.ContainsKey(x.Key)))
            {
                double a = typed[f.Key], b = Values.D(f.Key);
                if (Math.Abs(a - b) <= 1) continue;
                var c = new Check(Severity.Error, f.Named(_numbers) + " " + U.F(a) + ": " + Lang.T("the sizes set by hand do not add up, the bolts and edges give") + " " + U.F(b) + ". " + Lang.T("Change one of them or tick Auto."));
                checks.Insert(0, c); _conflicts[c.Text] = (f, a, b);
            }
        }

        /// <summary>One line of the list. A failed check: what it means, what has happened, the numbers; a click shows the sizes it depends on.</summary>
        FrameworkElement Said(Check c)
        {
            if (Plain.Of(c) == Meaning.None) return new TextBlock { Text = Look.Mark(c.Level) + "  " + Lang.T(c.Text), Foreground = Look.For(c.Level), TextWrapping = TextWrapping.Wrap };
            var sp = Look.Said(c); sp.Background = Brushes.Transparent; sp.Cursor = System.Windows.Input.Cursors.Hand; sp.ToolTip = Lang.T("Click: shows the sizes to change");
            sp.MouseLeftButtonUp += (s, e) => { try { Lead(c); } catch (Exception ex) { Log.Write("Lead: " + ex); } };
            return sp;
        }

        /// <summary>Lights up the fields that decide a failed check and the dimension of the first one on the sketch (Pavel 2026-12-24).</summary>
        internal void Lead(Check c)
        {
            Take(); Read(); List<string> keys;
            Mouse(true);
            try { keys = _slips.TryGetValue(c.Text, out var slip) ? new List<string> { slip.Key } : _conflicts.TryGetValue(c.Text, out var plate) ? new List<string> { plate.f.Key } : _size.Causes(new ParamSet(Values), c); }
            finally { Mouse(false); }
            Unlit();
            if (keys.Count == 0)
            {
                _fixNote.Foreground = Look.For(Severity.Warning); _fixNote.Text = Lang.T("No single size changes this: it depends on the beam, the column or the type."); _fixNote.Visibility = Visibility.Visible; return;
            }
            _fixNote.Visibility = Visibility.Collapsed;
            foreach (var k in keys) _kept.Add(k); ShowRows();
            _inputs[keys[0]].Focus(); SetActive(keys[0]);
            foreach (var k in keys) { _rows[k].Background = ActiveBrush; _lit.Add(k); }
            _rows[keys[0]].BringIntoView();
        }
        void Unlit()
        {
            foreach (var k in _lit.Where(k => k != _active)) _rows[k].Background = _fields.First(x => x.Key == k).Main ? MainBrush : null;
            _lit.Clear();
        }
        static readonly Brush ActiveBrush = new SolidColorBrush(Color.FromRgb(0xff, 0xe3, 0xcf));

        bool _busy;
        void Refresh()
        {
            if (_busy) return; _busy = true;
            try
            {
                Read();
                List<Check> checks;
                var typed = _host == null ? new Dictionary<string, double>() : _fields.Where(x => x.Inner != null && _auto.TryGetValue(x.Key, out var ta) && ta.IsChecked != true && U.TryParse(Values.S(x.Key), out _)).ToDictionary(x => x.Key, x => Values.D(x.Key));
                var numbers = _fields.Where(x => x.Kind == FieldKind.Number).ToDictionary(x => x.Key, x => ((TextBox)_inputs[x.Key]).Text);
                try { checks = _evaluate(Values); Conflicts(checks, typed); }
                catch (Exception ex) { checks = new List<Check> { new Check(Severity.Error, ex.Message) }; }
                Slips(checks, numbers);
                ShowRows();
                foreach (var f in _fields.Where(x => x.Kind == FieldKind.Info))
                    ((TextBlock)_inputs[f.Key]).Text = U.TryParse(Values.S(f.Key), out var v) ? U.F(v) : Lang.T(Values.S(f.Key)); // 357.99999 → 358
                // a plate size that follows its bolts shows the present result
                if (_host != null)
                    foreach (var f in _fields.Where(x => x.Inner != null && _auto.TryGetValue(x.Key, out var sa) && sa.IsChecked == true))
                    { bool was = _loading; _loading = true; try { SetInput(f, Values.S(f.Key)); } finally { _loading = was; } }
                _checks.Children.Clear();
                foreach (var c in checks.Where(x => _allChecks || x.Level >= Severity.Warning).OrderByDescending(x => x.Level))
                {
                    var line = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                    if (_host != null && c.Level >= Severity.Warning)
                    {
                        bool stuck = _stuck.Contains(AutoSize.Rule(c));
                        var fix = new Button { Content = Lang.T(stuck ? "What can be done" : "Fix"), Padding = new Thickness(8, 0, 8, 0), Margin = new Thickness(8, 0, 4, 0), VerticalAlignment = VerticalAlignment.Top, FontSize = 11, Focusable = false,
                            ToolTip = Lang.T(stuck ? "No sizes meet this requirement: other types, or what to verify" : "Finds the nearest sizes that meet this requirement, also changes values typed by hand") };
                        string text = c.Text; fix.Click += (s, e) => Fix(text);
                        DockPanel.SetDock(fix, Dock.Right); line.Children.Add(fix);
                    }
                    line.Children.Add(Said(c));
                    _checks.Children.Add(line);
                }
                _checksBox.Visibility = _checks.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                _checksScroll.MaxHeight = Math.Max(90, Math.Min(_allChecks ? 240 : 140, SystemParameters.WorkArea.Height * 0.25));
                _more.Text = Lang.T(_allChecks ? "Hide passed checks" : "Show all checks");
                _ok.IsEnabled = !checks.Any(c => c.Level == Severity.Error);
                _anyway.Visibility = !_ok.IsEnabled && !_tplEdit && checks.All(c => c.Level != Severity.Error || c.Norm) ? Visibility.Visible : Visibility.Collapsed;
                var stop = checks.Where(c => c.Level == Severity.Error).OrderBy(c => c.Norm).ToList();
                _why.Visibility = _ok.IsEnabled ? Visibility.Collapsed : Visibility.Visible;
                if (!_ok.IsEnabled)
                    _why.Text = Lang.T(Plain.Word(Plain.Of(stop[0]))) + ": " + Plain.Say(stop[0].Text).head + (stop.Count > 1 ? " (+" + (stop.Count - 1) + ")" : "") + (_anyway.Visibility == Visibility.Visible ? ". " + Lang.T("Change the sizes or press Build anyway.") : "");
                _ok.ToolTip = _ok.IsEnabled ? null : _why.Text;
                _sum.Inlines.Clear(); bool all = true;
                foreach (var m in new[] { Meaning.Build, Meaning.Norm, Meaning.Advice })
                {
                    var l = checks.Where(c => Plain.Of(c) == m).ToList(); if (l.Count == 0) continue;
                    _sum.Inlines.Add(new System.Windows.Documents.Run((all ? "" : "    ") + Plain.Mark(m) + " " + Lang.T(Plain.Word(m)) + ": " + l.Count) { Foreground = Look.For(l.Max(c => c.Level)) }); all = false;
                }
                if (all) _sum.Inlines.Add(new System.Windows.Documents.Run(Look.Mark(Severity.Ok) + " " + Lang.T("All checks passed") + ": " + checks.Count(c => c.Level == Severity.Ok)) { Foreground = Look.For(Severity.Ok) });
                DrawSketch(); // bolt rows follow the typed numbers
                if (_tplNote != null)
                {
                    var t = CurrentTemplate;
                    _tplNote.Text = t == null ? "" : DiffersFromTemplate(t) ? Lang.T("Changed against the template") : "";
                    _tplNote.Foreground = new SolidColorBrush(Color.FromRgb(0xb3, 0x6b, 0x00));
                }
            }
            finally { _busy = false; }
        }
    }

    /// <summary>Small one-line text input dialog.</summary>
    public static class Prompt
    {
        public static string Ask(Window owner, string title, string label, string value)
        {
            var w = new Window { Title = title, Owner = owner, SizeToContent = SizeToContent.WidthAndHeight, ResizeMode = ResizeMode.NoResize,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = Look.Font };
            var sp = new StackPanel { Margin = new Thickness(12) };
            sp.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 0, 0, 4) });
            var tb = new TextBox { Text = value, Width = 260, Padding = new Thickness(2) };
            sp.Children.Add(tb);
            var bp = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
            var ok = new Button { Content = "OK", Width = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
            var cancel = new Button { Content = Lang.T("Cancel"), Width = 80, IsCancel = true };
            ok.Click += (s, e) => w.DialogResult = true;
            bp.Children.Add(ok); bp.Children.Add(cancel); sp.Children.Add(bp);
            w.Content = sp;
            w.Loaded += (s, e) => { tb.Focus(); tb.SelectAll(); };
            return w.ShowDialog() == true ? tb.Text : null;
        }
    }
}
