using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace X.SuperResolution.Services;

public static class LocalizationService
{
    private static ResourceDictionary _current;

    public static void ApplyLanguage(string language)
    {
        if (Application.Current is not { } app)
        {
            return;
        }

        _current = language == "en-US" ? new EnglishResources() : new ChineseResources();
        app.Resources.MergedDictionaries[0] = _current;
    }

    public static string Text(string key, params object[] args)
    {
        var format = _current?.TryGetResource(key, null, out var resource) == true
            ? resource?.ToString() ?? key
            : key;
        return args.Length == 0 ? format : string.Format(format, args);
    }
}

public partial class EnglishResources : ResourceDictionary
{
    public EnglishResources()
    {
        AvaloniaXamlLoader.Load(this);
    }
}

public partial class ChineseResources : ResourceDictionary
{
    public ChineseResources()
    {
        AvaloniaXamlLoader.Load(this);
    }
}