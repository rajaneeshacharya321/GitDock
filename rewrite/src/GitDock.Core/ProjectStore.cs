using System.Text.Json;
using System.Text.Json.Serialization;

namespace GitDock.Core;

/// <summary>What is remembered about one project (APP-02; ps:940-948). Field names match the PowerShell app.</summary>
public sealed class ProjectSettings
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("source")] public string Source { get; set; } = "";
    [JsonPropertyName("repo")] public string Repo { get; set; } = "";
    [JsonPropertyName("private")] public bool Private { get; set; } = true;
    [JsonPropertyName("msg")] public string Message { get; set; } = "";
    [JsonPropertyName("appName")] public string AppName { get; set; } = "";
    [JsonPropertyName("logo")] public string Logo { get; set; } = "";
    [JsonPropertyName("crop")] public bool Crop { get; set; }
    [JsonPropertyName("pre")] public string BeforeCommand { get; set; } = "";
    [JsonPropertyName("type")] public int Type { get; set; }
    [JsonPropertyName("wf")] public string Workflow { get; set; } = "build.yml";
    [JsonPropertyName("java")] public string Java { get; set; } = "17";
    [JsonPropertyName("gradle")] public string Gradle { get; set; } = "8.9";
    [JsonPropertyName("task")] public string GradleTask { get; set; } = "assembleDebug";
    [JsonPropertyName("release")] public bool Release { get; set; } = true;
    [JsonPropertyName("upload")] public bool Upload { get; set; } = true;
    [JsonPropertyName("build")] public bool Build { get; set; } = true;
    [JsonPropertyName("pull")] public bool Pull { get; set; } = true;
    [JsonPropertyName("open")] public bool Open { get; set; } = true;
    [JsonPropertyName("starter")] public bool Starter { get; set; } = true;
    [JsonPropertyName("account")] public string Account { get; set; } = "";

    /// <summary>Fields this version does not know; kept so nothing is lost on save.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>
/// The project list and the current project, in projects.json. The first time, the list is copied from the
/// PowerShell app's settings.json, which is only ever read. Never throws.
/// </summary>
public sealed class ProjectStore(string file, string? oldSettingsFile = null)
{
    private readonly List<ProjectSettings> _projects = [];

    public IReadOnlyList<ProjectSettings> Projects => _projects;

    public ProjectSettings? Current { get; private set; }

    /// <summary>The usual place: %LOCALAPPDATA%\GitDock.</summary>
    public static ProjectStore Default()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitDock");
        return new(Path.Combine(dir, "projects.json"), Path.Combine(dir, "settings.json"));
    }

    public void Load()
    {
        _projects.Clear();
        Current = null;
        var from = File.Exists(file) ? file : oldSettingsFile is not null && File.Exists(oldSettingsFile) ? oldSettingsFile : null;
        if (from is null) return;
        var importing = from != file;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(from));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("projects", out var list)) return;
            var items = list.ValueKind == JsonValueKind.Array ? list.EnumerateArray().ToList() : [list];
            foreach (var item in items)
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                try
                {
                    var p = item.Deserialize<ProjectSettings>();
                    if (p is null || p.Name is null || p.Source is null) continue;
                    if (importing && p.Name == "Pendrive Sync") continue;
                    _projects.Add(p);
                }
                catch (JsonException) { /* one damaged entry does not lose the rest */ }
            }
            var current = root.TryGetProperty("current", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
            Current = _projects.FirstOrDefault(p => p.Name == current) ?? _projects.FirstOrDefault();
        }
        catch (JsonException)
        {
            // Keep the unreadable file so the next save cannot destroy it.
            if (!importing) TryCopy(file, file + ".bad");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>Writes the list. False when the file could not be written.</summary>
    public bool Save()
    {
        try
        {
            if (Path.GetDirectoryName(file) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(new { current = Current?.Name ?? "", projects = _projects },
                new JsonSerializerOptions { WriteIndented = true });
            var temp = file + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, file, overwrite: true);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>
    /// The project for a folder or ZIP: the one already listed, or a new one named after it. It becomes current.
    /// </summary>
    public ProjectSettings Add(string source)
    {
        var project = Find(source);
        if (project is null)
        {
            var clean = Trim(source);
            var name = clean.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileNameWithoutExtension(clean)
                : Path.GetFileName(clean);
            project = new ProjectSettings { Name = UniqueName(name.Length > 0 ? name : clean), Source = clean };
            _projects.Add(project);
        }
        Current = project;
        return project;
    }

    public ProjectSettings? Find(string source)
    {
        var wanted = Trim(source);
        var how = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        return _projects.FirstOrDefault(p => string.Equals(Trim(p.Source), wanted, how));
    }

    public void Select(ProjectSettings? project)
    {
        if (project is null || _projects.Contains(project)) Current = project;
    }

    /// <summary>Takes a project off the list (its files stay). The next one becomes current.</summary>
    public void Remove(ProjectSettings project)
    {
        var at = _projects.IndexOf(project);
        if (at < 0) return;
        _projects.RemoveAt(at);
        if (Current == project) Current = _projects.Count == 0 ? null : _projects[Math.Min(at, _projects.Count - 1)];
    }

    private string UniqueName(string name)
    {
        var result = name;
        for (var k = 2; _projects.Any(p => p.Name == result); k++) result = $"{name} ({k})";
        return result;
    }

    private static string Trim(string path) => Path.TrimEndingDirectorySeparator((path ?? "").Trim());

    private static void TryCopy(string from, string to)
    {
        try { File.Copy(from, to, overwrite: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
