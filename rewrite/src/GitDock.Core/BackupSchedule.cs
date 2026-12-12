using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GitDock.Core;

/// <summary>The automatic backup settings (BAK-02; ps:4423-4465). Same JSON names as the PowerShell app.</summary>
public sealed class BackupSettings
{
    [JsonPropertyName("enabled")] public bool Enabled { get; set; }
    [JsonPropertyName("hours")] public int Hours { get; set; } = 24;

    /// <summary>When all projects were last backed up (ISO text); empty when never.</summary>
    [JsonPropertyName("lastRun")] public string LastRun { get; set; } = "";

    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    [JsonIgnore]
    public DateTime? LastRunTime
        => DateTime.TryParse(LastRun, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t)
            ? (t.Kind == DateTimeKind.Utc ? t.ToLocalTime() : t)
            : null;
}

/// <summary>
/// Reads and writes backup-settings.json and says when the next automatic backup is due. Never throws.
/// </summary>
public sealed class BackupSchedule(string file)
{
    /// <summary>The choices offered: every 1, 6, 12 or 24 hours.</summary>
    public static readonly IReadOnlyList<int> HoursChoices = [1, 6, 12, 24];

    /// <summary>The usual place: %LOCALAPPDATA%\GitDock\backup-settings.json.</summary>
    public static BackupSchedule Default()
        => new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitDock", "backup-settings.json"));

    /// <summary>Off and 24 hours when there is no file or it cannot be read; an unknown number of hours becomes 24.</summary>
    public BackupSettings Load()
    {
        BackupSettings s;
        try
        {
            s = File.Exists(file) ? JsonSerializer.Deserialize<BackupSettings>(File.ReadAllText(file)) ?? new() : new();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            s = new();
        }
        if (!HoursChoices.Contains(s.Hours)) s.Hours = 24;
        s.LastRun ??= "";
        return s;
    }

    /// <summary>Writes the settings. False when the file could not be written.</summary>
    public bool Save(BackupSettings settings)
    {
        try
        {
            if (Path.GetDirectoryName(file) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            var temp = file + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, file, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Notes that all projects were backed up at <paramref name="when"/>, keeping the other settings.</summary>
    public bool MarkRun(DateTime when)
    {
        var s = Load();
        s.LastRun = when.ToString("o", CultureInfo.InvariantCulture);
        return Save(s);
    }

    /// <summary>True when automatic backups are on and the last run is older than the chosen interval (or never happened).</summary>
    public static bool IsDue(BackupSettings s, DateTime now)
        => s.Enabled && (s.LastRunTime is not { } last || now - last >= TimeSpan.FromHours(s.Hours));

    /// <summary>The line under the switch (ps:4460).</summary>
    public static string NextText(BackupSettings s)
        => !s.Enabled
            ? "Automatic backups are off."
            : s.LastRunTime is { } last
                ? "Last run of all projects: " + last.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "."
                : "Will start within a minute (only while GitDock is open and you are signed in).";
}
