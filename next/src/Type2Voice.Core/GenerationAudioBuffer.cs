namespace Type2Voice.Core;

public sealed class GenerationAudioBuffer
{
    private readonly object gate = new();
    private readonly float[] samples;
    private readonly int prebufferSamples;
    private readonly TimeSpan stallTimeout;
    private readonly SemaphoreSlim space = new(0, 1);
    private long generation;
    private int head, count;
    private bool ready, finished;
    public long Underruns { get; private set; }

    public GenerationAudioBuffer(int capacitySamples, int prebufferSamples, TimeSpan? stallTimeout = null)
    {
        if (capacitySamples <= 0 || prebufferSamples < 0 || prebufferSamples > capacitySamples) throw new ArgumentOutOfRangeException(nameof(capacitySamples));
        samples = new float[capacitySamples]; this.prebufferSamples = prebufferSamples;
        this.stallTimeout = stallTimeout ?? Timeout.InfiniteTimeSpan;
        if (this.stallTimeout != Timeout.InfiniteTimeSpan && this.stallTimeout <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(stallTimeout));
    }

    public void Begin(long generation, bool cached)
    {
        lock (gate)
        {
            this.generation = generation; head = count = 0; ready = cached || prebufferSamples == 0; finished = false;
            Pulse();
        }
    }

    public async ValueTask WriteAsync(long generation, ReadOnlyMemory<float> input, CancellationToken token)
    {
        var offset = 0;
        while (offset < input.Length)
        {
            token.ThrowIfCancellationRequested();
            lock (gate)
            {
                CheckGeneration(generation);
                if (finished) throw new InvalidOperationException("Audio was already completed.");
                var length = Math.Min(input.Length - offset, samples.Length - count);
                for (var i = 0; i < length; i++) samples[(head + count + i) % samples.Length] = input.Span[offset + i];
                count += length; offset += length;
                if (count >= prebufferSamples) ready = true;
            }
            if (offset < input.Length && !await space.WaitAsync(stallTimeout, token))
                throw new TimeoutException("Audio consumer made no progress within the buffer deadline.");
        }
    }

    public void Read(Span<float> destination)
    {
        lock (gate)
        {
            destination.Clear();
            if (!ready && !finished) return;
            var length = Math.Min(destination.Length, count);
            for (var i = 0; i < length; i++) destination[i] = samples[(head + i) % samples.Length];
            head = (head + length) % samples.Length; count -= length;
            if (length > 0) Pulse();
            if (length < destination.Length && !finished && ready)
            {
                if (length > 0) Underruns++;
                ready = false;
            }
        }
    }

    public void Stop(long generation) => Begin(generation, cached: false);
    public void Finish(long generation) { lock (gate) { CheckGeneration(generation); finished = true; ready = true; } }
    public bool IsDrained(long generation) { lock (gate) { CheckGeneration(generation); return finished && count == 0; } }
    private void CheckGeneration(long value) { if (value != generation) throw new OperationCanceledException("Stale audio generation."); }
    private void Pulse() { if (space.CurrentCount == 0) space.Release(); }
}
