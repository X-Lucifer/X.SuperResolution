using Avalonia;
using CommunityToolkit.Mvvm.ComponentModel;
using X.SuperResolution.Model;
using X.SuperResolution.Services;
using static X.SuperResolution.Services.LocalizationService;

namespace X.SuperResolution.ViewModels;

public sealed record EngineChoice(EngineType Engine, string Name);

public sealed record GpuOption(int Id, string Name);

public partial class MainWindowViewModel
{
    public static IReadOnlyList<string> OutputFormats { get; } = ["png", "jpg", "webp"];
    public static IReadOnlyList<int> ConcurrencyOptions { get; } = [1, 2, 3, 4];
    public static IReadOnlyList<string> ThreadOptions { get; } = ["1:2:2", "2:2:2", "2:4:2", "4:4:4"];

    public static IReadOnlyList<EngineChoice> EngineChoices { get; } =
    [
        new(EngineType.waifu2x, "Waifu2x"),
        new(EngineType.RealESRGAN, "Real-ESRGAN"),
        new(EngineType.srmd, "SRMD")
    ];

    private bool _loadingPreferences;

    [ObservableProperty]
    private string currentTheme;

    [ObservableProperty]
    private string interfaceFont;

    [ObservableProperty]
    private EngineChoice defaultEngine;

    [ObservableProperty]
    private string outputFormat;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasInvalidSuffix))]
    private string outputSuffix;

    [ObservableProperty]
    private bool overwriteExistingFiles;

    [ObservableProperty]
    private int maxConcurrentTasks;

    [ObservableProperty]
    private string threadCount;

    [ObservableProperty]
    private bool minimizeToTrayOnClose;

    [ObservableProperty]
    private IReadOnlyList<GpuOption> gpuOptions = [];

    [ObservableProperty]
    private string settingsSaveError;

    public bool HasInvalidSuffix => !AppSettings.IsValidOutputSuffix(OutputSuffix);

    private void LoadPreferences(AppSettings settings)
    {
        _loadingPreferences = true;
        CurrentLang = GetDefaultLanguage(settings.Language);
        CurrentTheme = ThemeService.Normalize(settings.Theme);
        InterfaceFont = settings.InterfaceFont?.Trim() ?? string.Empty;
        OutputDirectory = string.IsNullOrWhiteSpace(settings.OutputDirectory)
            ? new AppSettings().OutputDirectory
            : settings.OutputDirectory;
        OutputFormat = OutputFormats.Contains(settings.OutputFormat) ? settings.OutputFormat : "png";
        OutputSuffix = AppSettings.IsValidOutputSuffix(settings.OutputSuffix) ? settings.OutputSuffix : "_out";
        OverwriteExistingFiles = settings.OverwriteExistingFiles;
        MaxConcurrentTasks = Math.Clamp(settings.MaxConcurrentTasks, 1, 4);
        MinimizeToTrayOnClose = settings.MinimizeToTrayOnClose;
        ThreadCount = ThreadOptions.Contains(settings.ThreadCount) ? settings.ThreadCount : ThreadOptions[0];
        SelectedGpuIndex = Math.Max(0, settings.GpuIndex);
        DefaultEngine = EngineChoices.FirstOrDefault(engine =>
            string.Equals(engine.Name, settings.DefaultEngine, StringComparison.OrdinalIgnoreCase)) ?? EngineChoices[0];
        CurrentEngine = DefaultEngine.Engine;
        ResetEngineSelections(CurrentEngine);
        _loadingPreferences = false;
    }

    public void SetGpuOptions(IEnumerable<KeyValuePair<int, string>> devices)
    {
        var preferred = _settingsService.Current.GpuIndex;
        GpuOptions = devices.Select(pair => new GpuOption(pair.Key, pair.Value)).ToArray();
        SelectedGpuIndex = GpuOptions.Any(gpu => gpu.Id == preferred) ? preferred : GpuOptions.FirstOrDefault()?.Id ?? 0;
        OnPropertyChanged(nameof(SelectedGpu));
    }

    public GpuOption SelectedGpu
    {
        get => GpuOptions.FirstOrDefault(gpu => gpu.Id == SelectedGpuIndex);
        set
        {
            if (value != null)
            {
                SelectedGpuIndex = value.Id;
            }
        }
    }

    partial void OnSelectedGpuIndexChanged(int value)
    {
        OnPropertyChanged(nameof(SelectedGpu));
        if (GpuOptions.Count > 0)
        {
            SavePreferences(_settingsService.Current with { GpuIndex = value });
        }
    }

    partial void OnDefaultEngineChanged(EngineChoice value)
    {
        if (value == null || _loadingPreferences)
        {
            return;
        }

        SavePreferences(_settingsService.Current with { DefaultEngine = value.Name });
    }

    public int InterfaceLanguageIndex
    {
        get => CurrentLang == "en-US" ? 1 : 0;
        set
        {
            if (value is 0 or 1 && value != InterfaceLanguageIndex)
            {
                ChangeLanguage(value == 1 ? "en-US" : "zh-CN");
            }
        }
    }

    partial void OnInterfaceFontChanged(string value)
    {
        if (_loadingPreferences)
        {
            return;
        }

        if (Application.Current is { } app)
        {
            InterfaceFontService.Apply(app, value);
        }

        SavePreferences(_settingsService.Current with { InterfaceFont = value ?? string.Empty });
    }

    partial void OnCurrentThemeChanged(string value)
    {
        if (_loadingPreferences || value == null)
        {
            return;
        }

        if (Application.Current is { } app)
        {
            ThemeService.Apply(app, value);
        }

        SavePreferences(_settingsService.Current with { Theme = value });
    }

    partial void OnOutputDirectoryChanged(string value)
    {
        SavePreferences(_settingsService.Current with { OutputDirectory = value });
    }

    partial void OnOutputFormatChanged(string value)
    {
        if (OutputFormats.Contains(value))
        {
            SavePreferences(_settingsService.Current with { OutputFormat = value });
        }
    }

    partial void OnOutputSuffixChanged(string value)
    {
        if (!HasInvalidSuffix)
        {
            SavePreferences(_settingsService.Current with { OutputSuffix = value });
        }
    }

    partial void OnMaxConcurrentTasksChanged(int value)
    {
        if (ConcurrencyOptions.Contains(value))
        {
            SavePreferences(_settingsService.Current with { MaxConcurrentTasks = value });
        }
    }

    partial void OnOverwriteExistingFilesChanged(bool value)
    {
        SavePreferences(_settingsService.Current with { OverwriteExistingFiles = value });
    }

    partial void OnMinimizeToTrayOnCloseChanged(bool value)
    {
        SavePreferences(_settingsService.Current with { MinimizeToTrayOnClose = value });
    }

    partial void OnThreadCountChanged(string value)
    {
        if (ThreadOptions.Contains(value))
        {
            SavePreferences(_settingsService.Current with { ThreadCount = value });
        }
    }

    private void SavePreferences(AppSettings settings)
    {
        if (_loadingPreferences)
        {
            return;
        }

        try
        {
            _settingsService.Save(settings);
            SettingsSaveError = null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SettingsSaveError = Text("SettingsSaveFailed", error.Message);
            AppendLog(SettingsSaveError);
        }
    }
}
