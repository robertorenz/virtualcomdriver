using System.Text.Json;
using System.Text.Json.Serialization;

namespace VComDriver.Core.Model;

public sealed class AppConfig
{
    /// <summary>Optional path to setupc.exe (or its folder) when com0com is not in Program Files.</summary>
    public string? SetupcPath { get; set; }

    public bool MinimizeToTray { get; set; } = true;

    public List<RouteDefinition> Routes { get; set; } = new();
}

/// <summary>Loads and saves <see cref="AppConfig"/> as JSON in %ProgramData%\VComDriver.</summary>
public sealed class ConfigStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public ConfigStore(string? directory = null)
    {
        Directory = directory ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "VComDriver");
    }

    public string Directory { get; }
    public string FilePath => Path.Combine(Directory, "config.json");
    public string LogDirectory => Path.Combine(Directory, "logs");

    public AppConfig Load()
    {
        if (!File.Exists(FilePath))
        {
            return new AppConfig();
        }

        try
        {
            return JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), Options) ?? new AppConfig();
        }
        catch (JsonException)
        {
            // Keep the unreadable file for inspection and start clean.
            File.Copy(FilePath, FilePath + ".bad", overwrite: true);
            return new AppConfig();
        }
    }

    public void Save(AppConfig config)
    {
        System.IO.Directory.CreateDirectory(Directory);
        var temp = FilePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(config, Options));
        File.Move(temp, FilePath, overwrite: true);
    }
}
