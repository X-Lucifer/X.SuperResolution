using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using X.SuperResolution.Model;
using static X.SuperResolution.Services.LocalizationService;

namespace X.SuperResolution.ViewModels;

public partial class MainWindowViewModel
{
    private readonly HashSet<TaskItem> _queuedTasks = [];
    private bool _changingSelection;

    public bool HasSelectedTasks => TaskList.Any(task => task.IsSelected);

    public bool AllTasksSelected
    {
        get => HasTasks && TaskList.All(task => task.IsSelected);
        set => SetTaskSelection(value);
    }

    public string TaskSelectionCount => $"{TaskList.Count(task => task.IsSelected):N0} / {TaskList.Count:N0}";

    private bool CanRestartSelectedTasks => !IsProcessing && HasSelectedTasks;

    private bool CanRemoveSelectedTasks => TaskList.Any(task => task.IsSelected && !_active_tasks.ContainsKey(task));

    partial void OnTaskListChanged(ObservableCollection<TaskItem> oldValue, ObservableCollection<TaskItem> newValue)
    {
        oldValue.CollectionChanged -= OnQueueCollectionChanged;
        newValue.CollectionChanged += OnQueueCollectionChanged;
        RebindQueueItems();
        NotifyTaskControlStateChanged();
    }

    private void OnQueueCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            RebindQueueItems();
        }
        else if (e.Action != NotifyCollectionChangedAction.Move)
        {
            if (e.OldItems != null)
            {
                foreach (TaskItem item in e.OldItems)
                {
                    item.PropertyChanged -= OnQueueItemChanged;
                    _queuedTasks.Remove(item);
                }
            }

            if (e.NewItems != null)
            {
                foreach (TaskItem item in e.NewItems)
                {
                    TrackQueueItem(item);
                }
            }
        }

        NotifyTaskControlStateChanged();
    }

    private void RebindQueueItems()
    {
        foreach (var item in _queuedTasks)
        {
            item.PropertyChanged -= OnQueueItemChanged;
        }

        _queuedTasks.Clear();
        foreach (var item in TaskList)
        {
            TrackQueueItem(item);
        }
    }

    private void TrackQueueItem(TaskItem item)
    {
        if (_queuedTasks.Add(item))
        {
            item.PropertyChanged += OnQueueItemChanged;
        }
    }

    private void OnQueueItemChanged(object sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(TaskItem.IsSelected) && !_changingSelection)
        {
            NotifyTaskSelectionChanged();
        }
    }

    private void NotifyTaskSelectionChanged()
    {
        OnPropertyChanged(nameof(HasSelectedTasks));
        OnPropertyChanged(nameof(AllTasksSelected));
        OnPropertyChanged(nameof(TaskSelectionCount));
        OnPropertyChanged(nameof(CanStartTask));
        OnPropertyChanged(nameof(CanCancelTask));
        OnPropertyChanged(nameof(CanClearTask));
        StartTaskCommand.NotifyCanExecuteChanged();
        CancelTaskCommand.NotifyCanExecuteChanged();
        ClearTaskCommand.NotifyCanExecuteChanged();
        RemoveSelectedTasksCommand.NotifyCanExecuteChanged();
        RestartSelectedTasksCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(HasTasks))]
    private void SelectAllTasks() => AllTasksSelected = true;

    [RelayCommand(CanExecute = nameof(HasTasks))]
    private void InvertTaskSelection() => SetTaskSelection(null);

    private void SetTaskSelection(bool? selected)
    {
        _changingSelection = true;
        try
        {
            foreach (var item in TaskList)
            {
                item.IsSelected = selected ?? !item.IsSelected;
            }
        }
        finally
        {
            _changingSelection = false;
            NotifyTaskSelectionChanged();
        }
    }

    [RelayCommand(CanExecute = nameof(CanRemoveSelectedTasks))]
    private void RemoveSelectedTasks()
    {
        if (CanClearTask)
        {
            ClearTask();
            return;
        }

        var remaining = new ObservableCollection<TaskItem>(TaskList.Where(item => !item.IsSelected || _active_tasks.ContainsKey(item)));
        var removed = TaskList.Count - remaining.Count;
        if (removed > 0)
        {
            TaskList = remaining;
            AppendLog(Text("QueueRemovedCount", removed));
        }
    }
}
