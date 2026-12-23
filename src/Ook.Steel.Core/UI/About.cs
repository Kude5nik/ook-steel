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

        /// <summary>The plugin in two paragraphs (Pavel 2026-12-23); the full licence is the file LICENSE of the repository.</summary>
        static void ShowTerms(DependencyObject near) => Msg.Info(
            Lang.T("Ook Steel is made to make the work of a designer easier and faster. The plugin is free and may be used without limits, also in commercial projects. It may be sold or included in commercial products only with the author's permission.")
            + "\n\n" + Lang.T("Ook Steel is a working tool and does not replace an engineer. Its results are not a basis for design decisions: these are made by qualified engineers according to local standards.")
            + "\n\n© 2026 " + Author, Lang.T("Terms of use"), Window.GetWindow(near));

        public static FrameworkElement Header(string kind)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.SemiBold, Foreground = Look.For(Severity.Warning),
                Text = Lang.T("The plugin checks only the detailing: edge distances, bolt spacing, weld legs. Verify the resistance of the connection by calculation.") });
            var line = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 11, Foreground = Brushes.DimGray, Margin = new Thickness(0, 2, 0, 0) };
            line.Inlines.Add(new Run(Lang.T("Author") + ": "));
            var me = new Hyperlink(new Run(Author)); me.Click += (s, e) => Open(AuthorUrl); line.Inlines.Add(me);
            var terms = new Hyperlink(new Run(Lang.T("Terms of use"))); terms.Click += (s, e) => ShowTerms(line); line.Inlines.Add(new Run(" · ")); line.Inlines.Add(terms);
            if (Video(kind) is string url)
            {
                var link = new Hyperlink(new Run(Lang.T("Video") + " (F1)")); link.Click += (s, e) => Open(url);
                line.Inlines.Add(new Run(" · ")); line.Inlines.Add(link);
            }
            line.Inlines.Add(new Run(" · " + Lang.T("Version") + " " + Installation.Version));
            sp.Children.Add(line);
            return new Border { Child = sp, Background = new SolidColorBrush(Color.FromRgb(0xfb, 0xf6, 0xe9)), CornerRadius = new CornerRadius(3), Padding = new Thickness(8, 4, 8, 5), Margin = new Thickness(0, 0, 0, 10) };
        }
    }
}
