using System.Text.Json;

namespace X.SuperResolution.Services;

public sealed class SettingsService
{
    private readonly string _file;
    private AppSettings _lastSaved;

    public SettingsService()
    {
        _file = Path.Combine(AppContext.BaseDirectory, "settings.json");
        Current = _lastSaved = Load(_file);
    }

    public AppSettings Current { get; private set; }

    public void Save(AppSettings settings)
    {
        Current = settings;
        if (settings == _lastSaved)
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var temporary = _file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(settings, SettingsJsonContext.Default.AppSettings));
            File.Move(temporary, _file, true);
            _lastSaved = settings;
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private static AppSettings Load(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                return JsonSerializer.Deserialize(File.ReadAllText(file), SettingsJsonContext.Default.AppSettings) ?? new AppSettings();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // A missing, interrupted or incompatible preferences file can be recreated on the next edit.
        }

        return new AppSettings();
    }
}