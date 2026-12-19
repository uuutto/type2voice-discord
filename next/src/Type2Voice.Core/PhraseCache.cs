using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Type2Voice.Core;

public sealed class PhraseCache
{
    public const int MaxEntrySamples = 24000 * 120;
    private const int HeaderSize = 44;
    private readonly string directory;
    private readonly long maxBytes;
    private readonly SemaphoreSlim gate = new(1);

    public PhraseCache(string directory, long maxBytes = 200 * 1024 * 1024)
    {
        if (maxBytes <= HeaderSize) throw new ArgumentOutOfRangeException(nameof(maxBytes));
        this.directory = Path.GetFullPath(directory); this.maxBytes = maxBytes;
    }

    private string FileName(SpeechRequest request) => Path.Combine(directory,
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("pcm-f32-trim-v2:" + JsonSerializer.Serialize(request)))) + ".pcmcache");

    public async Task<float[]?> TryReadAsync(SpeechRequest request, CancellationToken cancellationToken)
    {
        request.Validate();
        await gate.WaitAsync(cancellationToken);
        try
        {
            var path = FileName(request);
            if (!File.Exists(path)) return null;
            var size = new FileInfo(path).Length;
            if (size < HeaderSize || size > Math.Min(maxBytes, HeaderSize + (long)MaxEntrySamples * 4)) return null;
            var data = await File.ReadAllBytesAsync(path, cancellationToken);
            if (!data.AsSpan(0, 8).SequenceEqual("T2VPCM01"u8)) return null;
            var count = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8));
            if (count <= 0 || count > MaxEntrySamples || data.Length != HeaderSize + (long)count * 4) return null;
            if (!SHA256.HashData(data.AsSpan(HeaderSize)).AsSpan().SequenceEqual(data.AsSpan(12, 32))) return null;
            var samples = new float[count];
            Buffer.BlockCopy(data, HeaderSize, samples, 0, count * 4);
            if (samples.Any(x => !float.IsFinite(x))) return null;
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow); // Last successful use for LRU.
            return samples;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        finally { gate.Release(); }
    }

    public async Task StoreAsync(SpeechRequest request, float[] samples, CancellationToken cancellationToken)
    {
        request.Validate(); cancellationToken.ThrowIfCancellationRequested();
        if (samples.Length == 0 || samples.Length > MaxEntrySamples || HeaderSize + (long)samples.Length * 4 > maxBytes) return;
        if (samples.Any(x => !float.IsFinite(x))) throw new InvalidDataException("Cannot cache invalid audio samples.");
        await gate.WaitAsync(cancellationToken);
        string? temporary = null;
        try
        {
            Directory.CreateDirectory(directory);
            var data = new byte[HeaderSize + samples.Length * 4];
            "T2VPCM01"u8.CopyTo(data);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), samples.Length);
            Buffer.BlockCopy(samples, 0, data, HeaderSize, samples.Length * 4);
            SHA256.HashData(data.AsSpan(HeaderSize)).CopyTo(data.AsSpan(12));
            var target = FileName(request);
            temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await File.WriteAllBytesAsync(temporary, data, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, target, overwrite: true);
            var files = new DirectoryInfo(directory).GetFiles("*.pcmcache").OrderBy(f => f.LastWriteTimeUtc).ToList();
            long total = files.Sum(f => f.Length);
            foreach (var file in files)
            {
                if (total <= maxBytes) break;
                var length = file.Length;
                file.Delete(); total -= length;
            }
        }
        finally
        {
            try
            {
                if (temporary != null && File.Exists(temporary)) File.Delete(temporary);
            }
            catch (IOException) { /* A locked orphan is not a valid cache entry. */ }
            catch (UnauthorizedAccessException) { }
            finally { gate.Release(); }
        }
    }
}
