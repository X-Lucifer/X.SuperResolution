using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Interactivity;
using Avalonia.Media;
using X.SuperResolution.Services;

namespace X.SuperResolution.Controls;

public partial class InterfaceFontPicker : UserControl
{
    public static readonly StyledProperty<string> SelectedFontProperty =
        AvaloniaProperty.Register<InterfaceFontPicker, string>(nameof(SelectedFont), string.Empty,
            defaultBindingMode: BindingMode.TwoWay);

    public string SelectedFont
    {
        get => GetValue(SelectedFontProperty);
        set => SetValue(SelectedFontProperty, value);
    }

    private string[] _families;
    private bool _loading;

    public InterfaceFontPicker()
    {
        InitializeComponent();
        UpdateSelection();
        Families.DropDownOpened += (_, _) => _ = LoadFontsAsync();
        Families.SelectionChanged += (_, _) =>
        {
            if (Families.SelectedItem is string family)
            {
                SetCurrentValue(SelectedFontProperty, family);
            }
        };
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SelectedFontProperty && Families != null)
        {
            UpdateSelection();
        }
    }

    private async Task LoadFontsAsync()
    {
        if (_families != null || _loading)
        {
            return;
        }

        _loading = true;
        try
        {
            var manager = FontManager.Current;
            _families = await Task.Run(() => InterfaceFontService.InstalledFamilies(manager));
            UpdateSelection();
            LoadError.IsVisible = false;
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            LoadError.IsVisible = true;
        }
        finally
        {
            _loading = false;
        }
    }

    private void UpdateSelection()
    {
        var selected = SelectedFont;
        var hasSelection = !string.IsNullOrWhiteSpace(selected);
        // Show a saved system alias before enumeration, or after a locale change.
        var options = _families ?? [];
        if (hasSelection && !options.Contains(selected, StringComparer.Ordinal) &&
            InterfaceFontService.FindInstalledFamily(selected) != null)
        {
            options = [selected, .. options];
        }

        Families.ItemsSource = options;
        Families.SelectedItem = hasSelection ? selected : null;
        Restore.IsEnabled = hasSelection;
    }

    private void Restore_OnClick(object sender, RoutedEventArgs e)
    {
        SetCurrentValue(SelectedFontProperty, string.Empty);
    }
}