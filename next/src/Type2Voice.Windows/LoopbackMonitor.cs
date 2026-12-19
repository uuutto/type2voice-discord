using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace Type2Voice.Windows;

/// <summary>Measures the render endpoint's loopback, not Discord or a remote listener.</summary>
public sealed class LoopbackMonitor : IDisposable
{
    private readonly object gate = new();
    private readonly MMDevice device;
    private readonly WasapiLoopbackCapture capture;
    private TaskCompletionSource<long> first = NewSignal();
    private long lastNonSilent;
    private Exception? failure;
    public string Format => capture.WaveFormat.ToString();
    public long LastNonSilent { get { lock (gate) return lastNonSilent; } }
    private static TaskCompletionSource<long> NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    public LoopbackMonitor(string endpointId)
    {
        using var enumerator = new MMDeviceEnumerator();
        device = enumerator.GetDevice(endpointId);
        capture = new WasapiLoopbackCapture(device);
        capture.DataAvailable += (_, e) => OnData(e.Buffer, e.BytesRecorded);
        capture.RecordingStopped += (_, e) => { if (e.Exception != null) { lock (gate) { failure = e.Exception; first.TrySetException(e.Exception); } } };
        capture.StartRecording();
    }
    public void Reset()
    {
        lock (gate) { if (failure != null) throw new IOException("Loopback capture failed.", failure); first = NewSignal(); lastNonSilent = 0; }
    }
    public Task<long> WaitFirstAsync(TimeSpan timeout) { lock (gate) return first.Task.WaitAsync(timeout); }
    private void OnData(byte[] data, int length)
    {
        var bits = capture.WaveFormat.BitsPerSample;
        var format = capture.WaveFormat is WaveFormatExtensible ext ? ext.ToStandardWaveFormat() : capture.WaveFormat;
        for (var i = 0; i + bits / 8 <= length; i += bits / 8)
        {
            float value;
            if (format.Encoding == WaveFormatEncoding.IeeeFloat && bits == 32) value = BitConverter.ToSingle(data, i);
            else if (format.Encoding == WaveFormatEncoding.Pcm && bits == 16) value = BitConverter.ToInt16(data, i) / 32768f;
            else return;
            if (Math.Abs(value) < .002f) continue;
            var timestamp = Stopwatch.GetTimestamp();
            lock (gate) { lastNonSilent = timestamp; first.TrySetResult(timestamp); }
            return;
        }
    }
    public void Dispose() { capture.StopRecording(); capture.Dispose(); device.Dispose(); }
}
