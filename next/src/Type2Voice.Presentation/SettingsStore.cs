using System.Text.Json;

namespace Type2Voice.Presentation;

public sealed record SettingsLoadResult(DesktopSettings Settings, string? Warning = null);
public sealed class SettingsStore
{
    private readonly string file;
    private readonly SemaphoreSlim gate = new(1);
    private bool futureVersion;
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public SettingsStore(string directory) => file = Path.Combine(Path.GetFullPath(directory), "settings.json");

    public async Task<SettingsLoadResult> LoadAsync()
    {
        await gate.WaitAsync();
        try
        {
            if (!File.Exists(file)) return new(new());
            foreach (var candidate in new[] { file, file + ".bak" })
            {
                try
                {
                    var settings = await ReadAsync(candidate);
                    if (settings.SchemaVersion > 2)
                    {
                        futureVersion = true;
                        return new(new(), "设置来自更新版本，已保留原文件；请使用对应版本后再保存设置。");
                    }
                    settings.Validate();
                    return new(settings, candidate == file ? null : "设置文件损坏，已读取上次备份。");
                }
                catch (Exception error) when (error is IOException or JsonException or ArgumentException or UnauthorizedAccessException) { }
            }
            return new(new(), "无法读取设置，已使用默认值；原文件仍保留。");
        }
        finally { gate.Release(); }
    }
    private static async Task<DesktopSettings> ReadAsync(string path)
    {
        if (new FileInfo(path).Length > 512 * 1024) throw new InvalidDataException("设置文件过大。");
        var text = await File.ReadAllTextAsync(path);
        var settings = JsonSerializer.Deserialize<DesktopSettings>(text, JsonOptions) ?? throw new InvalidDataException("设置为空。");
        using var json = JsonDocument.Parse(text);
        var version = json.RootElement.TryGetProperty("schemaVersion", out var schema) ? schema.GetInt32() : 1;
        return version == 1 ? settings with { SchemaVersion = 2, Phrases = new DesktopSettings().Phrases, OutputLanguage = "Chinese" } : settings;
    }
    public async Task SaveAsync(DesktopSettings settings)
    {
        settings.Validate(); await gate.WaitAsync();
        var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            if (futureVersion) throw new InvalidOperationException("设置来自更新版本，当前版本不会覆盖该文件。");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(settings, JsonOptions));
            if (File.Exists(file))
            {
                try { (await ReadAsync(file)).Validate(); File.Copy(file, file + ".bak", overwrite: true); }
                catch (Exception error) when (error is IOException or JsonException or ArgumentException) { }
            }
            File.Move(temporary, file, overwrite: true);
        }
        finally
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (IOException) { }
            finally { gate.Release(); }
        }
    }
}
