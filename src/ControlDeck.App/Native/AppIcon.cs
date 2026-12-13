using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ControlDeck.App.Native;

/// <summary>A program's own icon, or a letter while it loads or when it has none.</summary>
internal sealed class AppIcon : Border
{
    public static readonly DependencyProperty PathProperty =
        DependencyProperty.Register(nameof(Path), typeof(string), typeof(AppIcon), new PropertyMetadata(null, (d, e) => _ = ((AppIcon)d).LoadAsync()));

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(AppIcon), new PropertyMetadata("", (d, e) =>
            ((AppIcon)d)._letter.Text = e.NewValue is string { Length: > 0 } name ? name[..1].ToUpperInvariant() : ""));

    private static readonly Dictionary<string, Task<ImageSource?>> Known = new(StringComparer.OrdinalIgnoreCase);

    private readonly TextBlock _letter = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        FontWeight = FontWeights.SemiBold,
        FontSize = 12,
    };

    public AppIcon()
    {
        Width = Height = 28;
        CornerRadius = new CornerRadius(7);
        _letter.Colour("MutedText");
        ShowLetter();
    }

    public string? Path
    {
        get => (string?)GetValue(PathProperty);
        set => SetValue(PathProperty, value);
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    private async Task LoadAsync()
    {
        var path = Path;
        ShowLetter();
        if (path is null)
        {
            return;
        }

        // 64 pixels for the larger logos of the Games page, 32 for the lists.
        var size = Width > 32 ? 64 : 32;
        var key = $"{size}|{path}";
        if (!Known.TryGetValue(key, out var loading))
        {
            Known[key] = loading = Task.Run(() => Load(path, size));
        }

        if (await loading is { } image && Path == path)
        {
            Background = null;
            Child = new Image { Source = image };
        }
    }

    private void ShowLetter()
    {
        SetResourceReference(BackgroundProperty, "Muted");
        Child = _letter;
    }

    private static ImageSource? Load(string path, int size)
    {
        if (ExecutableIcons.GetDataUrl(path, size)?.Split(',') is not [_, var data])
        {
            return null;
        }

        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(Convert.FromBase64String(data));
        image.EndInit();
        image.Freeze();
        return image;
    }
}
