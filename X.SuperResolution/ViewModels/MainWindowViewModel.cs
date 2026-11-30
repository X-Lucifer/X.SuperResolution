using System.Collections.ObjectModel;
using System.Reflection;
using System.Text;
using System.Collections.Frozen;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using X.SuperResolution.Engine;
using X.SuperResolution.Model;
using X.SuperResolution.Services;
using static X.SuperResolution.Engine.NcnnTaskState;
using static X.SuperResolution.Services.LocalizationService;
using TaskItem = X.SuperResolution.Model.TaskItem;

// ReSharper disable InconsistentNaming
namespace X.SuperResolution.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    public static string Copyright { get; } = typeof(MainWindowViewModel).Assembly
        .GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? string.Empty;

    private readonly StringBuilder _log_builder = new();
    private bool _log_refresh_pending;
    private readonly SettingsService _settingsService;
    private readonly DispatcherTimer _processing_timer;

    private CancellationTokenSource _current_task_cts;
    private bool _stop_requested;
    private DateTime? _batch_start_time;
    private DateTime? _batch_finish_time;

    private sealed class ProcessingSettings
    {
        public EngineType Engine { get; init; }
        public string ModelPath { get; init; }
        public string ModelName { get; init; }
        public string NoiseLevel { get; init; }
        public string Scale { get; init; }
        public string ThreadCount { get; init; }
        public string TileSize { get; init; }
        public string OutputFormat { get; init; }
        public string OutputDirectory { get; set; }
        public string OutputSuffix { get; init; }
        public bool OverwriteExistingFiles { get; init; }
        public int MaxConcurrentTasks { get; init; }
        public string GpuId { get; init; }
        public int TtaMode { get; init; }
    }

    public MainWindowViewModel()
        : this(new SettingsService())
    {
    }

    /// <inheritdoc />
    public MainWindowViewModel(SettingsService settings_service)
    {
        _settingsService = settings_service;
        TaskList.CollectionChanged += OnQueueCollectionChanged;
        LoadPreferences(_settingsService.Current);
        _processing_timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _processing_timer.Tick += OnProcessingTimerTick;
    }

    private static readonly string[] WaifuUpscaleFactors = ["2", "4", "8", "16", "32"];
    private static readonly string[] FixedFourTimes = ["4"];
    private static readonly string[] JpegExtensions = [".jpg", ".jpeg"];
    private const string PngExtension = ".png";
    private const string WebpExtension = ".webp";
    private static readonly string[] ImageExtensions = [.. JpegExtensions, PngExtension, WebpExtension];

    /// <summary>
    /// 引擎选项
    /// </summary>
    private static readonly FrozenDictionary<EngineType, EngineOption> _engine_options =
        new Dictionary<EngineType, EngineOption>
        {
            {
                EngineType.waifu2x, new EngineOption
                {
                    noise_levels = new Dictionary<int, string>
                    {
                        { 0, "0" }, { 1, "1" }, { 2, "2" }, { 3, "3" }
                    },
                    scales = ["1", .. WaifuUpscaleFactors],
                    model_paths = new Dictionary<int, string>
                    {
                        { 0, "models-cunet" },
                        { 1, "models-upconv_7_photo" },
                        { 2, "models-upconv_7_anime_style_art_rgb" }
                    },
                    tile_sizes = new Dictionary<int, string>
                    {
                        { 0, "0" }, { 1, "32" }, { 2, "64" }, { 3, "128" }, { 4, "256" }, { 5, "512" }
                    }
                }
            },
            {
                EngineType.RealESRGAN, new EngineOption
                {
                    noise_levels = new Dictionary<int, string>
                    {
                        { 0, "0" }
                    },
                    scales = ["2", "3", "4"],
                    model_paths = new Dictionary<int, string>
                    {
                        { 0, "models" }
                    },
                    model_names = GetRealEsrganModelNames(),
                    tile_sizes = new Dictionary<int, string>
                    {
                        { 0, "0" }, { 1, "32" }, { 2, "64" }, { 3, "128" }, { 4, "256" }, { 5, "512" }
                    }
                }
            },
            {
                EngineType.srmd, new EngineOption
                {
                    noise_levels = new Dictionary<int, string>
                    {
                        { 0, "0" }, { 1, "1" }, { 2, "2" }, { 3, "3" }, { 4, "4" },
                        { 5, "5" }, { 6, "6" }, { 7, "7" }, { 8, "8" }, { 9, "9" }, { 10, "10" }
                    },
                    scales = ["2", "3", "4"],
                    model_paths = new Dictionary<int, string>
                    {
                        { 0, "models-srmd" }
                    },
                    tile_sizes = new Dictionary<int, string>
                    {
                        { 0, "0" }, { 1, "32" }, { 2, "64" }, { 3, "128" }, { 4, "256" }, { 5, "512" }
                    }
                }
            }
        }.ToFrozenDictionary();

    private static Dictionary<int, string> GetRealEsrganModelNames()
    {
        var names = new Dictionary<int, string>
        {
            [0] = "realesr-animevideov3",
            [1] = "realesrgan-x4plus",
            [2] = "realesrgan-x4plus-anime"
        };
        const string optionalModel = "realesrnet-x4plus";
        var stem = Path.Combine(AppContext.BaseDirectory, "models", optionalModel);
        if (File.Exists(stem + ".param") && File.Exists(stem + ".bin"))
        {
            names.Add(names.Count, optionalModel);
        }

        return names;
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaifu2x))]
    [NotifyPropertyChangedFor(nameof(IsSrmd))]
    [NotifyPropertyChangedFor(nameof(IsRealESRGAN))]
    [NotifyPropertyChangedFor(nameof(EngineSelectionIndex))]
    [NotifyPropertyChangedFor(nameof(HasModelNameOption))]
    [NotifyPropertyChangedFor(nameof(CurrentEngineOption))]
    [NotifyPropertyChangedFor(nameof(AvailableScales))]
    [NotifyPropertyChangedFor(nameof(CurrentSelectedModelNameIndex))]
    [NotifyPropertyChangedFor(nameof(CurrentSelectedModelPathIndex))]
    [NotifyPropertyChangedFor(nameof(CurrentSelectedNoiseLevelIndex))]
    [NotifyPropertyChangedFor(nameof(CurrentSelectedTileSizeIndex))]
    private EngineType currentEngine = EngineType.waifu2x;

    public bool IsWaifu2x => CurrentEngine == EngineType.waifu2x;

    public bool IsSrmd => CurrentEngine == EngineType.srmd;

    public bool IsRealESRGAN => CurrentEngine == EngineType.RealESRGAN;

    public int EngineSelectionIndex => CurrentEngine switch
    {
        EngineType.RealESRGAN => 1,
        EngineType.srmd => 2,
        _ => 0
    };

    public bool HasModelNameOption => CurrentEngineOption.model_names.Count > 0;

    [ObservableProperty]
    private int currentSelectedNoiseLevelIndex;

    [ObservableProperty]
    private int currentSelectedScaleIndex;

    [ObservableProperty]
    private int currentSelectedModelPathIndex;

    public string[] AvailableScales => GetModelScales(CurrentSelectedModelPathIndex, CurrentSelectedModelNameIndex);

    private string[] GetModelScales(int pathIndex, int nameIndex)
    {
        var option = CurrentEngineOption;
        if (IsWaifu2x && option.model_paths.GetValueOrDefault(pathIndex)?.StartsWith("models-upconv_", StringComparison.Ordinal) == true)
        {
            return WaifuUpscaleFactors;
        }

        // The x4plus networks always generate a 4x tensor. Smaller native output buffers crop the image.
        if (IsRealESRGAN && option.model_names.GetValueOrDefault(nameIndex) is string model && model != "realesr-animevideov3")
        {
            return FixedFourTimes;
        }

        return option.scales;
    }

    partial void OnCurrentSelectedModelPathIndexChanged(int oldValue, int newValue)
    {
        UpdateScaleSelection(GetModelScales(oldValue, CurrentSelectedModelNameIndex));
    }

    partial void OnCurrentSelectedModelNameIndexChanged(int oldValue, int newValue)
    {
        UpdateScaleSelection(GetModelScales(CurrentSelectedModelPathIndex, oldValue));
    }

    private void UpdateScaleSelection(string[] previous)
    {
        var current = AvailableScales;
        if (ReferenceEquals(previous, current))
        {
            return;
        }

        var factor = previous.ElementAtOrDefault(CurrentSelectedScaleIndex);
        OnPropertyChanged(nameof(AvailableScales));
        CurrentSelectedScaleIndex = Math.Max(0, Array.IndexOf(current, factor));
    }

    [ObservableProperty]
    private int currentSelectedModelNameIndex;

    [ObservableProperty]
    private int currentSelectedTileSizeIndex;

    [ObservableProperty]
    private int selectedGpuIndex;

    [ObservableProperty]
    private bool ttaMode;

    [ObservableProperty]
    private string outputDirectory = AppContext.BaseDirectory;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InterfaceLanguageIndex))]
    private string currentLang = "zh-CN";

    public EngineOption CurrentEngineOption => _engine_options[CurrentEngine];

    [ObservableProperty]
    private Dictionary<string, string> langList = new()
    {
        { "zh-CN", "中文" },
        { "en-US", "English" }
    };

    [ObservableProperty]
    private ObservableCollection<TaskItem> taskList = [];

    public bool HasTasks => TaskList.Count > 0;

    public bool IsQueueEmpty => TaskList.Count == 0;

    /// <summary>
    /// 日志文本
    /// </summary>
    [ObservableProperty]
    private string logText = string.Empty;

    /// <summary>
    /// 当前批次点击开始任务时的时间
    /// </summary>
    [ObservableProperty]
    private string batchStartTimeText = "--";

    /// <summary>
    /// 当前批次全部子任务累计耗时
    /// </summary>
    [ObservableProperty]
    private string batchElapsedText = "00:00:00";

    /// <summary>
    /// 是否正在处理任务
    /// </summary>
    [ObservableProperty]
    private bool isProcessing;

    public bool CanStartTask
    {
        get { return !IsProcessing && TaskList.Any(task => task.IsSelected && !task.IsCompleted); }
    }

    public bool CanCancelTask => IsProcessing && !_stop_requested && TaskList.Any(task => task.IsSelected && CanStopItem(task));

    public bool CanClearTask => !IsProcessing && AllTasksSelected;

    /// <summary>
    /// 切换引擎
    /// </summary>
    [RelayCommand]
    private void ChangeEngine(EngineType type)
    {
        if (CurrentEngine == type)
        {
            return;
        }

        CurrentEngine = type;
        ResetEngineSelections(type);
    }

    private string GetDefaultLanguage(string language)
    {
        if (!string.IsNullOrWhiteSpace(language) && LangList.ContainsKey(language))
        {
            return language;
        }

        return LangList.Keys.FirstOrDefault() ?? "zh-CN";
    }

    private void ResetEngineSelections(EngineType type)
    {
        var option = _engine_options[type];
        CurrentSelectedNoiseLevelIndex = GetDefaultSelectionIndex(option.noise_levels);
        CurrentSelectedModelPathIndex = GetDefaultSelectionIndex(option.model_paths);
        CurrentSelectedModelNameIndex = GetDefaultSelectionIndex(option.model_names);
        CurrentSelectedScaleIndex = type == EngineType.RealESRGAN ? 2 : 0;
        CurrentSelectedTileSizeIndex = GetDefaultSelectionIndex(option.tile_sizes);
    }

    private static int GetDefaultSelectionIndex(
        IReadOnlyCollection<KeyValuePair<int, string>> options,
        int preferred_index = 0)
    {
        if (options.Count == 0)
        {
            return -1;
        }

        return preferred_index >= 0 && preferred_index < options.Count ? preferred_index : 0;
    }

    /// <summary>
    /// 选择文件
    /// </summary>
    [RelayCommand]
    private async Task SelectFile(CancellationToken token)
    {
        IReadOnlyCollection<IStorageFile> files;
        try
        {
            files = await OpenFilePickerAsync();
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            AppendLog(Text("LogPickFailed", ex.Message));
            return;
        }

        await ImportFilesAsync(files, token);
    }

    internal static bool IsSupportedImagePath(string path)
    {
        return ImageExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);
    }

    internal async Task ImportFilesAsync(IReadOnlyCollection<IStorageFile> files, CancellationToken token = default)
    {
        if (files.Count == 0)
        {
            return;
        }

        try
        {
            // Storage-provider objects are read on the UI thread; disk metadata can
            // be slow (particularly on network drives), so inspect it in the worker.
            var selected_files = files.Select(item => (
                Name: item.Name,
                Path: item.TryGetLocalPath() ?? item.Path.AbsolutePath)).ToArray();
            var imported = await Task.Run(() =>
            {
                const long maxFileSize = 50L * 1024 * 1024;
                var tasks = new List<TaskItem>(selected_files.Length);
                var messages = new List<(string Key, object[] Args)>();
                foreach (var item in selected_files)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var file_size = new FileInfo(item.Path).Length;
                        if (file_size > maxFileSize)
                        {
                            messages.Add(("LogFileTooLarge", [item.Name]));
                            continue;
                        }

                        tasks.Add(new TaskItem
                        {
                            Oid = Guid.NewGuid().ToString("D"),
                            Name = item.Name,
                            Path = item.Path,
                            FileSize = file_size
                        });
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        messages.Add(("LogFileReadFailed", [item.Name, ex.Message]));
                    }
                }

                return (Tasks: tasks, Messages: messages);
            }, token);

            foreach (var message in imported.Messages)
            {
                AppendLog(Text(message.Key, message.Args));
            }

            if (imported.Tasks.Count > 0)
            {
                _batchOutputFiles?.ProtectInputs(imported.Tasks);
                // Publish once instead of Add/Clear/Add notifications for every row.
                // OrderBy is stable and preserves the existing task objects/states.
                TaskList = new ObservableCollection<TaskItem>(
                    TaskList.Concat(imported.Tasks).OrderBy(task => task.FileSize));
                AppendLog(Text("LogFilesAdded", imported.Tasks.Count));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            AppendLog(Text("LogPickFailed", ex.Message));
        }
    }

    /// <summary>
    /// 选择输出目录
    /// </summary>
    [RelayCommand]
    private async Task SelectOutputDirectory(CancellationToken token)
    {
        try
        {
            var folders = await OpenFolderPickerAsync(OutputDirectory);
            if (folders is not { Count: > 0 })
            {
                return;
            }

            var path = folders.First().Path.IsFile
                ? folders.First().Path.LocalPath
                : folders.First().Path.AbsolutePath;

            if (string.IsNullOrWhiteSpace(path))
            {
                return;
            }

            OutputDirectory = path;
            AppendLog(Text("LogOutputSet", OutputDirectory));
        }
        catch (Exception ex)
        {
            AppendLog(Text("LogFolderPickFailed", ex.Message));
        }
    }

    /// <summary>
    /// 在系统文件管理器中打开当前输出目录。
    /// </summary>
    [RelayCommand]
    private Task OpenOutputDirectory()
    {
        var desktop = Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        return OpenOutputDirectoryAsync(desktop?.MainWindow?.Launcher);
    }

    private async Task OpenOutputDirectoryAsync(ILauncher launcher)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(OutputDirectory))
            {
                AppendLog(Text("LogMissingOutput"));
                return;
            }

            var path = Path.GetFullPath(OutputDirectory);
            if (launcher == null)
            {
                AppendLog(Text("LogMissingLauncher"));
                return;
            }

            var directory = await Task.Run(() => Directory.CreateDirectory(path));
            if (!await launcher.LaunchDirectoryInfoAsync(directory))
            {
                AppendLog(Text("LogFolderNotOpened", path));
            }
        }
        catch (Exception ex)
        {
            AppendLog(Text("LogFolderOpenFailed", ex.Message));
        }
    }

    public void ChangeLanguage(string language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return;
        }

        var selected = GetDefaultLanguage(language);
        if (CurrentLang == selected)
        {
            return;
        }

        ApplyLanguage(selected);
        CurrentLang = selected;
        RefreshTaskLanguage();
        SavePreferences(_settingsService.Current with { Language = CurrentLang });
    }


    /// <summary>
    /// 清空任务列表
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanClearTask))]
    private void ClearTask()
    {
        if (!CanClearTask)
        {
            return;
        }

        TaskList.Clear();
        ResetBatchTiming();
        AppendLog(Text("QueueCleared"));
    }

    /// <summary>
    /// 清空日志
    /// </summary>
    [RelayCommand]
    private void ClearLog()
    {
        _log_builder.Clear();
        LogText = string.Empty;
    }


    /// <summary>
    /// 移除单个任务
    /// </summary>
    [RelayCommand]
    private void RemoveTask(TaskItem task)
    {
        if (task == null)
        {
            return;
        }

        if (_active_tasks.ContainsKey(task))
        {
            AppendLog(Text("QueueCannotRemove", task.Name));
            return;
        }

        if (TaskList.Remove(task))
        {
            AppendLog(Text("QueueRemoved", task.Name));
        }
    }

    private ProcessingSettings CreateProcessingSettings()
    {
        var option = CurrentEngineOption;
        var model_path = GetCurrentValue(option.model_paths, CurrentSelectedModelPathIndex);
        var gpu_id = SelectedGpuIndex >= 0 ? SelectedGpuIndex.ToString() : "0";

        return new ProcessingSettings
        {
            Engine = CurrentEngine,
            ModelPath = ResolveModelPath(model_path),
            ModelName = GetCurrentValue(option.model_names, CurrentSelectedModelNameIndex),
            NoiseLevel = GetCurrentValue(option.noise_levels, CurrentSelectedNoiseLevelIndex),
            Scale = AvailableScales.ElementAtOrDefault(CurrentSelectedScaleIndex) ?? AvailableScales[0],
            ThreadCount = ThreadCount,
            TileSize = GetCurrentValue(option.tile_sizes, CurrentSelectedTileSizeIndex, "0"),
            OutputFormat = OutputFormat,
            OutputSuffix = OutputSuffix,
            OverwriteExistingFiles = OverwriteExistingFiles,
            MaxConcurrentTasks = Math.Clamp(MaxConcurrentTasks, 1, 4),
            OutputDirectory = OutputDirectory,
            GpuId = gpu_id,
            TtaMode = TtaMode ? 1 : 0
        };
    }

    private bool ValidateProcessingSettings(ProcessingSettings settings)
    {
        if (!AppSettings.IsValidOutputSuffix(settings.OutputSuffix))
        {
            AppendLog(Text("InvalidOutputSuffix"));
            return false;
        }

        if (string.IsNullOrWhiteSpace(settings.ModelPath) || !Directory.Exists(settings.ModelPath))
        {
            AppendLog(Text("QueueModelDirectoryMissing", settings.ModelPath));
            return false;
        }

        var (param_path, bin_path) = GetRequiredModelFiles(settings);
        if (!File.Exists(param_path) || !File.Exists(bin_path))
        {
            AppendLog(Text("QueueModelFilesMissing", param_path, bin_path));
            return false;
        }

        if (string.IsNullOrWhiteSpace(settings.OutputDirectory))
        {
            AppendLog(Text("QueueEmptyDirectory"));
            return false;
        }

        try
        {
            // Resolve once: both processing and the final log use the same full
            // path even if the user changes OutputDirectory during this batch.
            settings.OutputDirectory = Path.GetFullPath(settings.OutputDirectory);
            Directory.CreateDirectory(settings.OutputDirectory);
        }
        catch (Exception ex)
        {
            AppendLog(Text("QueueInvalidDirectory", settings.OutputDirectory, ex.Message));
            return false;
        }

        return true;
    }

    private static (string ParamPath, string BinPath) GetRequiredModelFiles(ProcessingSettings settings)
    {
        var name = settings.Engine switch
        {
            EngineType.waifu2x when settings.NoiseLevel == "-1" => "scale2.0x_model",
            EngineType.waifu2x when settings.Scale == "1" => $"noise{settings.NoiseLevel}_model",
            EngineType.waifu2x => $"noise{settings.NoiseLevel}_scale2.0x_model",
            EngineType.srmd when settings.NoiseLevel == "-1" => $"srmdnf_x{settings.Scale}",
            EngineType.srmd => $"srmd_x{settings.Scale}",
            _ when string.IsNullOrEmpty(settings.ModelName) || settings.ModelName == "realesr-animevideov3"
                => $"realesr-animevideov3-x{settings.Scale}",
            _ => settings.ModelName
        };
        var stem = Path.Combine(settings.ModelPath, name);
        return (stem + ".param", stem + ".bin");
    }

    private static string ResolveModelPath(string model_path)
    {
        return Path.IsPathRooted(model_path)
            ? model_path
            : Path.Combine(AppContext.BaseDirectory, model_path!);
    }

    private static NcnnTaskConfig CreateNativeTaskConfig(string input_path, string output_path, ProcessingSettings settings)
    {
        var (jobs_load, jobs_proc, jobs_save) = ParseThreadCount(settings.ThreadCount);

        return new NcnnTaskConfig
        {
            EngineType = ToNativeEngine(settings.Engine),
            InputPath = input_path,
            OutputPath = output_path,
            OutputFormat = settings.OutputFormat,
            ModelPath = settings.ModelPath,
            ModelName = settings.ModelName,
            Scale = ParseInt(settings.Scale, 2),
            Noise = ParseInt(settings.NoiseLevel, 0),
            GpuId = ParseInt(settings.GpuId, 9999),
            TileSize = ParseInt(settings.TileSize, 0),
            JobsLoad = jobs_load,
            JobsProc = jobs_proc,
            JobsSave = jobs_save,
            TtaMode = settings.TtaMode,
            Verbose = 0
        };
    }

    private void StartBatchTiming(DateTime start_time)
    {
        _batch_start_time = start_time;
        _batch_finish_time = null;
        BatchStartTimeText = start_time.ToString("yyyy-MM-dd HH:mm:ss");
        BatchElapsedText = FormatElapsed(TimeSpan.Zero);
        _processing_timer.Start();
    }

    private void StopBatchTiming(DateTime finish_time)
    {
        if (_batch_start_time == null)
        {
            return;
        }

        _batch_finish_time = finish_time;
        UpdateTimingDisplays(finish_time);
        _processing_timer.Stop();
    }

    private void ResetBatchTiming()
    {
        _processing_timer.Stop();
        _batch_start_time = null;
        _batch_finish_time = null;
        BatchStartTimeText = "--";
        BatchElapsedText = FormatElapsed(TimeSpan.Zero);
    }

    private void OnProcessingTimerTick(object sender, EventArgs e)
    {
        UpdateTimingDisplays(DateTime.Now);
    }

    private void UpdateTimingDisplays(DateTime now)
    {
        if (_batch_start_time != null)
        {
            var end_time = _batch_finish_time ?? now;
            BatchElapsedText = FormatElapsed(end_time - _batch_start_time.Value);
        }

        foreach (var task in _active_tasks.Keys)
        {
            task.UpdateElapsed(now);
        }
    }

    private static NcnnEngineType ToNativeEngine(EngineType engine)
    {
        return engine switch
        {
            EngineType.waifu2x => NcnnEngineType.Waifu2x,
            EngineType.RealESRGAN => NcnnEngineType.RealESRGAN,
            EngineType.srmd => NcnnEngineType.SRMD,
            _ => throw new ArgumentOutOfRangeException(nameof(engine), engine, null)
        };
    }

    private static int CalculateDisplayProgress(NcnnProgressChangedEventArgs e)
    {
        if (e.State == Completed)
        {
            return 100;
        }

        if (e.Percent > 0)
        {
            return e.Percent;
        }

        return e.State switch
        {
            Loading => 5,
            Processing => 50,
            Saving => 90,
            _ => 0
        };
    }

    private static (int Load, int Proc, int Save) ParseThreadCount(string value)
    {
        var parts = (value ?? string.Empty).Split(':', StringSplitOptions.RemoveEmptyEntries);
        var load = parts.Length > 0 ? ParseInt(parts[0], 1) : 1;
        var proc = parts.Length > 1 ? ParseInt(parts[1], 2) : 2;
        var save = parts.Length > 2 ? ParseInt(parts[2], 2) : 2;
        return (Math.Max(1, load), Math.Max(1, proc), Math.Max(1, save));
    }

    private static int ParseInt(string value, int fallback)
    {
        return int.TryParse(value, out var result) ? result : fallback;
    }

    private static string FormatElapsed(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero)
        {
            elapsed = TimeSpan.Zero;
        }

        return $"{(int)elapsed.TotalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }

    private void NotifyTaskControlStateChanged()
    {
        OnPropertyChanged(nameof(HasTasks));
        OnPropertyChanged(nameof(IsQueueEmpty));
        RestartTaskCommand.NotifyCanExecuteChanged();
        SelectAllTasksCommand.NotifyCanExecuteChanged();
        InvertTaskSelectionCommand.NotifyCanExecuteChanged();
        NotifyTaskSelectionChanged();
    }

    private static string GetCurrentValue(Dictionary<int, string> dict, int index, string fallback = "")
    {
        return dict.GetValueOrDefault(index, fallback);
    }

    private void AppendLog(string text)
    {
        var timestamp = DateTime.Now.ToString("HH:mm:ss");
        _log_builder.Append('[').Append(timestamp).Append("] ").Append(text).AppendLine();
        if (_log_refresh_pending)
        {
            return;
        }

        _log_refresh_pending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _log_refresh_pending = false;
            LogText = _log_builder.ToString();
        }, DispatcherPriority.Background);
    }

    private static async Task<IReadOnlyCollection<IStorageFile>> OpenFilePickerAsync()
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop || desktop.MainWindow?.StorageProvider is not { } provider)
        {
            throw new NullReferenceException("Missing StorageProvider instance.");
        }

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = Text("OpenFile"),
            AllowMultiple = true,
            FileTypeFilter =
            [
                CreateImageFileType(Text("ImageFiles"), ImageExtensions),
                CreateImageFileType(".jpg", JpegExtensions),
                CreateImageFileType(PngExtension, [PngExtension]),
                CreateImageFileType(WebpExtension, [WebpExtension])
            ]
        });
        return files.Count > 0 ? files : [];
    }

    private static FilePickerFileType CreateImageFileType(string name, string[] extensions)
    {
        return new FilePickerFileType(name) { Patterns = extensions.Select(extension => "*" + extension).ToArray() };
    }

    private static async Task<IReadOnlyCollection<IStorageFolder>> OpenFolderPickerAsync(string suggested_path)
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime desktop || desktop.MainWindow?.StorageProvider is not { } provider)
        {
            throw new NullReferenceException("Missing StorageProvider instance.");
        }

        IStorageFolder suggested_folder = null;
        if (!string.IsNullOrWhiteSpace(suggested_path) && Directory.Exists(suggested_path))
        {
            suggested_folder = await provider.TryGetFolderFromPathAsync(suggested_path);
        }

        var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = Text("ChooseOutputDirectory"),
            AllowMultiple = false,
            SuggestedStartLocation = suggested_folder
        });
        return folders.Count > 0 ? folders : [];
    }
}
