using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Styling;
using Avalonia.VisualTree;
using X.SuperResolution.Services;
using X.SuperResolution.ViewModels;

// ReSharper disable StringLiteralTypo

namespace X.SuperResolution.Views;

public partial class MainWindow : Window
{
    private bool _hasOpened;
    private MainWindowViewModel _viewModel;

    public MainWindow()
    {
        InitializeComponent();
        UpdateLanguageButton();
        UpdateThemeButton();
        PropertyChanged += (_, change) =>
        {
            if (change.Property == ActualThemeVariantProperty)
            {
                UpdateThemeButton();
            }
            else if (change.Property == WindowStateProperty)
            {
                var maximized = WindowState is WindowState.Maximized or WindowState.FullScreen;
                MaximizeIcon.IsVisible = !maximized;
                RestoreIcon.IsVisible = maximized;
                WindowFrame.BorderThickness = new Thickness(maximized ? 0 : 1);
                Win32Properties.SetWindowCornerPreference(this, maximized
                    ? Win32Properties.WindowCornerPreference.DoNotRound
                    : Win32Properties.WindowCornerPreference.Round);
            }
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_viewModel != null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        _viewModel = DataContext as MainWindowViewModel;
        if (_viewModel != null)
        {
            _viewModel.PropertyChanged += OnViewModelChanged;
            if (IsVisible)
            {
                _ = _viewModel.LoadHardwareAsync();
            }
        }

        UpdateLanguageButton();
    }

    private void OnViewModelChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainWindowViewModel.CurrentLang))
        {
            return;
        }

        UpdateLanguageButton();
        UpdateThemeButton();
    }

    protected override void OnClosed(EventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        base.OnClosed(e);
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (_hasOpened)
        {
            return;
        }

        _hasOpened = true;
        if (DataContext is MainWindowViewModel vm)
        {
            _ = vm.LoadHardwareAsync();
        }

        if (WindowState != WindowState.Normal || Screens.ScreenFromWindow(this) is not { } screen)
        {
            return;
        }

        // Keep the initial workspace inside the usable desktop at higher display scaling.
        var availableWidth = screen.WorkingArea.Width / RenderScaling;
        var availableHeight = screen.WorkingArea.Height / RenderScaling;
        Width = Math.Min(Width, Math.Max(MinWidth, availableWidth - 24));
        Height = Math.Min(Height, Math.Max(MinHeight, availableHeight - 24));
        Position = new PixelPoint(
            screen.WorkingArea.X + (int)Math.Max(0, (screen.WorkingArea.Width - Width * RenderScaling) / 2),
            screen.WorkingArea.Y + (int)Math.Max(0, (screen.WorkingArea.Height - Height * RenderScaling) / 2));
    }

    private void LanguageToggle_OnClick(object sender, RoutedEventArgs e)
    {
        var code = ((ToggleButton)sender).IsChecked == true ? "en-US" : "zh-CN";
        if (DataContext is MainWindowViewModel vm)
        {
            vm.ChangeLanguage(code);
        }
    }

    private void UpdateLanguageButton()
    {
        if (LanguageToggle is null)
        {
            return;
        }

        if (DataContext is MainWindowViewModel vm)
        {
            LanguageToggle.IsChecked = string.Equals(vm.CurrentLang, "en-US", StringComparison.OrdinalIgnoreCase);
        }

        var key = LanguageToggle.IsChecked == true ? "SwitchToChineseLanguage" : "SwitchToEnglishLanguage";
        if (this.TryFindResource(key, out var label))
        {
            LanguageToggle.SetValue(AutomationProperties.NameProperty, label?.ToString());
            ToolTip.SetTip(LanguageToggle, label);
        }
    }

    private void ThemeToggle_OnClick(object sender, RoutedEventArgs e)
    {
        if (DataContext is MainWindowViewModel vm)
        {
            vm.CurrentTheme = ThemeService.Counterpart(vm.CurrentTheme);
        }
    }

    private void UpdateThemeButton()
    {
        if (ThemeToggle is null)
        {
            return;
        }

        var dark = ActualThemeVariant == ThemeVariant.Dark;
        LightThemeIcon.IsVisible = !dark;
        DarkThemeIcon.IsVisible = dark;
        var key = dark ? "SwitchToLightTheme" : "SwitchToDarkTheme";
        if (this.TryFindResource(key, out var label))
        {
            ThemeToggle.SetValue(AutomationProperties.NameProperty, label?.ToString());
            ToolTip.SetTip(ThemeToggle, label);
        }
    }

    private void Files_OnDragOver(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var canCopy = (e.DragEffects & DragDropEffects.Copy) != 0;
        e.DragEffects = canCopy && _viewModel != null && GetDroppedImages(e.DataTransfer).Any()
            ? DragDropEffects.Copy
            : DragDropEffects.None;
    }

    private async void Files_OnDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        var canCopy = (e.DragEffects & DragDropEffects.Copy) != 0;
        e.DragEffects = DragDropEffects.None;
        if (!canCopy || _viewModel is not { } viewModel)
        {
            return;
        }

        var files = GetDroppedImages(e.DataTransfer).ToArray();
        if (files.Length == 0)
        {
            return;
        }

        e.DragEffects = DragDropEffects.Copy;
        await viewModel.ImportFilesAsync(files);
    }

    private static IEnumerable<IStorageFile> GetDroppedImages(IDataTransfer data)
    {
        return (data.TryGetFiles() ?? [])
            .OfType<IStorageFile>()
            .Where(file => file.TryGetLocalPath() is { } path && MainWindowViewModel.IsSupportedImagePath(path));
    }

    private void TitleBar_OnPointerPressed(object sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        if (e.Source is Visual source &&
            (source is Button || source.GetVisualAncestors().Any(ancestor => ancestor is Button)))
        {
            return;
        }

        if (e.ClickCount == 2)
        {
            ToggleMaximizedState();
            return;
        }

        BeginMoveDrag(e);
    }

    private void MinimizeButton_OnClick(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaximizeButton_OnClick(object sender, RoutedEventArgs e)
    {
        ToggleMaximizedState();
    }

    private void CloseButton_OnClick(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void ToggleMaximizedState()
    {
        WindowState = WindowState == WindowState.Maximized
            ? WindowState.Normal
            : WindowState.Maximized;
    }
}
