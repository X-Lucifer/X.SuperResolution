using Avalonia;
using Avalonia.Media;

namespace X.SuperResolution.Services;

public static class InterfaceFontService
{
    private const string InterfaceResource = "AppFontFamily";
    private const string DataResource = "DataFontFamily";

    public static void Apply(Application app, string name)
    {
        if (app is null)
        {
            return;
        }

        var family = FindInstalledFamily(name);
        if (family == null)
        {
            app.Resources.Remove(InterfaceResource);
            app.Resources.Remove(DataResource);
            return;
        }

        app.Resources[InterfaceResource] = family;
        app.Resources[DataResource] = family;
    }

    internal static FontFamily FindInstalledFamily(string name)
    {
        if (!IsFamilyName(name))
        {
            return null;
        }

        var family = new FontFamily(name.Trim());
        // Keep the system family intact. A composite family can skip localized
        // Windows names such as 楷体; a single family still supports per-glyph fallback.
        return FontManager.Current.SystemFonts.TryGetGlyphTypeface(
            family.Name, FontStyle.Normal, FontWeight.Normal, FontStretch.Normal, out _)
            ? family
            : null;
    }

    internal static string[] InstalledFamilies(FontManager manager)
    {
        return manager.SystemFonts.Select(family => family.Name)
            .Where(IsFamilyName)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    // Settings store a single system family. Avalonia also accepts URI and multi-family syntax.
    private static bool IsFamilyName(string name)
    {
        return !string.IsNullOrWhiteSpace(name) && name.Length <= 256 &&
               name.IndexOfAny([',', '#', '\r', '\n', '\0']) < 0;
    }
}