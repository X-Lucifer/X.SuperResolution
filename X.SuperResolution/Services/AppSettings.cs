using System.Text.Json.Serialization;

namespace X.SuperResolution.Services;

public sealed record AppSettings
{
    public string Language { get; set; } = "zh-CN";
    public string Theme { get; set; } = ThemeService.DefaultId;
    public string InterfaceFont { get; set; } = string.Empty;
    public string OutputDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "output");
    public string OutputFormat { get; set; } = "png";
    public string OutputSuffix { get; set; } = "_out";
    public bool OverwriteExistingFiles { get; set; }
    private string _defaultEngine;

    public string DefaultEngine
    {
        get => _defaultEngine ?? "Waifu2x";
        set => _defaultEngine = value;
    }

    // Read older settings without writing the model back. An explicit engine wins in either JSON key order.
    [JsonPropertyName("DefaultModel")]
    public string LegacyDefaultModel
    {
        set => _defaultEngine ??= value switch
        {
            "models-srmd" => "SRMD",
            "realesr-animevideov3" or "realesrgan-x4plus" or "realesrgan-x4plus-anime" or "realesrnet-x4plus" => "Real-ESRGAN",
            _ => "Waifu2x"
        };
    }

    public int MaxConcurrentTasks { get; set; } = 1;
    public bool MinimizeToTrayOnClose { get; set; }
    public int GpuIndex { get; set; }
    public string ThreadCount { get; set; } = "1:2:2";

    public static bool IsValidOutputSuffix(string value)
    {
        return value != null && value.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(AppSettings))]
internal partial class SettingsJsonContext : JsonSerializerContext;
