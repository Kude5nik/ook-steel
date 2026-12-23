using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Ook.Steel.Core.UI
{
    /// <summary>What the plugin does not check, its author and terms (Pavel 2026-12-23), shown at the top of the dimensions window of every
    /// connection, and the video links.</summary>
    public static class About
    {
        /// <summary>The same in every language; build.sh writes it on the buttons too (Pavel 2026-12-23).</summary>
        public const string Author = "Instagram: @semko_paulo";
        const string AuthorUrl = "https://www.instagram.com/semko_paulo/";
        /// <summary>Video per connection kind; the key "" is the general one. Empty until Pavel makes them: then F1 and the link do nothing
        /// and the link is not shown.</summary>
        static readonly Dictionary<string, string> Videos = new Dictionary<string, string>();
        public static string Video(string kind) => kind != null && Videos.TryGetValue(kind, out var v) ? v : Videos.TryGetValue("", out var g) ? g : null;

        public static void Open(string url)
        {
            if (string.IsNullOrEmpty(url)) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Write("Link: " + ex.Message); }
        }

        public static FrameworkElement Header(string kind)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Foreground = Look.For(Severity.Warning),
                Text = Lang.T("Only detailing is checked. The strength of the connection depends on the forces in the members and must be verified by calculation.") });
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.DimGray, Margin = new Thickness(0, 2, 0, 0) };
            line.Inlines.Add(new Run(Lang.T("Author") + ": "));
            var me = new Hyperlink(new Run(Author)); me.Click += (s, e) => Open(AuthorUrl); line.Inlines.Add(me);
            line.Inlines.Add(new Run(" · " + Lang.T("Free for everyone, also for paid projects. Selling the plugin is not allowed without the author's consent.")));
            if (Video(kind) is string url)
            {
                var link = new Hyperlink(new Run(Lang.T("Video") + " (F1)")); link.Click += (s, e) => Open(url);
                line.Inlines.Add(new Run(" · ")); line.Inlines.Add(link);
            }
            sp.Children.Add(line);
            return new Border { Child = sp, Background = new SolidColorBrush(Color.FromRgb(0xfb, 0xf6, 0xe9)), CornerRadius = new CornerRadius(3), Padding = new Thickness(8, 4, 8, 5), Margin = new Thickness(0, 0, 0, 10) };
        }
    }
}
