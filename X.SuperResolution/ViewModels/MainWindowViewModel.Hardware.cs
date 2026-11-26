using X.SuperResolution.Services;

namespace X.SuperResolution.ViewModels;

public partial class MainWindowViewModel
{
    private HardwareSnapshot _hardware = new();
    private Task _hardwareLoad;

    public HardwareSnapshot Hardware
    {
        get => _hardware;
        private set => SetProperty(ref _hardware, value);
    }

    internal Task LoadHardwareAsync()
    {
        return _hardwareLoad ??= ReadHardwareAsync();
    }

    private async Task ReadHardwareAsync()
    {
        Hardware = await Task.Run(HardwareSnapshot.Read);
        SetGpuOptions(Hardware.Gpus);
    }
}