using System.Text;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using X.SuperResolution.Services;
using X.SuperResolution.ViewModels;
using X.SuperResolution.Views;
using static X.SuperResolution.Services.LocalizationService;

namespace X.SuperResolution;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var vm = new MainWindowViewModel(new SettingsService());
            ApplyLanguage(vm.CurrentLang);
            ApplyTheme(vm.CurrentTheme);
            InterfaceFontService.Apply(this, vm.InterfaceFont);
            var window = new MainWindow { DataContext = vm };
            desktop.MainWindow = window;
            new DesktopTray(this, desktop, window, vm).Attach();
        }

        base.OnFrameworkInitializationCompleted();
    }

    public static void ApplyTheme(string theme)
    {
        if (Current is App app)
        {
            ThemeService.Apply(app, theme);
        }
    }
}