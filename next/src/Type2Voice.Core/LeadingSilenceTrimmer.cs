namespace Type2Voice.Core;

public sealed class LeadingSilenceTrimmer
{
    private readonly int keepSamples;
    private int pendingZeros;
    private bool started;
    public LeadingSilenceTrimmer(int keepSamples = 120)
    {
        if (keepSamples < 0) throw new ArgumentOutOfRangeException(nameof(keepSamples));
        this.keepSamples = keepSamples;
    }
    public float[] Process(float[] samples)
    {
        if (started) return samples;
        var first = Array.FindIndex(samples, x => x != 0);
        if (first < 0) { pendingZeros = Math.Min(keepSamples, pendingZeros + samples.Length); return []; }
        var prefix = Math.Min(keepSamples, pendingZeros + first);
        var result = new float[prefix + samples.Length - first];
        samples.AsSpan(first).CopyTo(result.AsSpan(prefix));
        started = true; return result;
    }
}
