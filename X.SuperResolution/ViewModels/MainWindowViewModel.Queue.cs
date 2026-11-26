using Avalonia.Threading;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Input;
using X.SuperResolution.Engine;
using X.SuperResolution.Model;
using static X.SuperResolution.Services.LocalizationService;

namespace X.SuperResolution.ViewModels;

public partial class MainWindowViewModel
{
    // The dispatcher owns the queue, output reservations and observable row state.
    private readonly HashSet<TaskItem> _active_tasks = [];
    private IReadOnlyList<TaskItem> _batch_items = [];

    [RelayCommand(CanExecute = nameof(CanStartTask))]
    private async Task StartTask(CancellationToken token)
    {
        if (!CanStartTask)
        {
            return;
        }

        var settings = CreateProcessingSettings();
        var pending = TaskList.Where(task => !IsTaskCompleted(task)).OrderBy(task => task.FileSize).ToArray();
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        _current_task_cts = cancellation;
        _batch_items = pending;
        _stop_requested = false;
        IsProcessing = true;
        NotifyTaskControlStateChanged();

        NcnnImageProcessor processor = null;
        var batch_started = false;
        var completed = 0;
        try
        {
            if (!ValidateProcessingSettings(settings))
            {
                return;
            }

            var output_paths = ReserveOutputPaths(pending, settings);
            foreach (var item in pending)
            {
                item.ResetTiming();
                item.Progress = 0;
                item.StatusKey = "QueueWaiting";
            }

            StartBatchTiming(DateTime.Now);
            batch_started = true;
            AppendLog(Text("QueueStart"));
            processor = await Task.Run(() => new NcnnImageProcessor(), cancellation.Token);
            var version = await Task.Run(NcnnImageProcessor.GetVersion, cancellation.Token);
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
                while (!cancellation.IsCancellationRequested && waiting.TryDequeue(out var item))
                {
                    // Users can remove waiting rows and add images for the next batch.
                    if (!TaskList.Contains(item))
                    {
                        continue;
                    }

                    if (await ProcessItemAsync(processor, item, output_paths[item], settings, cancellation.Token))
                    {
                        completed++;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            // Cancellation during native initialization has no active image.
        }
        catch (Exception ex)
        {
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
                if (cancellation.IsCancellationRequested)
                {
                    foreach (var item in pending.Where(item => item.StatusKey is "QueueWaiting" or "QueueStopping"))
                    {
                        item.StatusKey = _stop_requested ? "QueueStopped" : "QueueCancelled";
                    }
                }

                _current_task_cts = null;
                _batch_items = [];
                IsProcessing = false;
                if (batch_started)
                {
                    StopBatchTiming(DateTime.Now);
                    AppendLog(Text("QueueSummary", completed, pending.Length, settings.OutputDirectory));
                }

                NotifyTaskControlStateChanged();
            }
        }
    }

    private Dictionary<TaskItem, string> ReserveOutputPaths(IEnumerable<TaskItem> pending, ProcessingSettings settings)
    {
        // Never overwrite a batch input. Reserve final names in queue order so the
        // same input names get stable output names regardless of worker completion.
        var reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in TaskList)
        {
            reserved.Add(Path.GetFullPath(item.Path));
            if (item.CompletedOutputPath != null)
            {
                reserved.Add(item.CompletedOutputPath);
            }
        }

        var paths = new Dictionary<TaskItem, string>();
        foreach (var item in pending)
        {
            var stem = Path.GetFileNameWithoutExtension(item.Path) + settings.OutputSuffix;
            var file_name = $"{stem}.{settings.OutputFormat}";
            var path = Path.Combine(settings.OutputDirectory, file_name);
            for (var index = 2; !reserved.Add(path); index++)
            {
                path = Path.Combine(settings.OutputDirectory, $"{stem}_{index}.{settings.OutputFormat}");
            }

            paths.Add(item, path);
        }

        return paths;
    }

    private async Task<bool> ProcessItemAsync(NcnnImageProcessor processor, TaskItem item, string output_path,
        ProcessingSettings settings, CancellationToken token)
    {
        _active_tasks.Add(item);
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
            await Task.Run(() => File.Move(temporary_path, output_path, true), token);
            published = true;
            item.CompletedOutputPath = output_path;
            item.Progress = 100;
            item.StatusKey = "QueueCompleted";
            AppendLog(Text("QueueItemCompleted", item.Name, output_path));
            return true;
        }
        catch (OperationCanceledException)
        {
            item.StatusKey = _stop_requested ? "QueueStopped" : "QueueCancelled";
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
            item.StopTiming(DateTime.Now);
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

    [RelayCommand(CanExecute = nameof(CanCancelTask))]
    private async Task CancelTask()
    {
        if (!CanCancelTask)
        {
            return;
        }

        _stop_requested = true;
        foreach (var item in _batch_items)
        {
            if (_active_tasks.Contains(item) && !IsTaskCompleted(item))
            {
                item.StatusKey = "QueueStopping";
            }
            else if (item.StatusKey == "QueueWaiting")
            {
                item.StatusKey = "QueueStopped";
            }
        }

        NotifyTaskControlStateChanged();
        AppendLog(Text("QueueStopRequested"));
        await _current_task_cts.CancelAsync();
    }

    public async Task StopProcessingAsync()
    {
        var running = StartTaskCommand.ExecutionTask;
        if (CanCancelTask)
        {
            await CancelTask();
        }

        if (running != null)
        {
            await running;
        }
    }

    public void RefreshTaskLanguage()
    {
        foreach (var item in TaskList)
        {
            item.RefreshStatus();
        }
    }

    private static bool IsTaskCompleted(TaskItem task)
    {
        return task.StatusKey == "QueueCompleted";
    }

    private static string FormatEngineError(Exception error)
    {
        return error.Data[NcnnImageProcessor.DiagnosticResourceKey] is string resourceKey
            ? Text(resourceKey, RuntimeInformation.ProcessArchitecture)
            : error.Message;
    }
}