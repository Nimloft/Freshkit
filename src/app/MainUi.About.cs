// Freshkit - the About window (opened from the logo): version, publisher and links.
using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Freshkit
{
    internal static class Publisher
    {
        public const string Name = "Nimloft", Website = "https://nimloft.com/", Releases = "https://github.com/Nimloft/Freshkit/releases",
            Community = "https://discord.gg/9C76hdZ5qu", Donate = "https://ko-fi.com/nimloft";

        /// The Nimloft mark (docs/branding/nimloft-mark.svg) as vector art. Its colours are the same in light and dark mode.
        public static ImageSource Mark()
        {
            var orange = Gradient("#FF8A5C", "#FF5A3C"); var violet = Gradient("#A294FF", "#7A6AF5");
            var group = new DrawingGroup();
            group.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, 48, 48))));
            group.Children.Add(new GeometryDrawing(null, Stroke(orange, 6), Geometry.Parse("M8,21 L24,8 L40,21")));
            group.Children.Add(new GeometryDrawing(null, Stroke(violet, 6.5), Geometry.Parse("M14,41 L14,31.5 A10,10 0 0 1 34,31.5 L34,41")));
            group.Children.Add(new GeometryDrawing(orange, null, new EllipseGeometry(new Point(24, 32.5), 3, 3)));
            var image = new DrawingImage(group); image.Freeze(); return image;
        }

        static Brush Gradient(string top, string bottom)
        {
            return new LinearGradientBrush((Color)ColorConverter.ConvertFromString(top), (Color)ColorConverter.ConvertFromString(bottom), 90);
        }
        static Pen Stroke(Brush brush, double width)
        {
            return new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        }
    }

    internal sealed partial class MainUi
    {
        void InitAbout() { Click("BtnAbout", delegate { ShowAbout(); }); }

        void ShowAbout()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
            row.Children.Add(new Image { Source = Publisher.Mark(), Width = 36, Height = 36, Margin = new Thickness(0, 0, 12, 0) });
            var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontSize = 14 };
            text.Inlines.Add(new Run("Published by "));
            text.Inlines.Add(AboutLink(Publisher.Name, Publisher.Website));
            row.Children.Add(text);

            var links = new TextBlock { TextWrapping = TextWrapping.Wrap };
            links.Inlines.Add(AboutLink("Releases on GitHub", Publisher.Releases));
            links.Inlines.Add(new Run("  ·  "));
            links.Inlines.Add(AboutLink("Discord", Publisher.Community));
            links.Inlines.Add(new Run("  ·  "));
            links.Inlines.Add(AboutLink("Donate", Publisher.Donate));

            string version = typeof(MainUi).Assembly.GetName().Version.ToString(3);
            ShowDialog("Freshkit " + version, "Sets up a new or reinstalled Windows 11 PC in one go. Free and open source under the MIT licence.", "Close", null, null, row, links);
        }

        Hyperlink AboutLink(string label, string target)
        {
            var link = new Hyperlink(new Run(label)) { NavigateUri = new Uri(target), Foreground = (Brush)Window.FindResource("Accent"), ToolTip = target };
            link.RequestNavigate += delegate(object sender, System.Windows.Navigation.RequestNavigateEventArgs e)
            {
                e.Handled = true;
                try { Host.Open(target); } catch (Exception ex) { Info("Couldn't open the link", target + "\n\n" + ex.Message); }
            };
            return link;
        }
    }
}
