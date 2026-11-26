using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using X.SuperResolution.Services;

namespace X.SuperResolution.Controls;

public partial class ThemePicker : UserControl
{
    public static readonly StyledProperty<string> SelectedThemeProperty =
        AvaloniaProperty.Register<ThemePicker, string>(nameof(SelectedTheme), ThemeService.DefaultId,
            defaultBindingMode: BindingMode.TwoWay);

    public string SelectedTheme
    {
        get => GetValue(SelectedThemeProperty);
        set => SetValue(SelectedThemeProperty, value);
    }

    public ThemePicker()
    {
        InitializeComponent();
        foreach (var palette in ThemeService.Palettes)
        {
            var item = new ListBoxItem { Tag = palette.Id };
            item.Bind(ContentProperty, item.GetResourceObservable(palette.LabelKey));
            item.Resources["PreviewCanvas"] = new ImmutableSolidColorBrush(Color.Parse(palette.Canvas));
            item.Resources["PreviewSidebar"] = new ImmutableSolidColorBrush(Color.Parse(palette.Sidebar));
            item.Resources["PreviewSurface"] = new ImmutableSolidColorBrush(Color.Parse(palette.Surface));
            item.Resources["PreviewAccent"] = new ImmutableSolidColorBrush(Color.Parse(palette.Primary));
            Choices.Items.Add(item);
        }

        UpdateSelection();
        Choices.SelectionChanged += (_, _) =>
        {
            if (Choices.SelectedItem is ListBoxItem { Tag: string id } && SelectedTheme != id)
            {
                SetCurrentValue(SelectedThemeProperty, id);
            }
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedThemeProperty && Choices != null)
        {
            UpdateSelection();
        }
    }

    private void UpdateSelection()
    {
        var id = ThemeService.Normalize(SelectedTheme);
        Choices.SelectedItem = Choices.Items.OfType<ListBoxItem>().First(item => Equals(item.Tag, id));
    }
}