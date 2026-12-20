using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DFOverlay
{
    internal sealed partial class OverlayWindow
    {
        static readonly Lazy<BitmapSource> BadgeArt = new Lazy<BitmapSource>(() => Handbook.LoadArtwork("badge"));
        static readonly Lazy<BitmapSource> FortArt = new Lazy<BitmapSource>(() => Handbook.LoadArtwork("fort"));
        static readonly Lazy<BitmapSource> CommandArt = new Lazy<BitmapSource>(() => Handbook.LoadArtwork("command"));

        static FrameworkElement IllustratedHeading(BitmapSource scene, string caption, string title, double height)
        {
            var panel = new Grid { Height = height, ClipToBounds = true,
                Background = new ImageBrush(scene) { Stretch = Stretch.UniformToFill, AlignmentY = AlignmentY.Top,
                    Viewbox = new Rect(0, .09, 1, .91) } };
            RenderOptions.SetBitmapScalingMode(panel, BitmapScalingMode.HighQuality);
            panel.Children.Add(new Border { Background = new LinearGradientBrush(
                Color.FromArgb(240, 16, 15, 18), Color.FromArgb(12, 20, 16, 20), 0) });
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(14, 7, 8, 11) };
            text.Children.Add(Label(caption, accent, 11, true));
            text.Children.Add(Label(title, ink, height > 100 ? 27 : 19, true));
            panel.Children.Add(text);
            return new Border { BorderBrush = Brush(159, 54, 61), BorderThickness = new Thickness(3, 0, 0, 0), Child = panel };
        }
    }
}
