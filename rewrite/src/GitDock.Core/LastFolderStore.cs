using System.Text.Json;

namespace GitDock.Core;

/// <summary>
/// Remembers the project folder that was open last, in a small settings file in the GitDock data folder.
/// Never throws: a missing or damaged file just means "nothing remembered".
/// </summary>
public sealed class LastFolderStore
{
    private readonly string _file;

    public LastFolderStore(string file) => _file = file;

    /// <summary>The usual place: %LOCALAPPDATA%\GitDock\app-settings.json (the same folder the PowerShell app uses).</summary>
    public static LastFolderStore Default() => new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitDock", "app-settings.json"));

    /// <summary>The remembered folder, or null when none is saved or it no longer exists.</summary>
    public string? Load()
    {
        try
        {
            if (!File.Exists(_file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(_file));
            if (!doc.RootElement.TryGetProperty("lastFolder", out var v) || v.ValueKind != JsonValueKind.String) return null;
            var folder = v.GetString();
            return !string.IsNullOrWhiteSpace(folder) && Directory.Exists(folder) ? folder : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Saves the folder; other settings in the file are kept. Failures are ignored.</summary>
    public void Save(string folder)
    {
        try
        {
            var dir = Path.GetDirectoryName(_file);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var values = new Dictionary<string, JsonElement>();
            if (File.Exists(_file))
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(_file));
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                        foreach (var p in doc.RootElement.EnumerateObject()) values[p.Name] = p.Value.Clone();
                }
                catch (JsonException) { /* damaged file: start again */ }
            }
            values["lastFolder"] = JsonSerializer.SerializeToElement(folder);
            File.WriteAllText(_file, JsonSerializer.Serialize(values, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception) { /* remembering is a convenience, never an error */ }
    }
}
