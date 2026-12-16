namespace ControlDeck.Core.Panel;

/// <summary>The three colours that drift behind the window, and the colour its buttons take from them in a dark and a light window.</summary>
public sealed record LiquidTint(Rgb First, Rgb Second, Rgb Third, Rgb Dark, Rgb Light)
{
    private static readonly Dictionary<string, LiquidTint> All = new()
    {
        ["blue"] = new(new(26, 176, 222), new(66, 86, 236), new(18, 166, 150), Rgb.Parse("#39C9EA"), Rgb.Parse("#00698A")),
        ["orange"] = new(new(255, 112, 66), new(214, 38, 108), new(247, 160, 50), Rgb.Parse("#FF9A66"), Rgb.Parse("#B93A08")),
        ["violet"] = new(new(138, 112, 255), new(48, 74, 196), new(96, 170, 214), Rgb.Parse("#B4A3FF"), Rgb.Parse("#5A43D0")),
        ["green"] = new(new(40, 196, 128), new(20, 104, 140), new(150, 205, 70), Rgb.Parse("#5AD99A"), Rgb.Parse("#0B7043")),
        ["rose"] = new(new(240, 84, 140), new(120, 52, 190), new(250, 150, 120), Rgb.Parse("#FF8DB5"), Rgb.Parse("#B01E5C")),
    };

    public static IReadOnlyList<Choice> Choices { get; } =
    [
        new("blue", "Blue", "The colours of Balanced"),
        new("orange", "Orange", "The colours of Extreme"),
        new("violet", "Violet", "The colours of Super Battery"),
        new("green", "Green", ""),
        new("rose", "Rose", ""),
    ];

    public static LiquidTint Of(string name) => All.GetValueOrDefault(name) ?? All["blue"];

    /// <summary>This tint on its way to another: 0 is this one, 1 the other.</summary>
    public LiquidTint Towards(LiquidTint other, double share) =>
        new(First.Mix(other.First, share), Second.Mix(other.Second, share), Third.Mix(other.Third, share), Dark.Mix(other.Dark, share), Light.Mix(other.Light, share));
}

/// <summary>
/// The soft colours behind the window. They are worked out for a tiny picture,
/// which the window stretches: that costs next to nothing, and soft shapes lose
/// nothing by it. The same time always gives the same picture.
/// </summary>
public static class LiquidField
{
    /// <summary>The window size the shapes were drawn for. In another size they stretch along.</summary>
    private const double Width = 1140;
    private const double Height = 780;

    /// <summary>The share of its radius at which a shape has faded away.</summary>
    private const double Edge = 0.7;

    /// <summary>A little more than text needs: strong colours count for more than the greys the limit is worked out with.</summary>
    private const double Readable = 4.9;

    // Each shape: its colour, how strong, its middle and radius, then where it drifts to, how it grows on the way, and in how many seconds.
    private static readonly Shape[] Shapes =
    [
        new(0, 0.62, 170, 70, 450, 330, 210, 1.15, 26),
        new(1, 0.62, 1010, 490, 430, -380, -190, 0.85, 31),
        new(2, 0.50, 610, 870, 390, 260, -200, 1.2, 37),
        new(0, 0.40, 730, 60, 210, -300, 330, 1.35, 22),
    ];

    /// <summary>Fills a picture of <paramref name="columns"/> by <paramref name="rows"/> points, each 0xFFRRGGBB.</summary>
    /// <param name="seconds">Where the shapes are on their way.</param>
    /// <param name="strength">1 is usual; 0 leaves only the background.</param>
    /// <param name="limit">How far a point may get from the background's brightness (<see cref="Limit"/>).</param>
    public static void Paint(Span<int> points, int columns, int rows, double seconds, LiquidTint tint, Rgb background, double strength, double limit = 1)
    {
        var ground = Level(background.R, background.G, background.B);
        Span<Placed> placed = stackalloc Placed[Shapes.Length];
        for (var i = 0; i < Shapes.Length; i++)
        {
            placed[i] = Place(Shapes[i], seconds, tint, strength);
        }

        for (var row = 0; row < rows; row++)
        {
            var y = (row + 0.5) / rows * Height;
            for (var column = 0; column < columns; column++)
            {
                var x = (column + 0.5) / columns * Width;
                var (red, green, blue) = ((double)background.R, (double)background.G, (double)background.B);
                foreach (ref readonly var shape in placed)
                {
                    var (dx, dy) = (x - shape.X, y - shape.Y);
                    var far = ((dx * dx) + (dy * dy)) * shape.PerSquare;
                    if (far >= Edge * Edge)
                    {
                        continue;
                    }

                    var share = Fade(Math.Sqrt(far)) * shape.Strength;
                    red += (shape.Colour.R - red) * share;
                    green += (shape.Colour.G - green) * share;
                    blue += (shape.Colour.B - blue) * share;
                }

                var keep = Keep(Math.Abs(Level(red, green, blue) - ground), limit);
                if (keep < 1)
                {
                    (red, green, blue) = (background.R + ((red - background.R) * keep), background.G + ((green - background.G) * keep), background.B + ((blue - background.B) * keep));
                }

                points[(row * columns) + column] = unchecked((int)0xFF000000) | ((int)(red + 0.5) << 16) | ((int)(green + 0.5) << 8) | (int)(blue + 0.5);
            }
        }
    }

    /// <summary>
    /// How far the liquid may get from the background's brightness so that small text on a card,
    /// on a sunken field in it and on a row under the mouse stays readable.
    /// </summary>
    public static double Limit(IReadOnlyDictionary<string, Rgb> colours)
    {
        var background = colours["Background"];
        var ground = Level(background.R, background.G, background.B);
        var end = new Rgb(255, 255, 255).ContrastWith(background) > new Rgb(0, 0, 0).ContrastWith(background) ? new Rgb(255, 255, 255) : new Rgb(0, 0, 0);
        var limit = 0d;
        for (var share = 0d; share <= 1; share += 0.01)
        {
            var behind = background.Mix(end, share);
            var card = colours["Card"].On(behind);
            if (new[] { card, colours["Muted"].On(card), colours["Hover"].On(card) }.Any(back => colours["MutedText"].ContrastWith(back) < Readable))
            {
                break;
            }

            limit = Math.Abs(Level(behind.R, behind.G, behind.B) - ground);
        }

        return limit;
    }

    /// <summary>The share of a point's colour that is kept: all of it at first, then less and less, so no edge shows.</summary>
    private static double Keep(double far, double limit)
    {
        var free = 0.6 * limit;
        if (far <= free || far <= 0)
        {
            return 1;
        }

        var rest = limit - free;
        return rest <= 0 ? 0 : (free + (rest * (1 - Math.Exp((free - far) / rest)))) / far;
    }

    /// <summary>How bright a colour is, 0 to 1.</summary>
    private static double Level(double red, double green, double blue) => Math.Sqrt((0.2126 * red * red) + (0.7152 * green * green) + (0.0722 * blue * blue)) / 255;

    /// <summary>How solid a shape is at a share of its radius: strong in the middle, gone at <see cref="Edge"/>.</summary>
    private static double Fade(double far) => far < 0.34 ? 0.95 - ((0.95 - 0.45) * far / 0.34) : 0.45 * (Edge - far) / (Edge - 0.34);

    private static Placed Place(Shape shape, double seconds, LiquidTint tint, double strength)
    {
        // There and back again, slow at both ends.
        var way = (1 - Math.Cos(Math.PI * seconds / shape.Seconds)) / 2;
        var radius = shape.Radius * (1 + ((shape.Grows - 1) * way));
        return new Placed(
            shape.X + (shape.ToX * way),
            shape.Y + (shape.ToY * way),
            1 / (radius * radius),
            Math.Min(1, shape.Strength * strength),
            shape.Colour switch { 0 => tint.First, 1 => tint.Second, _ => tint.Third });
    }

    private readonly record struct Shape(int Colour, double Strength, double X, double Y, double Radius, double ToX, double ToY, double Grows, double Seconds);

    private readonly record struct Placed(double X, double Y, double PerSquare, double Strength, Rgb Colour);
}
