using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ook.Steel.Core.UI
{
    /// <summary>
    /// Plain messages of the plugin (Pavel 2026-12-22): an information window in the plugin's own style, never Revit's yellow warning
    /// triangle. Info = blue "i", errors = red "!". Short success notes are a toast that closes by itself and blocks nothing.
    /// Choices with several answers stay Revit TaskDialogs with command links (they have no icon).
    /// </summary>
    public static class Msg
    {
        static readonly Color Blue = Color.FromRgb(0x1f, 0x6f, 0xc5), Red = Color.FromRgb(0xc1, 0x12, 0x1f);

        /// <param name="owner">the plugin window it is shown from (else Revit's main window)</param>
        public static void Info(string text, string title = null, Window owner = null) => Show(text, title, false, owner);
        public static void Error(string text, string title = null, Window owner = null) => Show(text, title, true, owner);
        /// <summary>A question with one way to go on: true when that button is pressed, false for Cancel and Esc.</summary>
        public static bool Ask(string text, string yes, string title = null, Window owner = null) => Show(text, title, false, owner, yes);

        static FrameworkElement Badge(bool error, double size)
        {
            var g = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Top };
            g.Children.Add(new System.Windows.Shapes.Ellipse { Fill = new SolidColorBrush(error ? Red : Blue) });
            g.Children.Add(new TextBlock { Text = error ? "!" : "i", Foreground = Brushes.White, FontWeight = FontWeights.Bold, FontSize = size * 0.62,
                FontFamily = new FontFamily(error ? "Segoe UI" : "Georgia"), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
            return g;
        }

        /// <summary>Developer commands: messages go to the log only, nobody is there to press OK.</summary>
        public static bool Silent;

        static bool Show(string text, string title, bool error, Window owner, string yes = null)
        {
            if (Silent) { Log.Write("Message: " + (text ?? "").Replace("\n", " ")); return true; }
            try
            {
                var w = new Window { Title = title ?? "Ook", FontFamily = Look.Font, Width = 480, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize,
                    WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowInTaskbar = false };
                if (owner != null) { w.Owner = owner; w.WindowStartupLocation = WindowStartupLocation.CenterOwner; Look.FitScreen(w); } else Look.OwnByRevit(w);
                var row = new DockPanel { Margin = new Thickness(16, 16, 16, 8) };
                var b = Badge(error, 30); b.Margin = new Thickness(0, 0, 14, 0); DockPanel.SetDock(b, Dock.Left); row.Children.Add(b);
                // long reports (many skipped places) scroll; the text can be selected and copied
                var tb = new TextBox { Text = text ?? "", IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, TextWrapping = TextWrapping.Wrap,
                    FontSize = 13, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = Math.Max(200, SystemParameters.WorkArea.Height - 200) };
                row.Children.Add(tb);
                var ok = new Button { Content = yes == null ? "OK" : Lang.T("Cancel"), Padding = new Thickness(22, 4, 22, 4), IsDefault = true, IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(16, 4, 16, 14) };
                ok.Click += (s, e) => w.Close();
                bool go = yes == null; var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                if (yes != null)
                {
                    var y = new Button { Content = Lang.T(yes), Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(16, 4, 0, 14) };
                    y.Click += (s, e) => { go = true; w.Close(); }; buttons.Children.Add(y);
                }
                buttons.Children.Add(ok);
                var root = new StackPanel(); root.Children.Add(row); root.Children.Add(buttons);
                w.Content = root;
                w.Loaded += (s, e) => ok.Focus();
                w.ShowDialog(); return go;
            }
            catch (Exception ex)
            {
                Log.Write("Message window: " + ex.Message);
                if (yes == null) { Autodesk.Revit.UI.TaskDialog.Show(title ?? "Ook", text); return true; }
                var td = new Autodesk.Revit.UI.TaskDialog(title ?? "Ook") { MainContent = text, CommonButtons = Autodesk.Revit.UI.TaskDialogCommonButtons.Cancel };
                td.AddCommandLink(Autodesk.Revit.UI.TaskDialogCommandLinkId.CommandLink1, Lang.T(yes)); return td.Show() == Autodesk.Revit.UI.TaskDialogResult.CommandLink1;
            }
        }

        /// <summary>A short note at the bottom right of the screen that closes by itself after a few seconds (or on a click).</summary>
        public static void Toast(string text, int seconds = 6)
        {
            try
            {
                var w = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true,
                    SizeToContent = SizeToContent.WidthAndHeight, FontFamily = Look.Font, Background = Brushes.White, BorderBrush = new SolidColorBrush(Blue), BorderThickness = new Thickness(1.5),
                    WindowStartupLocation = WindowStartupLocation.Manual };
                try { var h = Look.RevitHwnd; if (h != IntPtr.Zero) new System.Windows.Interop.WindowInteropHelper(w).Owner = h; } catch { }
                var row = new DockPanel { Margin = new Thickness(12, 10, 16, 10) };
                var b = Badge(false, 24); b.Margin = new Thickness(0, 0, 10, 0); DockPanel.SetDock(b, Dock.Left); row.Children.Add(b);
                row.Children.Add(new TextBlock { Text = text, FontSize = 13, MaxWidth = 420, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
                w.Content = row;
                w.MouseLeftButtonUp += (s, e) => w.Close();
                w.Loaded += (s, e) =>
                {
                    var a = SystemParameters.WorkArea;
                    w.Left = a.Right - w.ActualWidth - 24; w.Top = a.Bottom - w.ActualHeight - 24;
                };
                var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
                t.Tick += (s, e) => { t.Stop(); try { w.Close(); } catch { } };
                w.Closed += (s, e) => t.Stop();
                w.Show(); t.Start();
            }
            catch (Exception ex) { Log.Write("Toast: " + ex.Message); }
        }
    }
}
