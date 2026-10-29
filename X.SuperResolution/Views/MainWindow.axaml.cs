using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;
using LibreHardwareMonitor.Hardware;
using LibreHardwareMonitor.Hardware.Gpu;
using X.SuperResolution.Services;
using X.SuperResolution.ViewModels;
using static X.SuperResolution.Services.LocalizationService;

// ReSharper disable StringLiteralTypo

namespace X.SuperResolution.Views;

public partial class MainWindow : Window
{
    /// <summary>
    /// GPU列表
    /// </summary>
    public Dictionary<int, string> GpuList { get; set; } = [];

    /// <summary>
    /// 系统信息
    /// </summary>
    public SystemInformation SysInfo { get; set; }

    /// <summary>
    /// 处理器信息
    /// </summary>
    public ProcessorInformation CpuInfo { get; set; }

    /// <summary>
    /// 用户名
    /// </summary>
    public string UserName { get; set; }

    /// <summary>
    /// 核心数量
    /// </summary>
    public int CpuCore { get; set; }

    /// <summary>
    /// 内存大小
    /// </summary>
    public string MemorySize { get; set; }

    public MainWindow()
    {
        UserName = Environment.UserName;
        CpuCore = Environment.ProcessorCount;

        var result = DetectHardware();
        GpuList = result.GpuList;
        SysInfo = result.SysInfo;
        CpuInfo = result.CpuInfo;
        MemorySize = result.MemorySize;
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
        UpdateLanguageButton();
        if (DataContext is MainWindowViewModel vm &&
            GpuList.Count > 0 &&
            !GpuList.ContainsKey(vm.SelectedGpuIndex))
        {
            vm.SelectedGpuIndex = GpuList.Keys.First();
        }
    }

    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        if (WindowState != WindowState.Normal || Screens.ScreenFromWindow(this) is not { } screen) return;

        // Keep the initial workspace inside the usable desktop at higher display scaling.
        var availableWidth = screen.WorkingArea.Width / RenderScaling;
        var availableHeight = screen.WorkingArea.Height / RenderScaling;
        Width = Math.Min(Width, Math.Max(MinWidth, availableWidth - 24));
        Height = Math.Min(Height, Math.Max(MinHeight, availableHeight - 24));
        Position = new PixelPoint(
            screen.WorkingArea.X + (int)Math.Max(0, (screen.WorkingArea.Width - Width * RenderScaling) / 2),
            screen.WorkingArea.Y + (int)Math.Max(0, (screen.WorkingArea.Height - Height * RenderScaling) / 2));
    }

    private static HardwareInfo DetectHardware()
    {
        var computer = new Computer
        {
            IsGpuEnabled = true,
            IsCpuEnabled = true
        };
        try
        {
            computer.Open();
            computer.Accept(new UpdateVisitor());
            var info = computer.SMBios;
            var processor = info.Processors.FirstOrDefault();
            var memory = $"{info.MemoryDevices.Sum(x => x.Size) / 1024M:F0}GB";
            var gpu_list = new Dictionary<int, string>();
            var hardware = computer.Hardware;
            if (hardware is { Count: > 0 })
            {
                var index = 0;
                foreach (var item in hardware)
                {
                    if (item is not GenericGpu gpu)
                    {
                        continue;
                    }

                    gpu_list.Add(index, gpu.Name);
                    index++;
                }
            }

            return new HardwareInfo
            {
                GpuList = gpu_list,
                SysInfo = info.System,
                CpuInfo = processor,
                MemorySize = memory
            };
        }
        finally
        {
            computer.Close();
        }
    }

    private sealed class HardwareInfo
    {
        public Dictionary<int, string> GpuList { get; init; }
        public SystemInformation SysInfo { get; init; }
        public ProcessorInformation CpuInfo { get; init; }
        public string MemorySize { get; init; }
    }

    private void LanguageToggle_OnClick(object sender, RoutedEventArgs e)
    {
        var code = ((ToggleButton)sender).IsChecked == true ? "en-US" : "zh-CN";
        ApplyLanguage(code);
        if (DataContext is MainWindowViewModel vm)
        {
            vm.ChangeLanguage(code);
        }

        UpdateLanguageButton();
        UpdateThemeButton();
    }

    private void UpdateLanguageButton()
    {
        if (LanguageToggle is null) return;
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
        var theme = ActualThemeVariant == ThemeVariant.Dark ? "Light" : "Dark";
        App.ApplyTheme(theme);
        if (DataContext is MainWindowViewModel vm)
        {
            vm.ChangeTheme(theme);
        }
    }

    private void UpdateThemeButton()
    {
        if (ThemeToggle is null) return;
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