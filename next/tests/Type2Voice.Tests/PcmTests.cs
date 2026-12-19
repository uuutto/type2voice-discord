using Type2Voice.Core;

namespace Type2Voice.Tests;

public sealed class PcmTests
{
    [Fact]
    public void OddTransportBoundariesPreserveSamples()
    {
        var decoder = new Pcm16Decoder();
        Assert.Empty(decoder.Decode(new byte[] { 0 }));
        Assert.Equal(new float[] { -1, 0, .5f }, decoder.Decode(new byte[] { 128, 0, 0, 0, 64 }));
        decoder.Complete();
    }

    [Fact]
    public void TruncatedFinalSampleFails()
    {
        var decoder = new Pcm16Decoder(); decoder.Decode(new byte[] { 1 });
        Assert.Throws<InvalidDataException>(() => decoder.Complete());
    }
}
