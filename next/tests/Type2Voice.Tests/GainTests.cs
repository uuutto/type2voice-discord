using Type2Voice.Core;
namespace Type2Voice.Tests;
public sealed class GainTests
{
    [Fact]
    public void LocalGainMutesScalesAndClampsWithoutChangingSourceAudio()
    {
        float[] cached = [-.8f, .4f, .9f]; var output = cached.ToArray();
        AudioGain.Apply(output, 0); Assert.Equal(new float[] { 0, 0, 0 }, output);
        output = cached.ToArray(); AudioGain.Apply(output, .5); Assert.Equal(new float[] { -.4f, .2f, .45f }, output);
        output = cached.ToArray(); AudioGain.Apply(output, 1.5); Assert.Equal(new float[] { -1, .6f, 1 }, output);
        Assert.Equal(new float[] { -.8f, .4f, .9f }, cached);
    }
    [Fact]
    public void InvalidGainFailsExplicitly() => Assert.Throws<ArgumentOutOfRangeException>(() => AudioGain.Apply(new float[1], double.NaN));
}
