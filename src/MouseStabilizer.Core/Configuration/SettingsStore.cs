using System.Text.Json;
using MouseStabilizer.Core.Models;

namespace MouseStabilizer.Core.Configuration;

public sealed class SettingsStore
{
    private readonly string _filePath;

    public SettingsStore(string? filePath = null)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MouseStabilizer");
        Directory.CreateDirectory(directory);
        _filePath = filePath ?? Path.Combine(directory, "settings.json");
    }

    public MotionSettings Load()
    {
        if (!File.Exists(_filePath))
            return new MotionSettings();

        using var stream = File.OpenRead(_filePath);
        return JsonSerializer.Deserialize<MotionSettings>(stream, CreateOptions()) ?? new MotionSettings();
    }

    public void Save(MotionSettings settings)
    {
        var temporaryPath = _filePath + ".tmp";
        using (var stream = File.Create(temporaryPath))
        {
            JsonSerializer.Serialize(stream, settings, CreateOptions());
        }
        File.Move(temporaryPath, _filePath, true);
    }

    public void Reset() => Save(new MotionSettings());

    private static JsonSerializerOptions CreateOptions() => new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };
}
