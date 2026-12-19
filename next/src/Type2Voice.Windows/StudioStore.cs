using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace Type2Voice.Windows;

public sealed partial class StudioStore : IDisposable
{
    private const int SampleRate = 24000;
    private const int MaxSamples = SampleRate * 60 * 10;
    private const int MaxStateBytes = 8 * 1024 * 1024;
    private readonly object gate = new();
    private readonly string audio;
    private readonly Database database;

    public StudioStore(string directory)
    {
        var root = Path.GetFullPath(directory);
        audio = Directory.CreateDirectory(Path.Combine(root, "audio")).FullName;
        database = new Database(Path.Combine(root, "studio.sqlite3"));
    }

    public string? ReadState()
    {
        lock (gate) return database.Query("SELECT json FROM state WHERE id=1").SingleOrDefault();
    }

    public void SaveState(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxStateBytes) throw new InvalidDataException("本地记录过大。");
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("本地记录须为 JSON 对象。");
        }
        catch (JsonException error) { throw new InvalidDataException("本地记录格式无效。", error); }
        lock (gate) database.Query("INSERT OR REPLACE INTO state(id,json) VALUES(1,?)", json);
    }

    private static string ContentId(float[] samples)
    {
        if (samples.Length is 0 or > MaxSamples) throw new InvalidDataException("音频为空或超过 10 分钟。");
        foreach (var sample in samples)
            if (!float.IsFinite(sample)) throw new InvalidDataException("音频采样值无效。");
        return Convert.ToHexStringLower(SHA256.HashData(MemoryMarshal.AsBytes(samples.AsSpan())));
    }

    private static bool IsId(string id) => id is { Length: 64 } && id.All(char.IsAsciiHexDigitLower);

    private static void ValidateId(string id)
    {
        if (!IsId(id)) throw new InvalidDataException("音频标识无效。");
    }

    private string AudioPath(string id)
    {
        ValidateId(id);
        return Path.Combine(audio, id + ".f32");
    }

    public string Put(float[] samples)
    {
        var id = ContentId(samples);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(database.IsClosed, this);
            var path = AudioPath(id);
            if (File.Exists(path))
            {
                using var file = File.OpenRead(path);
                if (file.Length == samples.Length * sizeof(float) &&
                    Convert.ToHexStringLower(SHA256.HashData(file)) == id && Size(id) == file.Length)
                    return id;
            }
            Publish(path, file => file.Write(MemoryMarshal.AsBytes(samples.AsSpan())));
            database.Query("INSERT OR REPLACE INTO clips(id,bytes) VALUES(?,?)",
                id, (samples.Length * sizeof(float)).ToString(CultureInfo.InvariantCulture));
            return id;
        }
    }

    public long Size(string id)
    {
        lock (gate)
        {
            var file = new FileInfo(AudioPath(id));
            var size = database.Query("SELECT bytes FROM clips WHERE id=?", id).SingleOrDefault();
            return file.Exists && long.TryParse(size, out var bytes) && file.Length == bytes ? bytes : 0;
        }
    }

    public float[] Read(string id)
    {
        lock (gate)
        {
            var bytes = Size(id);
            if (bytes == 0) throw new FileNotFoundException("本地音频不存在或不完整。");
            using var file = File.OpenRead(AudioPath(id));
            return ReadClip(file, bytes, id);
        }
    }

    private static float[] ReadClip(Stream input, long bytes, string id)
    {
        if (bytes is <= 0 or > MaxSamples * sizeof(float) || bytes % sizeof(float) != 0)
            throw new InvalidDataException("音频长度无效。");
        var samples = new float[bytes / sizeof(float)];
        input.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan()));
        if (input.ReadByte() != -1 || ContentId(samples) != id) throw new InvalidDataException("本地音频校验失败。");
        return samples;
    }

    /// <summary>Call after saving the complete set of history, favorite and pinned references.</summary>
    public void Collect(IEnumerable<string> retained)
    {
        var keep = retained.ToHashSet(StringComparer.Ordinal);
        foreach (var id in keep) ValidateId(id);
        lock (gate)
        {
            var expired = database.Query("SELECT id FROM clips").Where(id => !keep.Contains(id)).ToList();
            if (expired.Count > 0)
            {
                database.Transaction(() =>
                {
                    foreach (var id in expired) database.Query("DELETE FROM clips WHERE id=?", id);
                });
            }
            // A crash can leave unindexed files after Put or after committing the deletions above.
            foreach (var file in Directory.EnumerateFiles(audio, "*.f32"))
            {
                var id = Path.GetFileNameWithoutExtension(file);
                if (IsId(id) && !keep.Contains(id)) File.Delete(file);
            }
        }
    }

    public string Import(string file)
    {
        var info = new FileInfo(file);
        if (info.Extension.ToLowerInvariant() is not (".wav" or ".mp3") || info.Length is 0 or > 64 * 1024 * 1024)
            throw new InvalidDataException("请选择 64 MB 以内的 WAV 或 MP3 文件。");
        using var reader = new AudioFileReader(info.FullName);
        if (reader.WaveFormat.Channels is not (1 or 2) || reader.WaveFormat.SampleRate is < 8000 or > 384000)
            throw new InvalidDataException("请选择单声道或双声道音频。");
        ISampleProvider source = reader;
        if (reader.WaveFormat.Channels == 2) source = new StereoToMonoSampleProvider(source);
        if (reader.WaveFormat.SampleRate != SampleRate) source = new WdlResamplingSampleProvider(source, SampleRate);
        var samples = new List<float>();
        var buffer = new float[8192];
        int count;
        while ((count = source.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (samples.Count + count > MaxSamples) throw new InvalidDataException("音频超过 10 分钟。");
            samples.AddRange(buffer.AsSpan(0, count));
        }
        return Put(samples.ToArray());
    }

    public void Export(string id, string path)
    {
        var samples = Read(id);
        for (var i = 0; i < samples.Length; i++) samples[i] = Math.Clamp(samples[i], -1, 1);
        Publish(path, file =>
        {
            using var wave = new WaveFileWriter(file, new WaveFormat(SampleRate, 16, 1));
            wave.WriteSamples(samples, 0, samples.Length);
        });
    }

    private static void Publish(string path, Action<Stream> write)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write)) write(file);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    public void Dispose() { lock (gate) database.Dispose(); }
}
