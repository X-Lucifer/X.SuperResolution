using Avalonia.Threading;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;
using X.SuperResolution.Engine;
using X.SuperResolution.Model;
using X.SuperResolution.Services;
using static X.SuperResolution.Services.LocalizationService;

namespace X.SuperResolution.ViewModels;

public partial class MainWindowViewModel
{
    // The dispatcher owns the queue and observable row state.
    private readonly Dictionary<TaskItem, CancellationTokenSource> _active_tasks = [];
    private readonly HashSet<TaskItem> _waitingTasks = [];
    private BatchOutputFiles _batchOutputFiles;
    private readonly Queue<(TaskItem[] Items, ProcessingSettings Settings)> _scheduledBatches = [];
    private Task _processingTask = Task.CompletedTask;

    [RelayCommand(CanExecute = nameof(CanStartTask))]
    private Task StartTask(CancellationToken token)
    {
        return CanStartTask
            ? ScheduleBatch(TaskList.Where(task => task.IsSelected && !task.IsCompleted), token)
            : Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(CanRestartSelectedTasks))]
    private Task RestartSelectedTasks(CancellationToken token)
    {
        return CanRestartSelectedTasks
            ? ScheduleBatch(TaskList.Where(task => task.IsSelected), token)
            : Task.CompletedTask;
    }

    private bool CanRestartTask(TaskItem item) => item is { IsCompleted: true } && _queuedTasks.Contains(item)
        && !_active_tasks.ContainsKey(item) && (!IsProcessing || !_current_task_cts.IsCancellationRequested);

    [RelayCommand(CanExecute = nameof(CanRestartTask), AllowConcurrentExecutions = true)]
    private Task RestartTask(TaskItem item)
    {
        return CanRestartTask(item) ? ScheduleBatch([item], CancellationToken.None) : Task.CompletedTask;
    }

    private Task ScheduleBatch(IEnumerable<TaskItem> tasks, CancellationToken token)
    {
        var settings = CreateProcessingSettings();
        if (!ValidateProcessingSettings(settings))
        {
            return Task.CompletedTask;
        }

        var pending = tasks.OrderBy(task => task.FileSize).ToArray();
        foreach (var item in pending)
        {
            _waitingTasks.Add(item);
            item.ResetTiming();
            item.Progress = 0;
            item.StatusKey = "QueueWaiting";
        }

        _scheduledBatches.Enqueue((pending, settings));
        if (!IsProcessing)
        {
            _processingTask = ProcessScheduledBatchesAsync(token);
        }
        else
        {
            NotifyTaskControlStateChanged();
        }

        return _processingTask;
    }

    private async Task ProcessScheduledBatchesAsync(CancellationToken token)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        _current_task_cts = cancellation;
        _stop_requested = false;
        IsProcessing = true;
        NotifyTaskControlStateChanged();
        try
        {
            while (!cancellation.IsCancellationRequested && _scheduledBatches.TryDequeue(out var batch))
            {
                var pending = batch.Items.Where(item => _queuedTasks.Contains(item) && _waitingTasks.Contains(item)).ToArray();
                if (pending.Length > 0)
                {
                    await RunBatchAsync(pending, batch.Settings, cancellation.Token);
                }
            }
        }
        finally
        {
            // A stop also withdraws single-row reruns requested while another batch was busy.
            while (_scheduledBatches.TryDequeue(out var batch))
            {
                foreach (var item in batch.Items)
                {
                    item.StatusKey = _stop_requested ? "QueueStopped" : "QueueCancelled";
                }
            }

            _current_task_cts = null;
            _waitingTasks.Clear();
            IsProcessing = false;
            NotifyTaskControlStateChanged();
        }
    }

    private async Task RunBatchAsync(TaskItem[] pending, ProcessingSettings settings, CancellationToken token)
    {
        NcnnImageProcessor processor = null;
        var batch_started = false;
        var completed = 0;
        try
        {
            var outputFiles = new BatchOutputFiles(TaskList, settings.OutputDirectory, settings.OutputSuffix,
                settings.OutputFormat, settings.OverwriteExistingFiles);
            _batchOutputFiles = outputFiles;
            var output_paths = await Task.Run(() => outputFiles.Reserve(pending, token), token);
            StartBatchTiming(DateTime.Now);
            batch_started = true;
            AppendLog(Text("QueueStart"));
            processor = await Task.Run(() => new NcnnImageProcessor(), token);
            var version = await Task.Run(NcnnImageProcessor.GetVersion, token);
            AppendLog(Text("QueueEngineReady", version));

            var waiting = new Queue<TaskItem>(pending);
            var workers = Math.Min(settings.MaxConcurrentTasks, pending.Length);
            var running = new Task[workers];
            for (var index = 0; index < workers; index++)
            {
                running[index] = RunWorkerAsync();
            }

            await Task.WhenAll(running);

            async Task RunWorkerAsync()
            {
                while (!token.IsCancellationRequested && waiting.TryDequeue(out var item))
                {
                    // Users can remove waiting rows and add images for the next batch.
                    if (!_waitingTasks.Remove(item) || !_queuedTasks.Contains(item))
                    {
                        continue;
                    }

                    if (await ProcessItemAsync(processor, item, outputFiles, output_paths[item], settings, token))
                    {
                        completed++;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Cancellation during native initialization has no active image.
        }
        catch (Exception ex)
        {
            foreach (var item in pending.Where(item => item.StatusKey == "QueueWaiting"))
            {
                item.StatusKey = "QueueFailed";
            }
            AppendLog(Text("QueueError", FormatEngineError(ex)));
        }
        finally
        {
            try
            {
                if (processor != null)
                {
                    await Task.Run(processor.Dispose);
                }
            }
            finally
            {
                foreach (var item in pending)
                {
                    // A completed row may already be waiting for a separately requested rerun.
                    if (item.StatusKey is "QueueFailed" or "QueueStopped" or "QueueCancelled")
                    {
                        _waitingTasks.Remove(item);
                    }
                }
                if (token.IsCancellationRequested)
                {
                    foreach (var item in pending.Where(item => item.StatusKey is "QueueWaiting" or "QueueStopping"))
                    {
                        item.StatusKey = _stop_requested ? "QueueStopped" : "QueueCancelled";
                    }
                }

                _batchOutputFiles = null;
                if (batch_started)
                {
                    StopBatchTiming(DateTime.Now);
                    AppendLog(Text("QueueSummary", completed, pending.Length, settings.OutputDirectory));
                }
            }
        }
    }

    private async Task<bool> ProcessItemAsync(NcnnImageProcessor processor, TaskItem item, BatchOutputFiles outputFiles,
        BatchOutputFiles.Destination destination, ProcessingSettings settings, CancellationToken batchToken)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(batchToken);
        var token = cancellation.Token;
        _active_tasks.Add(item, cancellation);
        RemoveSelectedTasksCommand.NotifyCanExecuteChanged();
        item.StatusKey = "QueueProcessing";
        item.StartTiming(DateTime.Now);
        AppendLog(Text("QueueItemStart", item.Name));

        // Publish completed files atomically. Failed and cancelled tasks leave
        // the user's previous output intact.
        var temporary_path = Path.Combine(settings.OutputDirectory, $".xsr-{Guid.NewGuid():N}.{settings.OutputFormat}");
        var published = false;
        var accept_progress = true;
        var progress_lock = new Lock();
        NcnnTaskState? last_state = null;
        long last_tick = 0;
        try
        {
            var config = CreateNativeTaskConfig(item.Path, temporary_path, settings);
            await using var native = await Task.Run(() => processor.CreateTask(config), token);
            native.ProgressChanged += ReportProgress;
            NcnnTaskState state;
            try
            {
                state = await Task.Run(() => native.StartAndWaitAsync(token), token);
            }
            finally
            {
                accept_progress = false;
                native.ProgressChanged -= ReportProgress;
            }

            if (state == NcnnTaskState.Cancelled)
            {
                throw new OperationCanceledException(token);
            }

            if (state != NcnnTaskState.Completed)
            {
                throw new InvalidOperationException(state.ToString());
            }

            token.ThrowIfCancellationRequested();
            var output_path = await Task.Run(() => outputFiles.Publish(temporary_path, destination, token), token);
            published = true;
            item.CompletedOutputPath = output_path;
            item.CompletedOutputBasePath = destination.BasePath;
            item.Progress = 100;
            item.StatusKey = "QueueCompleted";
            AppendLog(Text("QueueItemCompleted", item.Name, output_path));
            return true;
        }
        catch (OperationCanceledException)
        {
            item.StatusKey = _stop_requested || item.StatusKey == "QueueStopping" ? "QueueStopped" : "QueueCancelled";
            AppendLog(Text("QueueItemState", item.Name, item.Status));
        }
        catch (Exception ex)
        {
            item.StatusKey = "QueueFailed";
            AppendLog(Text("QueueItemError", item.Name, FormatEngineError(ex)));
        }
        finally
        {
            accept_progress = false;
            _active_tasks.Remove(item);
            RemoveSelectedTasksCommand.NotifyCanExecuteChanged();
            CancelTaskCommand.NotifyCanExecuteChanged();
            item.StopTiming(DateTime.Now);
            if (item.IsCompleted)
            {
                RestartTaskCommand.NotifyCanExecuteChanged();
            }
            try
            {
                if (!published)
                {
                    await Task.Run(() => File.Delete(temporary_path));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                AppendLog(Text("QueueCleanupError", temporary_path, ex.Message));
            }
        }

        return false;

        void ReportProgress(object sender, NcnnProgressChangedEventArgs progress)
        {
            // Only the managed commit above can mark a row complete.
            if (progress.State is NcnnTaskState.Completed or NcnnTaskState.Cancelled or NcnnTaskState.Failed)
            {
                return;
            }

            lock (progress_lock)
            {
                var now = Environment.TickCount64;
                var changed = last_state != progress.State;
                if (!changed && now - last_tick < 50)
                {
                    return;
                }

                last_state = progress.State;
                last_tick = now;
                Dispatcher.UIThread.Post(() =>
                {
                    if (!accept_progress || token.IsCancellationRequested)
                    {
                        return;
                    }

                    item.Progress = Math.Min(99, CalculateDisplayProgress(progress));
                    item.StatusKey = progress.State switch
                    {
                        NcnnTaskState.Loading => "QueueLoading",
                        NcnnTaskState.Processing => "QueueProcessing",
                        NcnnTaskState.Saving => "QueueSaving",
                        NcnnTaskState.Paused => "QueuePaused",
                        _ => "QueueWaiting"
                    };
                    if (changed)
                    {
                        AppendLog(Text("QueueItemState", item.Name, item.Status));
                    }
                });
            }
        }
    }

    private bool CanStopItem(TaskItem item) => _waitingTasks.Contains(item) ||
        (_active_tasks.TryGetValue(item, out var cancellation) && !cancellation.IsCancellationRequested && !item.IsCompleted);

    [RelayCommand(CanExecute = nameof(CanCancelTask))]
    private async Task CancelTask()
    {
        if (!CanCancelTask)
        {
            return;
        }

        var selected = TaskList.Where(item => item.IsSelected && CanStopItem(item)).ToArray();
        var cancellations = new List<Task>();
        foreach (var item in selected)
        {
            if (_waitingTasks.Remove(item))
            {
                item.StatusKey = "QueueStopped";
            }
            else if (_active_tasks.TryGetValue(item, out var cancellation))
            {
                item.StatusKey = "QueueStopping";
                cancellations.Add(cancellation.CancelAsync());
            }
        }

        if (!TaskList.Any(CanStopItem))
        {
            _stop_requested = true;
            cancellations.Add(_current_task_cts.CancelAsync());
        }

        NotifyTaskControlStateChanged();
        AppendLog(Text("QueueSelectedStopRequested", selected.Length));
        await Task.WhenAll(cancellations);
    }

    public async Task StopProcessingAsync()
    {
        var running = _processingTask;
        if (IsProcessing && !_stop_requested)
        {
            _stop_requested = true;
            var cancellation = _current_task_cts;
            NotifyTaskControlStateChanged();
            AppendLog(Text("QueueStopRequested"));
            await cancellation.CancelAsync();
        }

        await running;
    }

    public void RefreshTaskLanguage()
    {
        foreach (var item in TaskList)
        {
            item.RefreshStatus();
        }
    }

    private static string FormatEngineError(Exception error)
    {
        return error.Data[NcnnImageProcessor.DiagnosticResourceKey] is string resourceKey
            ? Text(resourceKey, RuntimeInformation.ProcessArchitecture)
            : error.Message;
    }
}
