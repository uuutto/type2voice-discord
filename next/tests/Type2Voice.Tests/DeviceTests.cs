using Type2Voice.Windows;

namespace Type2Voice.Tests;

public sealed class DeviceTests
{
    private static readonly OutputDevice[] devices = [new("id1", "CABLE Input", 48000, 2), new("id2", "Speakers", 44100, 2), new("id3", "CABLE Input secondary", 48000, 2)];
    [Fact]
    public void MissingTargetNeverFallsBackToSpeakers() => Assert.Throws<InvalidOperationException>(() => AudioDevices.Select(devices, "Missing cable"));
    [Fact]
    public void AmbiguousNameRequiresExplicitSelection() => Assert.Throws<InvalidOperationException>(() => AudioDevices.Select(devices, "CABLE"));
    [Fact]
    public void StableEndpointIdSelectsExactDevice() => Assert.Equal("id3", AudioDevices.Select(devices, "id3").Id);
}
