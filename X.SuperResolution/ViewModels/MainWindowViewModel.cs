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
using TaskItem = X.SuperResolution.Model.TaskItem;

// ReSharper disable InconsistentNaming
namespace X.SuperResolution.ViewModels;

public partial class MainWindowViewModel : ViewModelBase
{
    public static string Copyright { get; } = typeof(MainWindowViewModel).Assembly
        .GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright ?? string.Empty;

    private TaskItem _current_processing_task;
    private NcnnImageProcessor _processor;
    private NcnnImageProcessingTask _current_native_task;
    private readonly StringBuilder _log_builder = new();
    private bool _log_refresh_pending;
    private readonly Lock _progress_lock = new();
    private long _last_progress_tick;
    private object _last_progress_sender;
    private NcnnTaskState? _last_received_native_state;
    private NcnnTaskState? _last_native_state;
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
        CurrentLang = GetDefaultLanguage(_settingsService.Current.Language);
        OutputDirectory = _settingsService.Current.OutputDirectory;
        ResetEngineSelections(CurrentEngine);
        _processing_timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _processing_timer.Tick += OnProcessingTimerTick;
    }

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
                    scales = new Dictionary<int, string>
                    {
                        { 0, "1" }, { 1, "2" }, { 2, "4" }, { 3, "8" }, { 4, "16" }, { 5, "32" }
                    },
                    model_paths = new Dictionary<int, string>
                    {
                        { 0, "models-cunet" },
                        { 1, "models-upconv_7_photo" },
                        { 2, "models-upconv_7_anime_style_art_rgb" }
                    },
                    output_formats = new Dictionary<int, string>
                    {
                        { 0, "png" }, { 1, "jpg" }, { 2, "webp" }
                    },
                    tile_sizes = new Dictionary<int, string>
                    {
                        { 0, "0" }, { 1, "32" }, { 2, "64" }, { 3, "128" }, { 4, "256" }, { 5, "512" }
                    },
                    thread_counts = new Dictionary<int, string>
                    {
                        { 0, "1:2:2" }, { 1, "2:2:2" }, { 2, "2:4:2" }, { 3, "4:4:4" }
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
                    scales = new Dictionary<int, string>
                    {
                        { 0, "2" }, { 1, "3" }, { 2, "4" }
                    },
                    model_paths = new Dictionary<int, string>
                    {
                        { 0, "models" }
                    },
                    model_names = new Dictionary<int, string>
                    {
                        { 0, "realesr-animevideov3" },
                        { 1, "realesrgan-x4plus" },
                        { 2, "realesrgan-x4plus-anime" },
                        { 3, "realesrnet-x4plus" }
                    },
                    output_formats = new Dictionary<int, string>
                    {
                        { 0, "png" }, { 1, "jpg" }, { 2, "webp" }
                    },
                    tile_sizes = new Dictionary<int, string>
                    {
                        { 0, "0" }, { 1, "32" }, { 2, "64" }, { 3, "128" }, { 4, "256" }, { 5, "512" }
                    },
                    thread_counts = new Dictionary<int, string>
                    {
                        { 0, "1:2:2" }, { 1, "2:2:2" }, { 2, "2:4:2" }, { 3, "4:4:4" }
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
                    scales = new Dictionary<int, string>
                    {
                        { 0, "2" }, { 1, "3" }, { 2, "4" }
                    },
                    model_paths = new Dictionary<int, string>
                    {
                        { 0, "models-srmd" }
                    },
                    output_formats = new Dictionary<int, string>
                    {
                        { 0, "png" }, { 1, "jpg" }, { 2, "webp" }
                    },
                    tile_sizes = new Dictionary<int, string>
                    {
                        { 0, "0" }, { 1, "32" }, { 2, "64" }, { 3, "128" }, { 4, "256" }, { 5, "512" }
                    },
                    thread_counts = new Dictionary<int, string>
                    {
                        { 0, "1:2:2" }, { 1, "2:2:2" }, { 2, "2:4:2" }, { 3, "4:4:4" }
                    }
                }
            }
        }.ToFrozenDictionary();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWaifu2x))]
    [NotifyPropertyChangedFor(nameof(IsSrmd))]
    [NotifyPropertyChangedFor(nameof(IsRealESRGAN))]
    [NotifyPropertyChangedFor(nameof(EngineSelectionIndex))]
    [NotifyPropertyChangedFor(nameof(HasModelNameOption))]
    [NotifyPropertyChangedFor(nameof(CurrentEngineOption))]
    [NotifyPropertyChangedFor(nameof(CurrentSelectedModelNameIndex))]
    [NotifyPropertyChangedFor(nameof(CurrentSelectedModelPathIndex))]
    [NotifyPropertyChangedFor(nameof(CurrentSelectedNoiseLevelIndex))]
    [NotifyPropertyChangedFor(nameof(CurrentSelectedOutputFormatIndex))]
    [NotifyPropertyChangedFor(nameof(CurrentSelectedTileSizeIndex))]
    [NotifyPropertyChangedFor(nameof(CurrentSelectedThreadCountIndex))]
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

    [ObservableProperty]
    private int currentSelectedModelNameIndex;

    [ObservableProperty]
    private int currentSelectedOutputFormatIndex;

    [ObservableProperty]
    private int currentSelectedTileSizeIndex;

    [ObservableProperty]
    private int currentSelectedThreadCountIndex;

    [ObservableProperty]
    private int selectedGpuIndex;

    [ObservableProperty]
    private bool ttaMode;

    [ObservableProperty]
    private string outputDirectory = AppContext.BaseDirectory;

    [ObservableProperty]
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
        get { return !IsProcessing && TaskList.Any(task => !IsTaskCompleted(task)); }
    }

    public bool CanCancelTask => IsProcessing && _current_task_cts != null;

    public bool CanClearTask => !IsProcessing && TaskList.Count > 0;

    /// <summary>
    /// 切换引擎
    /// </summary>
    [RelayCommand]
    private void ChangeEngine(EngineType type)
    {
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
        CurrentSelectedScaleIndex = GetDefaultSelectionIndex(
            option.scales,
            type == EngineType.RealESRGAN ? 2 : 0);
        CurrentSelectedModelPathIndex = GetDefaultSelectionIndex(option.model_paths);
        CurrentSelectedModelNameIndex = GetDefaultSelectionIndex(option.model_names);
        CurrentSelectedOutputFormatIndex = GetDefaultSelectionIndex(option.output_formats);
        CurrentSelectedTileSizeIndex = GetDefaultSelectionIndex(option.tile_sizes);
        CurrentSelectedThreadCountIndex = GetDefaultSelectionIndex(option.thread_counts);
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
        try
        {
            var files = await OpenFilePickerAsync();
            if (files is not { Count: > 0 })
            {
                return;
            }

            // Storage-provider objects are read on the UI thread; disk metadata can
            // be slow (particularly on network drives), so inspect it in the worker.
            var selected_files = files.Select(item => (
                Name: item.Name,
                Path: item.Path.IsFile ? item.Path.LocalPath : item.Path.AbsolutePath)).ToArray();
            var imported = await Task.Run(() =>
            {
                const long maxFileSize = 50L * 1024 * 1024;
                var tasks = new List<TaskItem>(selected_files.Length);
                var messages = new List<string>();
                foreach (var item in selected_files)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var file_size = new FileInfo(item.Path).Length;
                        if (file_size > maxFileSize)
                        {
                            messages.Add($"[提示] 跳过超过 50MB 的文件: {item.Name}");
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
                        messages.Add($"[错误] 无法读取文件: {item.Name} ({ex.Message})");
                    }
                }

                return (Tasks: tasks, Messages: messages);
            }, token);

            foreach (var message in imported.Messages)
            {
                AppendLog(message);
            }

            if (imported.Tasks.Count > 0)
            {
                // Publish once instead of Add/Clear/Add notifications for every row.
                // OrderBy is stable and preserves the existing task objects/states.
                TaskList = new ObservableCollection<TaskItem>(
                    TaskList.Concat(imported.Tasks).OrderBy(task => task.FileSize));
                AppendLog($"已添加 {imported.Tasks.Count} 个文件");
            }

            NotifyTaskControlStateChanged();
        }
        catch (Exception ex)
        {
            AppendLog($"[错误] 选择文件失败: {ex.Message}");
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
            _settingsService.SetOutputDirectory(OutputDirectory);
            AppendLog($"输出目录已设置: {OutputDirectory}");
        }
        catch (Exception ex)
        {
            AppendLog($"[错误] 选择输出目录失败: {ex.Message}");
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
                AppendLog("[错误] 无法打开输出目录：目录不能为空");
                return;
            }

            var path = Path.GetFullPath(OutputDirectory);
            if (launcher == null)
            {
                AppendLog("[错误] 无法打开输出目录：系统文件管理器服务不可用");
                return;
            }

            var directory = await Task.Run(() => Directory.CreateDirectory(path));
            if (!await launcher.LaunchDirectoryInfoAsync(directory))
            {
                AppendLog($"[错误] 系统未能打开输出目录: {path}");
            }
        }
        catch (Exception ex)
        {
            AppendLog($"[错误] 打开输出目录失败: {ex.Message}");
        }
    }

    public void ChangeLanguage(string language)
    {
        if (string.IsNullOrWhiteSpace(language))
        {
            return;
        }

        CurrentLang = language;
        _settingsService.SetLanguage(language);
    }

    public string CurrentTheme => _settingsService.Current.Theme;

    public void ChangeTheme(string theme)
    {
        _settingsService.SetTheme(theme);
    }

    /// <summary>
    /// 开始处理任务
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanStartTask))]
    private async Task StartTask(CancellationToken token)
    {
        if (!CanStartTask)
        {
            return;
        }

        var settings = CreateProcessingSettings();
        if (!ValidateProcessingSettings(settings))
        {
            return;
        }

        var pending_tasks = TaskList
            .Where(task => !IsTaskCompleted(task))
            .OrderBy(task => task.FileSize)
            .ToList();
        if (pending_tasks.Count == 0)
        {
            AppendLog("没有需要处理的任务");
            NotifyTaskControlStateChanged();
            return;
        }

        foreach (var task in pending_tasks)
        {
            task.ResetTiming();
        }

        StartBatchTiming(DateTime.Now);
        IsProcessing = true;
        _stop_requested = false;
        _current_task_cts = CancellationTokenSource.CreateLinkedTokenSource(token);
        NotifyTaskControlStateChanged();

        AppendLog("----- 开始处理 -----");
        var completed_count = 0;

        try
        {
            var version = await Task.Run(() =>
            {
                EnsureProcessor();
                return NcnnImageProcessor.GetVersion();
            }, _current_task_cts.Token);
            AppendLog($"引擎已初始化: lucifer_ncnn_vulkan: {version}");

            foreach (var task in pending_tasks.Where(task => TaskList.Contains(task)))
            {
                if (_current_task_cts.IsCancellationRequested)
                {
                    break;
                }

                task.Status = "处理中...";
                task.Progress = 0;
                task.StartTiming(DateTime.Now);
                _current_processing_task = task;
                _last_native_state = null;
                NotifyTaskControlStateChanged();

                AppendLog($"开始处理: {task.Name}");

                try
                {
                    var result = await ProcessCurrentTaskAsync(task, settings, _current_task_cts.Token);

                    if (result == Completed)
                    {
                        completed_count++;
                        task.Progress = 100;
                        task.Status = "完成";
                        AppendLog($"完成: {task.Name}");
                    }
                    else if (result == Cancelled)
                    {
                        task.Status = _stop_requested ? "已停止" : "已取消";
                        AppendLog(_stop_requested ? $"已停止: {task.Name}" : $"已取消: {task.Name}");
                        break;
                    }
                    else
                    {
                        task.Status = "失败";
                        AppendLog($"[错误] 处理失败: {task.Name} (state={result})");
                    }
                }
                catch (OperationCanceledException)
                {
                    _current_native_task?.Cancel();
                    task.Status = _stop_requested ? "已停止" : "已取消";
                    AppendLog(_stop_requested ? $"已停止: {task.Name}" : $"已取消: {task.Name}");
                    break;
                }
                catch (Exception ex)
                {
                    task.Status = "失败";
                    AppendLog($"[错误] 处理失败: {task.Name} ({ex.Message})");
                }
                finally
                {
                    task.StopTiming(DateTime.Now);
                    _current_processing_task = null;
                    _current_native_task = null;
                    NotifyTaskControlStateChanged();
                }
            }
        }
        catch (OperationCanceledException) when (_current_task_cts.IsCancellationRequested)
        {
            AppendLog(_stop_requested ? "已停止当前队列" : "已取消当前队列");
        }
        catch (Exception ex)
        {
            AppendLog($"[错误] {ex.Message}");
        }
        finally
        {
            _current_processing_task = null;
            _current_native_task = null;
            _current_task_cts?.Dispose();
            _current_task_cts = null;

            if (_stop_requested)
            {
                MarkUnfinishedTasksStopped();
            }

            StopBatchTiming(DateTime.Now);
            IsProcessing = false;
            NotifyTaskControlStateChanged();
            var completion = completed_count == pending_tasks.Count
                ? $"本批次已全部完成（{completed_count} 张）"
                : completed_count > 0
                    ? $"本批次部分完成（{completed_count}/{pending_tasks.Count} 张）"
                    : "本批次未完成任何图片";
            AppendLog($"{completion}，输出目录: {settings.OutputDirectory}");
            AppendLog("----- 处理结束 -----");
        }
    }

    /// <summary>
    /// 取消当前处理队列
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanCancelTask))]
    private void CancelTask()
    {
        if (!CanCancelTask)
        {
            return;
        }

        try
        {
            _stop_requested = true;
            MarkUnfinishedTasksStopped(_current_processing_task);
            _current_task_cts?.Cancel();
            _current_native_task?.Cancel();
            if (_current_processing_task != null)
            {
                _current_processing_task.Status = "正在停止";
            }

            AppendLog("已请求停止当前队列");
        }
        catch (Exception ex)
        {
            AppendLog($"[错误] 停止失败: {ex.Message}");
        }
        finally
        {
            NotifyTaskControlStateChanged();
        }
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
        AppendLog("已清空任务列表");
        NotifyTaskControlStateChanged();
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
        if (_current_processing_task == task)
        {
            AppendLog($"[提示] 无法移除正在执行的任务: {task.Name}");
            return;
        }

        TaskList.Remove(task);
        AppendLog($"已移除: {task.Name}");
        NotifyTaskControlStateChanged();
    }

    private async Task<NcnnTaskState> ProcessCurrentTaskAsync(
        TaskItem task,
        ProcessingSettings settings,
        CancellationToken cancellation_token)
    {
        var native_task = await Task.Run(() =>
        {
            cancellation_token.ThrowIfCancellationRequested();
            var input_path = task.Path;
            var output_dir = settings.OutputDirectory;
            Directory.CreateDirectory(output_dir);

            var file_name = Path.GetFileNameWithoutExtension(input_path);
            var extension = settings.OutputFormat;
            var output_path = Path.Combine(output_dir, $"{file_name}_out.{extension}");

            // 如果输出文件已存在则先删除
            if (File.Exists(output_path))
            {
                File.Delete(output_path);
            }

            var config = CreateNativeTaskConfig(input_path, output_path, settings);
            return EnsureProcessor().CreateTask(config);
        }, cancellation_token);

        try
        {
            _current_native_task = native_task;
            native_task.ProgressChanged += OnNativeProgress;
            NotifyTaskControlStateChanged();
            return await Task.Run(() => native_task.StartAndWaitAsync(cancellation_token), cancellation_token);
        }
        finally
        {
            native_task.ProgressChanged -= OnNativeProgress;
            await native_task.DisposeAsync();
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
            Scale = GetCurrentValue(option.scales, CurrentSelectedScaleIndex),
            ThreadCount = GetCurrentValue(option.thread_counts, CurrentSelectedThreadCountIndex, "1:2:2"),
            TileSize = GetCurrentValue(option.tile_sizes, CurrentSelectedTileSizeIndex, "0"),
            OutputFormat = GetCurrentValue(option.output_formats, CurrentSelectedOutputFormatIndex, "png"),
            OutputDirectory = OutputDirectory,
            GpuId = gpu_id,
            TtaMode = TtaMode ? 1 : 0
        };
    }

    private bool ValidateProcessingSettings(ProcessingSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.ModelPath) || !Directory.Exists(settings.ModelPath))
        {
            AppendLog($"[错误] 模型目录不存在: {settings.ModelPath}");
            return false;
        }

        if (settings.Engine == EngineType.RealESRGAN)
        {
            var (param_path, bin_path) = GetRealESRGANModelFiles(settings);
            if (!File.Exists(param_path) || !File.Exists(bin_path))
            {
                AppendLog($"[错误] Real-ESRGAN 模型文件不存在: {Path.GetFileName(param_path)} / {Path.GetFileName(bin_path)}");
                AppendLog($"[错误] 模型目录: {settings.ModelPath}");
                return false;
            }
        }
        else if (!Directory.EnumerateFiles(settings.ModelPath, "*.param").Any())
        {
            AppendLog($"[错误] 模型目录中没有 .param 文件: {settings.ModelPath}");
            return false;
        }

        if (string.IsNullOrWhiteSpace(settings.OutputDirectory))
        {
            AppendLog("[错误] 输出目录不能为空");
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
            AppendLog($"[错误] 输出目录不可用: {settings.OutputDirectory} ({ex.Message})");
            return false;
        }

        return true;
    }

    private static (string ParamPath, string BinPath) GetRealESRGANModelFiles(ProcessingSettings settings)
    {
        var model_name = string.IsNullOrWhiteSpace(settings.ModelName)
            ? "realesr-animevideov3"
            : settings.ModelName;
        var scale = ParseInt(settings.Scale, 4);
        var file_stem = model_name == "realesr-animevideov3"
            ? $"{model_name}-x{scale}"
            : model_name;

        return (
            Path.Combine(settings.ModelPath, $"{file_stem}.param"),
            Path.Combine(settings.ModelPath, $"{file_stem}.bin"));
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

    private NcnnImageProcessor EnsureProcessor()
    {
        return _processor ??= new NcnnImageProcessor();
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

        _current_processing_task?.UpdateElapsed(now);
    }

    private void OnNativeProgress(object sender, NcnnProgressChangedEventArgs e)
    {
        lock (_progress_lock)
        {
            var now = Environment.TickCount64;
            var state_changed = !ReferenceEquals(_last_progress_sender, sender) || _last_received_native_state != e.State;
            if (!state_changed && e.State is not (Completed or Cancelled or Failed) && now - _last_progress_tick < 50)
            {
                return;
            }

            _last_progress_sender = sender;
            _last_received_native_state = e.State;
            _last_progress_tick = now;
        }

        Dispatcher.UIThread.Post(() =>
        {
            var current_task = _current_processing_task;
            // A callback already queued when the native task finished must never
            // update the next image in the batch.
            if (current_task == null || !ReferenceEquals(sender, _current_native_task))
            {
                return;
            }

            current_task.Progress = CalculateDisplayProgress(e);
            current_task.Status = _stop_requested && e.State == Cancelled
                ? "已停止"
                : ToTaskStatus(e.State);

            var native_state_changed = _last_native_state != e.State;
            if (native_state_changed)
            {
                _last_native_state = e.State;
                AppendLog($"引擎状态: {ToTaskStatus(e.State)}");
                NotifyTaskControlStateChanged();
            }
        });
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

    private static string ToTaskStatus(NcnnTaskState state)
    {
        return state switch
        {
            Loading => "加载中",
            Processing => "处理中",
            Saving => "保存中",
            Completed => "已完成",
            Cancelled => "已取消",
            Paused => "已暂停",
            Failed => "失败",
            _ => "等待中"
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

    private static bool IsTaskCompleted(TaskItem task)
    {
        return task.Progress >= 100 || task.Status == "完成";
    }

    private void MarkUnfinishedTasksStopped(TaskItem current_task = null)
    {
        foreach (var task in TaskList.Where(task => !IsTaskCompleted(task)))
        {
            task.Status = ReferenceEquals(task, current_task) ? "正在停止" : "已停止";
        }
    }

    private void NotifyTaskControlStateChanged()
    {
        OnPropertyChanged(nameof(HasTasks));
        OnPropertyChanged(nameof(IsQueueEmpty));
        OnPropertyChanged(nameof(CanStartTask));
        OnPropertyChanged(nameof(CanCancelTask));
        OnPropertyChanged(nameof(CanClearTask));
        StartTaskCommand.NotifyCanExecuteChanged();
        CancelTaskCommand.NotifyCanExecuteChanged();
        ClearTaskCommand.NotifyCanExecuteChanged();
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
            Title = "选择图片文件",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new FilePickerFileType("Image") { Patterns = ["*.jpg", "*.jpeg", "*.png", "*.webp"] },
                new FilePickerFileType(".jpg") { Patterns = ["*.jpg", "*.jpeg"] },
                new FilePickerFileType(".png") { Patterns = ["*.png"] },
                new FilePickerFileType(".webp") { Patterns = ["*.webp"] }
            ]
        });
        return files.Count > 0 ? files : [];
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
            Title = "选择输出目录",
            AllowMultiple = false,
            SuggestedStartLocation = suggested_folder
        });
        return folders.Count > 0 ? folders : [];
    }
}
