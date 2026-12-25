using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Autodesk.Revit.DB;

namespace Ook.Steel.Core.UI
{
    /// <summary>Names of the dimension types used by the button "Dimensions", the last one first, kept between Revit sessions (per Windows user).
    /// Names, not ids: projects made from one template have the same types.</summary>
    static class LastDimType
    {
        static string PathName => TestPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ook", "SteelConnections", "last-dimension-types.txt");
        /// <summary>Tests use another file, so the user's choice stays.</summary>
        public static string TestPath;
        static List<string> Read()
        {
            try { return File.Exists(PathName) ? File.ReadAllLines(PathName).Where(l => l.Trim().Length > 0).ToList() : new List<string>(); }
            catch (Exception ex) { Log.Write("Last dimension type: " + ex.Message); return new List<string>(); }
        }
        /// <summary>The type used last among these of the project; null = ask.</summary>
        public static DimensionType Of(List<DimensionType> types) => Read().Select(n => types.FirstOrDefault(t => t.Name == n)).FirstOrDefault(t => t != null);
        public static void Set(string name)
        {
            try { Directory.CreateDirectory(Path.GetDirectoryName(PathName)); File.WriteAllLines(PathName, new[] { name }.Concat(Read().Where(n => n != name)).Take(20)); }
            catch (Exception ex) { Log.Write("Last dimension type: " + ex.Message); }
        }
    }

    /// <summary>First run of the button "Dimensions" and its line "Dimension Type": the dimension types of the project.</summary>
    class DimensionTypeWindow : Window
    {
        public string Key { get; private set; }

        public DimensionTypeWindow(List<ScheduleOffer> types, string present)
        {
            Title = Lang.T("Dimension type"); FontFamily = Look.Font; SizeToContent = SizeToContent.WidthAndHeight; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Look.OwnByRevit(this);
            var sp = new StackPanel { Margin = new Thickness(12), Width = 360 };
            var list = new ListBox { MaxHeight = 260, MinHeight = 90, ItemsSource = types.Select(t => new TextBlock { Text = t.Label, Tag = t.Key, Padding = new Thickness(2) }).ToList(), SelectedIndex = Math.Max(0, types.FindIndex(t => t.Key == present)) };
            sp.Children.Add(list);
            sp.Children.Add(new TextBlock { Text = Lang.T("The button Dimensions uses this type until the file is closed. To change it: the arrow under the button. To remove the dimensions, select them in the view and delete them."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
            var bar = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
            var ok = new Button { Content = "OK", MinWidth = 80, IsDefault = true, Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(8, 3, 8, 3) };
            var cancel = new Button { Content = Lang.T("Cancel"), MinWidth = 80, IsCancel = true, Padding = new Thickness(8, 3, 8, 3) };
            void Take() { if (list.SelectedItem is TextBlock t) { Key = (string)t.Tag; DialogResult = true; } }
            ok.Click += (s, e) => Take(); list.MouseDoubleClick += (s, e) => Take();
            bar.Children.Add(ok); bar.Children.Add(cancel); sp.Children.Add(bar); Content = sp;
            Loaded += (s, e) => { list.ScrollIntoView(list.SelectedItem); list.Focus(); };
        }
    }
}
