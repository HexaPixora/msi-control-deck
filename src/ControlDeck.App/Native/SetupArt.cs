using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ControlDeck.Core.Panel;

namespace ControlDeck.App.Native;

/// <summary>
/// Draws the pictures of the setup program ("--setup-art folder") with the
/// app's own colours and marks, for installer\art. The setup puts its words and
/// its progress on them. Run it again after a change of the look.
/// </summary>
internal static class SetupArt
{
    /// <summary>The setup takes the largest one that is not larger than the screen's scale.</summary>
    private static readonly int[] Scales = [100, 125, 150, 200];

    public const double Wide = 720;
    public const double High = 440;

    public static void Save(string folder)
    {
        Directory.CreateDirectory(folder);
        foreach (var scale in Scales)
        {
            var tint = LiquidTint.Of("blue");
            Save(Blob(tint.First, 0.50), 420, 420, scale, Path.Combine(folder, $"blob1-{scale}.png"));
            Save(Blob(tint.Second, 0.55), 440, 440, scale, Path.Combine(folder, $"blob2-{scale}.png"));
            Save(Blob(tint.Third, 0.42), 360, 360, scale, Path.Combine(folder, $"blob3-{scale}.png"));
            foreach (var dark in new[] { true, false })
            {
                var colours = DeckColours.For(dark);
                void Part(string name, FrameworkElement part, double wide, double high)
                {
                    Palette.Apply(part, colours);
                    Save(part, wide, high, scale, Path.Combine(folder, $"{(dark ? "dark" : "light")}-{name}-{scale}.png"));
                }

                Part("front", Front(), Wide, High);
                Part("main", Pill("BrandFill", "BrandEdge"), 150, 38);
                Part("main-over", Over(Pill("BrandFill", "BrandEdge")), 150, 38);
                Part("plain", Pill("ButtonFill", "CardEdge"), 110, 38);
                Part("plain-over", Over(Pill("ButtonFill", "CardEdge")), 110, 38);
                Part("close-over", Pill("Hover", "Line", 9), 30, 30);
                Part("track", new Border { CornerRadius = new CornerRadius(5) }.In("Track"), 332, 10);
                Part("fill", Fill(), 332, 10);
                Part("knob", Knob(), 20, 20);
                Part("done", Done(), 64, 64);
                Part("logo", new DeckMark { HasDisc = true }, 58, 58);
            }
        }
    }

    /// <summary>Everything that stands still: the marks, the name and the glass card.</summary>
    private static Grid Front()
    {
        var card = new Grid { Width = 380, Height = 368, Margin = new Thickness(316, 48, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        var glass = new Border { CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1) };
        glass.SetResourceReference(Border.BackgroundProperty, "CardFill");
        glass.SetResourceReference(Border.BorderBrushProperty, "CardEdge");
        card.Children.Add(glass);

        var name = new TextBlock { Text = "Control Deck", FontSize = 31, FontWeight = FontWeights.SemiBold };
        name.Colour("Foreground");
        var rest = new TextBlock { Text = "for MSI", FontSize = 31, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, -3, 0, 0) };
        rest.Colour("Brand");
        var says = new TextBlock { Text = "Fans, power, battery and games of your laptop in one place.", FontSize = 13.5, LineHeight = 20, TextWrapping = TextWrapping.Wrap, Width = 226, Margin = new Thickness(0, 12, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        says.Colour("MutedText");
        var left = new StackPanel
        {
            Margin = new Thickness(40, 54, 0, 0),
            Children = { new DeckMark { Width = 76, Height = 76, HasDisc = true, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 22) }, name, rest, says },
        };

        var maker = new TextBlock { Text = "HEXAPIXORA", FontSize = 11, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(9, 0, 0, 0) };
        maker.Colour("MutedText");
        var made = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(41, 0, 0, 30),
            VerticalAlignment = VerticalAlignment.Bottom,
            Children = { new HexaPixoraMark { Width = 20, Height = 20 }, maker },
        };
        return new Grid { Children = { left, made, card } };
    }

    private static Border Pill(string fill, string edge, double radius = 12)
    {
        var pill = new Border { CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(1) };
        pill.SetResourceReference(Border.BackgroundProperty, fill);
        pill.SetResourceReference(Border.BorderBrushProperty, edge);
        return pill;
    }

    /// <summary>With the mouse on it.</summary>
    private static Grid Over(Border pill) =>
        new() { Children = { pill, new Border { CornerRadius = pill.CornerRadius, Background = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255)) } } };

    private static Border Fill()
    {
        var fill = new Border { CornerRadius = new CornerRadius(5) };
        fill.SetResourceReference(Border.BackgroundProperty, "Brand");
        return fill;
    }

    /// <summary>The bright end of the progress.</summary>
    private static Grid Knob()
    {
        var glow = new Border { CornerRadius = new CornerRadius(10), Opacity = 0.3 };
        glow.SetResourceReference(Border.BackgroundProperty, "Brand");
        var ring = new Border { CornerRadius = new CornerRadius(7), Margin = new Thickness(3), BorderThickness = new Thickness(3), Background = Brushes.White };
        ring.SetResourceReference(Border.BorderBrushProperty, "Brand");
        return new Grid { Children = { glow, ring } };
    }

    private static Grid Done()
    {
        var disc = new Border { CornerRadius = new CornerRadius(32) }.In("OkSoft");
        var tick = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M20 33.5 L28.5 42 L45 24"),
            StrokeThickness = 4,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
        };
        tick.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Ok");
        return new Grid { Children = { disc, tick } };
    }

    /// <summary>One of the colours that drift behind the glass.</summary>
    private static Border Blob(Rgb colour, double strength)
    {
        var fade = new RadialGradientBrush();
        for (var i = 0; i <= 12; i++)
        {
            var far = i / 12d;
            var share = strength * Math.Pow(Math.Cos(far * Math.PI / 2), 2);
            fade.GradientStops.Add(new GradientStop(Palette.ColourOf(colour with { A = (byte)Math.Round(share * 255) }), far));
        }

        return new Border { Background = fade };
    }

    private static void Save(FrameworkElement part, double wide, double high, int scale, string path)
    {
        var all = new Grid { Width = wide, Height = high, Children = { part } };
        TextElementFont(all);
        all.Measure(new Size(wide, high));
        all.Arrange(new Rect(0, 0, wide, high));
        all.UpdateLayout();
        var size = scale / 100d;
        var picture = new RenderTargetBitmap((int)Math.Round(wide * size), (int)Math.Round(high * size), 96 * size, 96 * size, PixelFormats.Pbgra32);
        picture.Render(all);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0)));
        using var file = File.Create(path);
        encoder.Save(file);
    }

    private static void TextElementFont(Grid all) => System.Windows.Documents.TextElement.SetFontFamily(all, new FontFamily("Segoe UI Variable Display, Segoe UI"));
}
