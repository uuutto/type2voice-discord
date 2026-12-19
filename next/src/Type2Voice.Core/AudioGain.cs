namespace Type2Voice.Core;

public static class AudioGain
{
    public static void Apply(Span<float> samples, double volume)
    {
        if (!double.IsFinite(volume) || volume is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(volume));
        if (volume == 1) return;
        for (var i = 0; i < samples.Length; i++) samples[i] = (float)Math.Clamp(samples[i] * volume, -1, 1);
    }
}
