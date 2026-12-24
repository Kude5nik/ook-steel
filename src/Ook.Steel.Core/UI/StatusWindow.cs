using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ook.Steel.Core.UI
{
    /// <summary>One connection in the list of "Check all connections".</summary>
    public class StatusRow
    {
        public Severity Level; public string Name, Title, Where; public List<Check> Notes = new List<Check>();
        /// <summary>The user has looked at its notes and accepts them.</summary>
        public bool Seen;
    }

    /// <summary>Result of "Check all connections" (Pavel 2026-12-24): the connections with remarks, what has happened in each, a click shows it in the model;
    /// advice and warnings that were looked at get "Checked by me" and turn green until the connection changes.</summary>
    public class StatusWindow : Window
    {
        readonly List<StatusRow> _rows; readonly Action<StatusRow> _go; readonly Action<StatusRow, bool> _seen;
        readonly StackPanel _list = new StackPanel(); readonly TextBlock _head = new TextBlock { FontSize = 14, TextWrapping = TextWrapping.Wrap };
        readonly CheckBox _all; readonly Button _close; StatusRow _at;
        /// <summary>Rows drawn at most: a large model must not hang the window.</summary>
        const int Most = 300;
        static readonly Color Green = Color.FromRgb(96, 170, 96), Yellow = Color.FromRgb(232, 186, 40), Red = Color.FromRgb(214, 64, 52);

        public StatusWindow(List<StatusRow> rows, bool coloured, Action<StatusRow> go, Action<StatusRow, bool> seen)
        {
            _rows = rows; _go = go; _seen = seen;
            Look.OwnByRevit(this); Title = Lang.T("Check of all connections"); FontFamily = Look.Font;
            // at the right edge of the screen: the model stays in sight
            var wa = SystemParameters.WorkArea; Width = Math.Min(540, wa.Width - 16); Height = Math.Min(760, wa.Height - 16); MinWidth = 380; MinHeight = 300;
            WindowStartupLocation = WindowStartupLocation.Manual; Left = wa.Right - Width - 8; Top = wa.Top + (wa.Height - Height) / 2;

            var root = new DockPanel { Margin = new Thickness(12) };
            var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(foot, Dock.Bottom);
            _close = new Button { Content = Lang.T("Close"), Padding = new Thickness(16, 4, 16, 4), IsCancel = true, IsDefault = true }; _close.Click += (s, e) => Close();
            DockPanel.SetDock(_close, Dock.Right); foot.Children.Add(_close);
            foot.Children.Add(new TextBlock { Foreground = Brushes.DimGray, FontSize = 11, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0),
                Text = Lang.T(coloured ? "To remove the colours, open Connection Manager again." : "The active view cannot show colours; status and marks were written to the parameters.") });
            root.Children.Add(foot);
            DockPanel.SetDock(_head, Dock.Top); root.Children.Add(_head);
            var hint = new TextBlock { Text = Lang.T("Click a connection to see it in the model."), Foreground = Brushes.DimGray, FontSize = 11, Margin = new Thickness(0, 2, 0, 6) }; DockPanel.SetDock(hint, Dock.Top); root.Children.Add(hint);
            _all = new CheckBox { Content = Lang.T("Show also the connections without remarks"), Margin = new Thickness(0, 0, 0, 6) }; _all.Checked += (s, e) => Fill(); _all.Unchecked += (s, e) => Fill();
            DockPanel.SetDock(_all, Dock.Top); root.Children.Add(_all);
            root.Children.Add(new ScrollViewer { Content = _list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
            Content = root; Fill();
        }

        void Fill()
        {
            int Of(Severity l) => _rows.Count(r => r.Level == l); int bad = Of(Severity.Error), warn = Of(Severity.Warning);
            _head.Inlines.Clear();
            void Say(string s, Color c) => _head.Inlines.Add(new System.Windows.Documents.Run(s) { Foreground = new SolidColorBrush(c), FontWeight = FontWeights.SemiBold });
            _head.Inlines.Add(new System.Windows.Documents.Run(Lang.T("Connections checked") + ": " + _rows.Count + "     "));
            Say("● ", Red); _head.Inlines.Add(new System.Windows.Documents.Run(bad + "     ")); Say("● ", Yellow); _head.Inlines.Add(new System.Windows.Documents.Run(warn + "     "));
            Say("● ", Green); _head.Inlines.Add(new System.Windows.Documents.Run((_rows.Count - bad - warn).ToString()));
            _list.Children.Clear();
            var shown = _rows.Where(r => _all.IsChecked == true || r.Notes.Count > 0).OrderByDescending(r => r.Level == Severity.Error ? 2 : r.Level == Severity.Warning ? 1 : 0).ThenByDescending(r => r.Seen).ThenBy(r => r.Name, Storage.NaturalComparer.Instance).ToList();
            foreach (var r in shown.Take(Most)) _list.Children.Add(Card(r));
            if (shown.Count > Most) _list.Children.Add(new TextBlock { Text = Lang.T("More connections, not shown") + ": " + (shown.Count - Most), Foreground = Brushes.DimGray, Margin = new Thickness(4) });
            if (shown.Count == 0) _list.Children.Add(new TextBlock { Text = Lang.T("No remarks: every check passed."), Foreground = Look.For(Severity.Ok), Margin = new Thickness(4, 8, 4, 4), FontSize = 13 });
        }

        FrameworkElement Card(StatusRow r)
        {
            var sp = new StackPanel();
            var name = new TextBlock { TextWrapping = TextWrapping.Wrap }; name.Inlines.Add(new System.Windows.Documents.Run(r.Name + "   ") { FontWeight = FontWeights.Bold, FontSize = 14 }); name.Inlines.Add(new System.Windows.Documents.Run(r.Title)); sp.Children.Add(name);
            sp.Children.Add(new TextBlock { Text = r.Where, Foreground = Brushes.DimGray, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 3) });
            foreach (var c in r.Notes.Take(8)) { var l = Look.Said(c, true); l.Margin = new Thickness(0, 2, 0, 0); if (r.Seen) l.Opacity = 0.55; sp.Children.Add(l); }
            if (r.Notes.Count > 8) sp.Children.Add(new TextBlock { Text = "+" + (r.Notes.Count - 8), Foreground = Brushes.DimGray });
            if (r.Notes.Count > 0 && r.Notes.All(c => c.Level != Severity.Error))
            {
                var ok = new CheckBox { IsChecked = r.Seen, Content = Lang.T("Checked by me"), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = Lang.T("The connection turns green. The mark goes when its sizes or its remarks change.") };
                ok.Click += (s, e) => { try { _seen(r, ok.IsChecked == true); } catch (Exception ex) { Log.Write("Checked by me: " + ex); Msg.Info(Lang.T(ex.Message), null, this); } Fill(); };
                sp.Children.Add(ok);
            }
            var side = r.Level == Severity.Error ? Red : r.Level == Severity.Warning ? Yellow : Green;
            var b = new Border { Child = sp, BorderBrush = new SolidColorBrush(side), BorderThickness = new Thickness(5, 0, 0, 0), Background = new SolidColorBrush(r == _at ? Color.FromRgb(0xdc, 0xe9, 0xf7) : Color.FromRgb(0xf6, 0xf6, 0xf6)), Padding = new Thickness(10, 6, 8, 8), Margin = new Thickness(0, 0, 4, 6), Cursor = System.Windows.Input.Cursors.Hand };
            b.MouseLeftButtonUp += (s, e) =>
            {
                if (e.Handled) return; _at = r;
                try { _go(r); } catch (Exception ex) { Log.Write("Show connection: " + ex); Msg.Info(Lang.T(ex.Message), null, this); }
                Look.KeepModal(this);
                foreach (Border x in _list.Children.OfType<Border>()) x.Background = new SolidColorBrush(x == b ? Color.FromRgb(0xdc, 0xe9, 0xf7) : Color.FromRgb(0xf6, 0xf6, 0xf6));
            };
            return b;
        }
    }
}
