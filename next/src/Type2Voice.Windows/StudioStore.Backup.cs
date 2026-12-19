using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Type2Voice.Windows;

public sealed partial class StudioStore
{
    private const int MaxClips = 20000;
    private const long MaxAudioBytes = 2L * 1024 * 1024 * 1024;
    private sealed record Manifest(int Version, string StateHash, string[] Clips);

    // A logical snapshot excludes credentials, unrelated files and SQLite free pages.
    public void Backup(string zipPath, Func<string, HashSet<string>>? references = null)
    {
        lock (gate)
        {
            var snapshot = ReadState() ?? "null";
            var state = Encoding.UTF8.GetBytes(snapshot);
            var ids = references == null
                ? database.Query("SELECT id FROM clips ORDER BY id").ToArray()
                : references(snapshot).Order(StringComparer.Ordinal).ToArray();
            if (ids.Length > MaxClips) throw new InvalidDataException("备份的音频数量超过 20000 条。");
            var manifest = new Manifest(1, Convert.ToHexStringLower(SHA256.HashData(state)), ids);
            Publish(zipPath, file =>
            {
                using var zip = new ZipArchive(file, ZipArchiveMode.Create);
                using (var entry = zip.CreateEntry("manifest.json").Open()) JsonSerializer.Serialize(entry, manifest);
                using (var entry = zip.CreateEntry("state.json").Open()) entry.Write(state);
                long total = 0;
                foreach (var id in ids)
                {
                    var samples = Read(id);
                    total += samples.Length * sizeof(float);
                    if (total > MaxAudioBytes) throw new InvalidDataException("备份音频超过 2 GB。");
                    using var entry = zip.CreateEntry($"audio/{id}.f32", CompressionLevel.Fastest).Open();
                    entry.Write(MemoryMarshal.AsBytes(samples.AsSpan()));
                }
            });
        }
    }

    /// <summary>Restore into a fresh directory. Never open an imported database or extract ZIP paths.</summary>
    public static void Restore(string zipPath, string newDirectory)
    {
        var target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(newDirectory));
        if (Path.Exists(target)) throw new IOException("请恢复到尚不存在的新目录。");
        using var file = File.OpenRead(zipPath);
        if (file.Length > MaxAudioBytes + 32 * 1024 * 1024) throw new InvalidDataException("备份文件过大。");
        using var zip = new ZipArchive(file, ZipArchiveMode.Read);
        if (zip.Entries.Count is < 2 or > MaxClips + 2) throw new InvalidDataException("备份文件数量无效。");

        Manifest? manifest;
        try { manifest = JsonSerializer.Deserialize<Manifest>(ReadEntry(zip, "manifest.json", 2 * 1024 * 1024)); }
        catch (JsonException error) { throw new InvalidDataException("无法解析备份清单。", error); }
        if (manifest is not { Version: 1, Clips: not null } || manifest.Clips.Length + 2 != zip.Entries.Count ||
            manifest.Clips.Distinct(StringComparer.Ordinal).Count() != manifest.Clips.Length)
            throw new InvalidDataException("备份清单无效。");
        var state = ReadEntry(zip, "state.json", MaxStateBytes);
        if (Convert.ToHexStringLower(SHA256.HashData(state)) != manifest.StateHash)
            throw new InvalidDataException("备份记录校验失败。");

        // An exact entry count plus distinct, generated names rejects additional or duplicate entries.
        long total = 0;
        foreach (var id in manifest.Clips)
        {
            ValidateId(id);
            var entry = RequiredEntry(zip, $"audio/{id}.f32");
            total += entry.Length;
            if (entry.Length is <= 0 or > MaxSamples * sizeof(float) || total > MaxAudioBytes)
                throw new InvalidDataException("备份音频过大或为空。");
        }

        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var store = new StudioStore(temporary))
            {
                store.database.Transaction(() =>
                {
                    if (!state.AsSpan().SequenceEqual("null"u8)) store.SaveState(new UTF8Encoding(false, true).GetString(state));
                    foreach (var id in manifest.Clips)
                    {
                        var entry = RequiredEntry(zip, $"audio/{id}.f32");
                        using var stream = entry.Open();
                        store.Put(ReadClip(stream, entry.Length, id));
                    }
                });
            }
            Directory.Move(temporary, target);
        }
        catch
        {
            if (Directory.Exists(temporary)) Directory.Delete(temporary, recursive: true);
            throw;
        }
    }

    private static ZipArchiveEntry RequiredEntry(ZipArchive zip, string name) =>
        zip.GetEntry(name) ?? throw new InvalidDataException("备份缺少必要的文件。");

    private static byte[] ReadEntry(ZipArchive zip, string name, int limit)
    {
        var entry = RequiredEntry(zip, name);
        if (entry.Length <= 0 || entry.Length > limit) throw new InvalidDataException("备份记录大小无效。");
        using var input = entry.Open();
        var bytes = new byte[entry.Length];
        input.ReadExactly(bytes);
        if (input.ReadByte() != -1) throw new InvalidDataException("备份记录长度无效。");
        return bytes;
    }
}
