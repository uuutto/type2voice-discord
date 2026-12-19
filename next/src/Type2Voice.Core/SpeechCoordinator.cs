using System.Diagnostics;

namespace Type2Voice.Core;

public sealed class SpeechCoordinator : IAsyncDisposable
{
    private readonly object gate = new();
    private readonly ITtsProvider provider;
    private readonly IAudioSink sink;
    private readonly PhraseCache cache;
    private readonly HashSet<Task> active = [];
    private CancellationTokenSource? current;
    private long generation;
    private bool disposed;

    public SpeechCoordinator(ITtsProvider provider, IAudioSink sink, PhraseCache cache)
    { this.provider = provider; this.sink = sink; this.cache = cache; }

    public Task<SpeechResult> SpeakAsync(SpeechRequest request, CancellationToken cancellationToken = default, IProgress<SpeechStage>? progress = null)
    {
        request.Validate();
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Invalidate();
            var id = generation;
            var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            current = cts;
            var task = Task.Run(() => RunAsync(id, request, cts.Token, progress), CancellationToken.None);
            active.Add(task);
            _ = task.ContinueWith(_ => { lock (gate) { active.Remove(task); if (ReferenceEquals(current, cts)) current = null; } cts.Dispose(); },
                CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return task;
        }
    }

    public async Task PrepareAsync(SpeechRequest request, CancellationToken cancellationToken = default)
    {
        request.Validate();
        lock (gate) ObjectDisposedException.ThrowIf(disposed, this);
        if (await cache.TryReadAsync(request, cancellationToken) != null) return;
        var chunks = new List<float[]>(); var total = 0;
        await foreach (var chunk in provider.SynthesizeAsync(request, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested(); ValidateChunk(chunk, request);
            total = checked(total + chunk.Samples.Length);
            if (total > PhraseCache.MaxEntrySamples) throw new InvalidDataException("Phrase exceeds the two-minute cache entry limit.");
            chunks.Add(chunk.Samples);
        }
        if (total == 0) throw new InvalidDataException("No audio to cache.");
        await cache.StoreAsync(request, Flatten(chunks, total), cancellationToken);
    }

    private async Task<SpeechResult> RunAsync(long id, SpeechRequest request, CancellationToken token, IProgress<SpeechStage>? progress)
    {
        var clock = Stopwatch.StartNew();
        try
        {
            progress?.Report(SpeechStage.Preparing);
            var cached = await cache.TryReadAsync(request, token);
            token.ThrowIfCancellationRequested();
            lock (gate)
            {
                CheckCurrent(id, token);
                sink.Begin(id, new(request.SampleRate), cached != null);
            }
            long total = 0; double first = 0;
            if (cached != null)
            {
                first = clock.Elapsed.TotalMilliseconds;
                progress?.Report(SpeechStage.Playing);
                await sink.WriteAsync(id, cached, token); total = cached.Length;
            }
            else
            {
                progress?.Report(request.TranslationProfile == null ? SpeechStage.Synthesizing : SpeechStage.Translating);
                var collected = new List<float[]>(); var canCache = true;
                await foreach (var chunk in provider.SynthesizeAsync(request, token))
                {
                    token.ThrowIfCancellationRequested();
                    lock (gate) CheckCurrent(id, token);
                    ValidateChunk(chunk, request);
                    if (total == 0) first = clock.Elapsed.TotalMilliseconds;
                    await sink.WriteAsync(id, chunk.Samples, token);
                    if (total == 0) progress?.Report(SpeechStage.Playing);
                    total += chunk.Samples.Length;
                    if (canCache && total <= PhraseCache.MaxEntrySamples) collected.Add(chunk.Samples);
                    else { canCache = false; collected.Clear(); }
                }
                token.ThrowIfCancellationRequested();
                if (total == 0) throw new InvalidDataException("Synthesis produced no audio.");
                // Publish only a fully completed upstream stream, never a cancelled one.
                if (canCache)
                {
                    lock (gate) CheckCurrent(id, token);
                    try { await cache.StoreAsync(request, Flatten(collected, (int)total), token); }
                    catch (IOException) { /* Optional cache failure must not truncate speech. */ }
                    catch (UnauthorizedAccessException) { }
                }
            }
            await sink.CompleteAsync(id, token);
            token.ThrowIfCancellationRequested();
            lock (gate) CheckCurrent(id, token);
            progress?.Report(SpeechStage.Completed);
            return new(cached != null, total, first, clock.Elapsed.TotalMilliseconds);
        }
        catch
        {
            lock (gate) { if (id == generation) sink.Stop(++generation); }
            throw;
        }
    }

    private static void ValidateChunk(PcmChunk chunk, SpeechRequest request)
    {
        if (chunk.Format.SampleRate != request.SampleRate || chunk.Format.Channels != 1 || chunk.Samples.Any(x => !float.IsFinite(x)))
            throw new InvalidDataException("Invalid or unexpected PCM format.");
    }
    private static float[] Flatten(List<float[]> chunks, int count)
    {
        var result = new float[count]; var offset = 0;
        foreach (var chunk in chunks) { chunk.CopyTo(result, offset); offset += chunk.Length; }
        return result;
    }
    private void CheckCurrent(long id, CancellationToken token)
    { token.ThrowIfCancellationRequested(); if (id != generation) throw new OperationCanceledException("Speech replaced by a newer request.", token); }

    private void Invalidate()
    {
        generation++;
        var previous = current; current = null;
        sink.Stop(generation);
        if (previous != null) _ = previous.CancelAsync();
    }
    public void Stop() { lock (gate) { if (!disposed) Invalidate(); } }

    public async ValueTask DisposeAsync()
    {
        Task[] pending;
        lock (gate) { if (disposed) return; Invalidate(); disposed = true; pending = active.ToArray(); }
        try { await Task.WhenAll(pending).WaitAsync(TimeSpan.FromSeconds(2)); }
        catch (Exception) { /* Observed during shutdown; late frames remain generation-gated. */ }
        sink.Dispose();
    }
}
