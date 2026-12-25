using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.UI
{
    /// <summary>"What can be done" (Pavel 2026-12-24): where no sizes meet a check, the window says what is left: another type for these members, or
    /// the connection as it is and what to verify then. The plugin never changes the beam; it only says from which depth on the type would fit.</summary>
    public static class Remedy
    {
        /// <summary>What to verify by calculation when a check stays failed. The texts of the checks are English inside the plugin.</summary>
        internal static string Verify(Check c)
        {
            string t = c.Text; bool Has(params string[] w) => w.Any(x => t.IndexOf(x, StringComparison.OrdinalIgnoreCase) >= 0);
            if (c.Level == Severity.Error) return c.Norm
                ? "It breaks a limit of the norm, and a calculation by the usual formulas does not cover it. \"Build anyway\" is there, but another type is the better way."
                : "It cannot be built as it is: parts would meet or miss each other.";
            if (Has("torsional restraint")) return "Verify the beam for lateral torsional buckling with an end that is not fully held against twisting (EN 1993-1-1, 6.3.2; SCI P358).";
            if (Has("Bolt line from")) return "Verify the plate between the weld and the bolts for bending and lateral torsional buckling (SCI P358).";
            if (Has("clears", "tightening", "wrench")) return "Make sure that the bolts can be placed and tightened there, for example from the other side or before the next part is fitted.";
            if (Has("weld")) return "Verify the welds (EN 1993-1-8, 4.5).";
            if (Has("4t + 40", "14t", "8t", "12t")) return "Verify the plate between the bolts for local buckling, and mind corrosion in the gap (EN 1993-1-8, Table 3.3).";
            if (Has("d0")) return "Verify the bolts for bearing and the plate for block tearing (EN 1993-1-8, Table 3.4 and 3.10.2).";
            return "Verify by calculation what this requirement protects.";
        }

        /// <summary>The window. Returns the type to go to, or null: the sizes window stays.</summary>
        internal static IConnectionType Ask(Window owner, Check check, TemplateHost host, bool rigid, List<Check> clash = null)
        {
            var others = new List<(IConnectionType type, string why)>(); double? depth = null;
            try { System.Windows.Input.Mouse.OverrideCursor = System.Windows.Input.Cursors.Wait; if (host.Others != null) others = host.Others(check); depth = host.Deeper?.Invoke(check); }
            catch (Exception ex) { Log.Write("What can be done: " + ex); }
            finally { System.Windows.Input.Mouse.OverrideCursor = null; }

            IConnectionType go = null;
            var w = new Window { Title = Lang.T("What can be done"), Owner = owner, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = Look.Font };
            var sp = new StackPanel { Margin = new Thickness(16) };
            TextBlock Line(string s, double top = 0, bool bold = false, Brush ink = null)
            {
                var b = new TextBlock { Text = s, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal };
                if (ink != null) b.Foreground = ink; sp.Children.Add(b); return b;
            }
            sp.Children.Add(Look.Said(check));
            Line(Lang.T("No sizes of this type meet the requirement for these members."), 6);
            if (clash != null && clash.Count > 0)
            {
                Line(Lang.T("Sizes that meet it break another requirement:"), 6);
                foreach (var c in clash.Take(2)) sp.Children.Add(Look.Said(c));
            }
            if (depth is double h) Line(Lang.T("This type fits a beam from about") + " " + U.F(h) + " " + Lang.T("mm deep. The plugin does not change the beam."), 6);

            Line("1. " + Lang.T("Take another type"), 14, true);
            if (host.Others == null) Line(Lang.T("Go back and choose it on the cards."), 2, false, Brushes.DimGray);
            else if (others.Count == 0) Line(Lang.T(rigid ? "No other rigid type passes all checks for these members." : "No other pinned type passes all checks for these members."), 2, false, Brushes.DimGray);
            foreach (var (type, why) in others)
            {
                var text = new StackPanel();
                text.Children.Add(new TextBlock { Text = (Registry.Code(type.Kind) is string code ? code + " · " : "") + Lang.T(type.Title), TextWrapping = TextWrapping.Wrap });
                if (why != null) text.Children.Add(new TextBlock { Text = Lang.T(why), TextWrapping = TextWrapping.Wrap, Foreground = Brushes.DimGray, FontSize = 11 });
                var b = new Button { Content = text, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(10, 5, 10, 5), HorizontalContentAlignment = HorizontalAlignment.Left };
                b.Click += (s, e) => { go = type; w.DialogResult = true; };
                sp.Children.Add(b);
            }

            Line("2. " + Lang.T("Keep this type as it is"), 14, true);
            Line(Lang.T(Verify(check)), 2);
            var keep = new Button { Content = Lang.T("Back to the sizes"), IsCancel = true, IsDefault = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Right };
            sp.Children.Add(keep); w.Content = sp;
            return w.ShowDialog() == true ? go : null;
        }

        /// <summary>"Fix" has found several ways: the user takes one. Returns its number, -1: none.</summary>
        internal static int Choose(Window owner, Check check, List<string> ways)
        {
            int pick = -1;
            var w = new Window { Title = Lang.T("Fix"), Owner = owner, Width = 560, SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = owner.FontFamily, FontSize = owner.FontSize };
            var sp = new StackPanel { Margin = new Thickness(16) };
            if (check != null) sp.Children.Add(Look.Said(check));
            sp.Children.Add(new TextBlock { Text = Lang.T("Each of these changes meets the requirement and breaks no other one:"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
            for (int i = 0; i < ways.Count; i++)
            {
                int n = i;
                var b = new Button { Content = new TextBlock { Text = ways[i], TextWrapping = TextWrapping.Wrap }, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(10, 6, 10, 6), HorizontalContentAlignment = HorizontalAlignment.Left };
                b.Click += (s, e) => { pick = n; w.DialogResult = true; };
                sp.Children.Add(b);
            }
            sp.Children.Add(new Button { Content = Lang.T("Cancel"), IsCancel = true, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Right });
            w.Content = sp; w.ShowDialog();
            return pick;
        }
    }
}

namespace Ook.Steel.Core
{
    public static partial class Flow
    {
        /// <summary>"What can be done": types of the same kind (pinned or rigid) that pass more checks with their automatic sizes, the best first.
        /// find: the types that suit the members, with their geometry (read when the user asks).</summary>
        static void OfferOthers(UI.TemplateHost host, Document doc, IConnectionType type, object ctx, Func<Dictionary<IConnectionType, object>> find)
        {
            host.Others = check =>
            {
                var fit = find().Where(kv => kv.Key.Kind != type.Kind && Registry.IsRigid(kv.Key) == Registry.IsRigid(type)).ToDictionary(kv => kv.Key, kv => kv.Value);
                var best = Registry.Recommend?.Invoke(fit.Keys, t => fit[t]) ?? new Dictionary<string, string>();
                var clock = System.Diagnostics.Stopwatch.StartNew(); var res = new List<(IConnectionType type, string why, int bad)>();
                foreach (var t in fit.Keys.OrderBy(t => best.ContainsKey(t.Kind) ? 0 : Registry.Rare.Contains(t.Kind) ? 2 : 1))
                {
                    if (clock.ElapsedMilliseconds > 6000) break;
                    try
                    {
                        var bad = t.Evaluate(fit[t], AutoSize.Defaults(t, doc, fit[t])).Where(c => c.Level >= Severity.Warning).ToList();
                        if (bad.Count == 0) res.Add((t, best.TryGetValue(t.Kind, out var why) ? why : null, 0));
                    }
                    catch (OokException) { }
                }
                Log.Write($"What can be done, {Registry.Code(type.Kind)}: {check.Text}: " + string.Join(", ", res.Select(r => Registry.Code(r.type.Kind))) + $", {clock.ElapsedMilliseconds} ms");
                return res.Take(4).Select(r => (r.type, r.why)).ToList();
            };
            host.Deeper = check => Registry.Deeper?.Invoke(doc, type, ctx, check);
        }
    }
}
