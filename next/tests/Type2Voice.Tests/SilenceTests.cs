using Type2Voice.Core;

namespace Type2Voice.Tests;

public sealed class SilenceTests
{
    [Fact]
    public void LeadingDigitalSilenceIsBoundedButInternalPausesAreUntouched()
    {
        var trim = new LeadingSilenceTrimmer(keepSamples: 2);
        Assert.Empty(trim.Process(new float[1000]));
        Assert.Equal(new float[] { 0, 0, .000030517578125f, 0, .5f }, trim.Process(new float[] { 0, .000030517578125f, 0, .5f }));
        Assert.Equal(new float[] { 0, 0, .2f }, trim.Process(new float[] { 0, 0, .2f }));
    }
    [Fact]
    public async Task ProviderDoesNotEmitLargeLeadingSilenceAsPlayableAudio()
    {
        var connection = new ScriptedConnection("{\"event\":\"connected_success\"}", "{\"event\":\"task_started\"}",
            "{\"event\":\"task_continued\",\"data\":{\"audio\":\"" + new string('0', 24000) + "\"}}",
            "{\"event\":\"task_continued\",\"data\":{\"audio\":\"0080\"}}", "{\"event\":\"task_finished\"}");
        var samples = new List<float>();
        await foreach (var chunk in new MiniMaxProvider(() => connection).SynthesizeAsync(new("hi", "v"), default)) samples.AddRange(chunk.Samples);
        Assert.Equal(121, samples.Count);
        Assert.Equal(-1, samples[^1]);
    }
}
