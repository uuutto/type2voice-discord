using NAudio.CoreAudioApi;

namespace Type2Voice.Windows;

public sealed record OutputDevice(string Id, string Name, int SampleRate, int Channels);

public static class AudioDevices
{
    public static IReadOnlyList<OutputDevice> List() => Enumerate(true);

    // Fetching MixFormat activates the driver. Do not wake every connected
    // Bluetooth headset just to show its name in the settings list.
    public static IReadOnlyList<OutputDevice> Choices() => Enumerate(false);

    private static IReadOnlyList<OutputDevice> Enumerate(bool includeFormat)
    {
        using var enumerator = new MMDeviceEnumerator();
        var result = new List<OutputDevice>();
        foreach (var device in enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
        {
            using (device)
            {
                try
                {
                    if (!includeFormat) { result.Add(new(device.ID, device.FriendlyName, 0, 0)); continue; }
                    using var client = device.AudioClient;
                    var format = client.MixFormat;
                    result.Add(new(device.ID, device.FriendlyName, format.SampleRate, format.Channels));
                }
                catch (System.Runtime.InteropServices.COMException) { /* Disappeared during enumeration. */ }
            }
        }
        return result;
    }
    public static OutputDevice Select(IReadOnlyList<OutputDevice> devices, string selector)
    {
        if (string.IsNullOrWhiteSpace(selector)) throw new InvalidOperationException("An explicit output device is required.");
        var exact = devices.FirstOrDefault(x => x.Id.Equals(selector, StringComparison.OrdinalIgnoreCase));
        if (exact != null) return exact;
        var matches = devices.Where(x => x.Name.Contains(selector, StringComparison.OrdinalIgnoreCase)).ToList();
        return matches.Count switch
        {
            1 => matches[0],
            0 => throw new InvalidOperationException("Requested audio output is unavailable; no fallback was selected. Run devices."),
            _ => throw new InvalidOperationException("Multiple output devices match; select an exact endpoint ID from devices.")
        };
    }
}
