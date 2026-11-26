using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using X.SuperResolution.ViewModels;

namespace X.SuperResolution.Services;

internal sealed class DesktopTray
(
    Application app,
    IClassicDesktopStyleApplicationLifetime desktop,
    Window window,
    MainWindowViewModel viewModel
)
{
    private readonly NativeMenuItem _open = new();
    private readonly NativeMenuItem _exit = new();
    private bool _exiting;
    private bool _readyToClose;

    public void Attach()
    {
        var icon = new TrayIcon
        {
            Icon = window.Icon,
            ToolTipText = "X.SuperResolution",
            Menu = new NativeMenu { Items = { _open, _exit } },
            IsVisible = true
        };
        icon.Clicked += Open;
        _open.Click += Open;
        _exit.Click += (_, _) => RequestExit();
        RefreshLabels();
        app.ResourcesChanged += OnResourcesChanged;
        TrayIcon.SetIcons(app, [icon]);
        desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        window.Closing += OnClosing;
        desktop.ShutdownRequested += (_, _) =>
        {
            // Windows sends this event during sign-out. Do not veto OS shutdown.
            _exiting = _readyToClose = true;
            _ = viewModel.StopProcessingAsync();
        };
        desktop.Exit += (_, _) => { app.ResourcesChanged -= OnResourcesChanged; };
    }

    private void OnResourcesChanged(object sender, ResourcesChangedEventArgs e)
    {
        RefreshLabels();
    }

    private void RefreshLabels()
    {
        if (app.TryGetResource("TrayOpenMainWindow", null, out var open))
        {
            _open.Header = open as string;
        }

        if (app.TryGetResource("TrayExit", null, out var exit))
        {
            _exit.Header = exit as string;
        }
    }

    private void Open(object sender, EventArgs e)
    {
        if (_exiting)
        {
            return;
        }

        if (!window.IsVisible)
        {
            window.Show();
        }

        if (window.WindowState == WindowState.Minimized)
        {
            window.WindowState = WindowState.Normal;
        }

        window.Activate();
    }

    private void OnClosing(object sender, WindowClosingEventArgs e)
    {
        if (_readyToClose || e.CloseReason == WindowCloseReason.OSShutdown)
        {
            return;
        }

        e.Cancel = true;
        if (!_exiting && viewModel.MinimizeToTrayOnClose && e.CloseReason == WindowCloseReason.WindowClosing)
        {
            window.Hide();
            return;
        }

        RequestExit();
    }

    private void RequestExit()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        window.IsEnabled = false;
        // Shutdown closes the window again. Unwind the initial Closing event first.
        Dispatcher.UIThread.Post(() => _ = ExitAsync());
    }

    private async Task ExitAsync()
    {
        try
        {
            await viewModel.StopProcessingAsync();
        }
        catch (Exception exception)
        {
            Trace.TraceError("{0}", exception);
        }
        finally
        {
            _readyToClose = true;
            desktop.Shutdown();
        }
    }
}