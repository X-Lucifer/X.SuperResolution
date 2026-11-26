using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace X.SuperResolution.Services;

/// <summary>Resolves saved themes and applies the paired X-Xray palettes to the workbench.</summary>
public static class ThemeService
{
    public const string DefaultId = "fluent-soft-dark";
    private const string LightGraphiteId = "fluent-soft-light";
    private static readonly object OverrideMarker = new();

    internal sealed record Palette
    (
        string Id,
        string LabelKey,
        bool Dark,
        string Primary,
        string Hover,
        string Selection,
        string AccentBorder,
        string AccentText,
        string OnPrimary
    )
    {
        public bool IsGraphite => Id is DefaultId or LightGraphiteId;
        public string Canvas => IsGraphite ? Dark ? "#171819" : "#F7F9FC" : Dark ? "#151517" : "#F6F6F8";
        public string Sidebar => IsGraphite ? Dark ? "#121314" : "#EFF2F6" : Dark ? "#101012" : "#EFEFF1";
        public string Surface => IsGraphite ? Dark ? "#202122" : "#FFFFFF" : Dark ? "#1D1D21" : "#FDFDFE";
    }

    // Each dark entry is followed by its light counterpart, as displayed in the picker.
    internal static IReadOnlyList<Palette> Palettes { get; } =
    [
        new(DefaultId, "ThemeGraphiteDark", true, "#19AB71", "#32C584", "#143529", "#286D51", "#6EDAA9", "#071F16"),
        new(LightGraphiteId, "ThemeGraphiteLight", false, "#19AB71", "#32C584", "#DCF4E9", "#6AB997", "#08613F", "#071F16"),
        new("klein-blue-dark", "ThemeBlueDark", true, "#4262E2", "#4967E4", "#202C53", "#546CC7", "#9AAFF2", "#FFFFFF"),
        new("klein-blue-light", "ThemeBlueLight", false, "#2043B2", "#2E50C8", "#E4E9F8", "#566EB8", "#2749A5", "#FFFFFF"),
        new("racing-red-dark", "ThemeRedDark", true, "#F0483D", "#F65449", "#412524", "#BB5147", "#F39C91", "#260E0B"),
        new("racing-red-light", "ThemeRedLight", false, "#DA3025", "#DC372C", "#F9E5E1", "#B8473D", "#A32C21", "#FFFFFF"),
        new("acid-lime-dark", "ThemeLimeDark", true, "#87E72F", "#9CED4C", "#28391C", "#79AB46", "#A8DF75", "#192510"),
        new("acid-lime-light", "ThemeLimeLight", false, "#86D82D", "#94E044", "#E4F2D3", "#608533", "#44651F", "#1B2A0E"),
        new("electric-violet-dark", "ThemeVioletDark", true, "#8834E9", "#943DEF", "#36234D", "#8C5AC5", "#C9A4EB", "#FFFFFF"),
        new("electric-violet-light", "ThemeVioletLight", false, "#7222DA", "#8030E3", "#EDE4F6", "#8257B9", "#6C299F", "#FFFFFF")
    ];

    public static string Normalize(string id)
    {
        return Find(id).Id;
    }

    public static string Counterpart(string id)
    {
        var palette = Find(id);
        return palette.Id[..palette.Id.LastIndexOf('-')] + (palette.Dark ? "-light" : "-dark");
    }

    private static Palette Find(string id)
    {
        // Settings written before palette selection stored only "Light" or "Dark".
        if (string.Equals(id, "Light", StringComparison.OrdinalIgnoreCase))
        {
            return Palettes[1];
        }

        return Palettes.FirstOrDefault(p => string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) ?? Palettes[0];
    }

    public static void Apply(Application app, string id)
    {
        var theme = Find(id);
        var variant = theme.Dark ? ThemeVariant.Dark : ThemeVariant.Light;
        var dictionaries = app.Resources.MergedDictionaries;
        var previous = dictionaries.OfType<ResourceDictionary>().FirstOrDefault(d => d.ContainsKey(OverrideMarker));
        if (theme.IsGraphite)
        {
            if (previous != null)
            {
                dictionaries.Remove(previous);
            }
        }
        else
        {
            var overrides = BuildVividResources(theme);
            if (previous == null)
            {
                dictionaries.Add(overrides);
            }
            else
            {
                dictionaries[dictionaries.IndexOf(previous)] = overrides;
            }
        }

        if (app.Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent &&
            fluent.Palettes.TryGetValue(variant, out var palette))
        {
            palette.Accent = Color.Parse(theme.Primary);
            palette.RegionColor = Color.Parse(theme.Canvas);
            palette.ErrorText = Color.Parse(theme.IsGraphite ? theme.Dark ? "#F0A8AC" : "#A54450" :
                theme.Dark ? "#F294B0" : "#9C164A");
        }

        app.RequestedThemeVariant = variant;
    }

    private static ResourceDictionary BuildVividResources(Palette theme)
    {
        // Build the complete overlay off-tree so controls receive a single resource change.
        var resources = new ResourceDictionary { [OverrideMarker] = theme.Id };

        void Set(string color, params string[] names)
        {
            var brush = new ImmutableSolidColorBrush(Color.Parse(color));
            foreach (var name in names)
            {
                resources[name + "Brush"] = brush;
            }
        }

        var dark = theme.Dark;
        Set(theme.Canvas, "AppBackground", "TitleBar");
        Set(theme.Sidebar, "Sidebar", "SubtleSurface");
        Set(theme.Surface, "Surface", "IllustrationFront");
        Set(dark ? "#27272B" : "#F2F2F4", "ElevatedSurface", "IllustrationRear");
        Set(dark ? "#27272B" : "#FDFDFE", "FieldSurface");
        Set(dark ? "#323236" : "#E8E8EC", "HoverSurface", "PressedSurface", "PrimaryDisabled");
        Set(dark ? "#39393D" : "#DCDCE1", "Border");
        Set(dark ? "#77777F" : "#818188", "BorderStrong");
        Set(dark ? "#EDEDF0" : "#232329", "TextPrimary");
        Set(dark ? "#B4B4BD" : "#5C5C66", "TextSecondary");
        Set(dark ? "#A6A6B0" : "#686872", "TextTertiary");
        Set(theme.Primary, "Primary", "Accent", "SelectedNav");
        Set(theme.Hover, "PrimaryHover", "PrimaryPressed");
        Set(theme.OnPrimary, "PrimaryContent", "SelectedNavText");
        Set(theme.AccentText, "AccentText");
        Set(theme.AccentBorder, "AccentBorder");
        Set(theme.Selection, "SelectionSurface", "IllustrationMiddle");
        Set((dark ? "#20" : "#18") + theme.Primary[1..], "PrimaryTint", "AccentTint");
        Set(dark ? "#F3BA60" : "#885600", "Warning");
        Set(dark ? "#F294B0" : "#9C164A", "Danger");
        Set(dark ? "#40232D" : "#FCEDF2", "DangerSurface");
        Set(dark ? "#A2526C" : "#B86A89", "DangerBorder");
        return resources;
    }
}