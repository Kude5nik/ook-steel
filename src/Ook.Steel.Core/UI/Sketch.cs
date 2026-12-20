using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace Ook.Steel.Core.UI
{
    /// <summary>Tiny vector sketch (viewBox 330 x 220) used for subtype previews and ribbon icons.</summary>
    public class Sketch
    {
        public const double W = 330, H = 220;
        public static readonly Color Ink = Color.FromRgb(0x10, 0x13, 0x1a), Plate = Color.FromRgb(0xc1, 0x12, 0x1f), Bolt = Color.FromRgb(0x0b, 0x4f, 0x8a);
        readonly List<System.Func<Shape>> _items = new List<System.Func<Shape>>();

        public Sketch Rect(double x, double y, double w, double h, Color c, bool fill = false, double sw = 2)
        {
            _items.Add(() => { var r = new Rectangle { Width = w, Height = h, Stroke = new SolidColorBrush(c), StrokeThickness = sw };
                if (fill) r.Fill = new SolidColorBrush(Color.FromArgb(0x50, c.R, c.G, c.B));
                Canvas.SetLeft(r, x); Canvas.SetTop(r, y); return r; });
            return this;
        }
        public Sketch Solid(double x, double y, double w, double h, Color c)
        {
            _items.Add(() => { var r = new Rectangle { Width = w, Height = h, Fill = new SolidColorBrush(c) }; Canvas.SetLeft(r, x); Canvas.SetTop(r, y); return r; });
            return this;
        }
        public Sketch Line(double x1, double y1, double x2, double y2, Color c, double sw = 1.5, bool dashed = false)
        {
            _items.Add(() => { var l = new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = new SolidColorBrush(c), StrokeThickness = sw };
                if (dashed) l.StrokeDashArray = new DoubleCollection { 4, 3 };
                return l; });
            return this;
        }
        public Sketch Dot(double cx, double cy, double r, Color c)
        {
            _items.Add(() => { var e = new Ellipse { Width = 2 * r, Height = 2 * r, Fill = new SolidColorBrush(c) }; Canvas.SetLeft(e, cx - r); Canvas.SetTop(e, cy - r); return e; });
            return this;
        }

        public FrameworkElement ToElement(double width)
        {
            var c = new Canvas { Width = W, Height = H, Background = new SolidColorBrush(Color.FromRgb(0xf3, 0xf5, 0xf8)), ClipToBounds = true };
            foreach (var f in _items) c.Children.Add(f());
            return new Viewbox { Child = c, Width = width, Height = width * H / W, Stretch = Stretch.Uniform };
        }

        public BitmapSource ToBitmap(int px)
        {
            var el = ToElement(px);
            var host = new Border { Width = px, Height = px, Child = el, Background = Brushes.Transparent };
            host.Measure(new Size(px, px)); host.Arrange(new Rect(0, 0, px, px)); host.UpdateLayout();
            var bmp = new RenderTargetBitmap(px, px, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(host);
            bmp.Freeze();
            return bmp;
        }

        /// <summary>Column on the left, beam on the right (common background of beam-to-column sketches).</summary>
        public static Sketch ColumnBeam(double beamStartX = 120)
        {
            var s = new Sketch();
            s.Rect(40, 10, 70, 200, Ink).Line(49, 10, 49, 210, Ink).Line(101, 10, 101, 210, Ink);
            s.Rect(beamStartX, 70, 330 - beamStartX + 5, 80, Ink).Line(beamStartX, 77, 330, 77, Ink).Line(beamStartX, 143, 330, 143, Ink);
            return s;
        }

        /// <summary>Column seen from the flange tips (web in the middle, dashed), beam on the right framing into the web.</summary>
        public static Sketch ColumnWebBeam(double beamStartX = 122)
        {
            var s = new Sketch();
            s.Rect(40, 10, 70, 200, Ink).Line(73, 10, 73, 210, Ink, 1.5, true).Line(77, 10, 77, 210, Ink, 1.5, true);
            s.Rect(beamStartX, 70, 330 - beamStartX + 5, 80, Ink).Line(beamStartX, 77, 330, 77, Ink).Line(beamStartX, 143, 330, 143, Ink);
            return s;
        }
    }
}
