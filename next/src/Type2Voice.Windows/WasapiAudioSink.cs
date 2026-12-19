using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Type2Voice.Core;

namespace Type2Voice.Windows;

/// <summary>A persistent shared-mode output; each generation gets fresh resampling state.</summary>
public sealed class WasapiAudioSink : IAudioSink
{
    private readonly object renderGate = new();
    private readonly GenerationAudioBuffer buffer = new(24000 * 2, 24000 * 80 / 1000, TimeSpan.FromSeconds(3));
    private readonly MMDevice device;
    private readonly WasapiOut output;
    private readonly WaveFormat outputFormat;
    private ISampleProvider pipeline;
    private Exception? failure;
    private long firstRenderedTimestamp;
    private bool disposed;
    private double volume = 1;
    public double Volume
    {
        get => Volatile.Read(ref volume);
        set
        {
            if (!double.IsFinite(value) || value is < 0 or > 2) throw new ArgumentOutOfRangeException(nameof(value));
            Volatile.Write(ref volume, value);
        }
    }
    public long FirstRenderedTimestamp => Interlocked.Read(ref firstRenderedTimestamp);
    public long Underruns => buffer.Underruns;
    public OutputDevice Device { get; }

    public WasapiAudioSink(string selector)
    {
        var selected = AudioDevices.Select(AudioDevices.Choices(), selector);
        using var enumerator = new MMDeviceEnumerator();
        device = enumerator.GetDevice(selected.Id);
        try
        {
            using var client = device.AudioClient;
            var format = client.MixFormat;
            Device = selected with { SampleRate = format.SampleRate, Channels = format.Channels };
        }
        catch { device.Dispose(); throw; }
        outputFormat = WaveFormat.CreateIeeeFloatWaveFormat(Device.SampleRate, Device.Channels);
        pipeline = CreatePipeline();
        output = new WasapiOut(device, AudioClientShareMode.Shared, useEventSync: true, latency: 20);
        try
        {
            output.PlaybackStopped += (_, e) => { if (e.Exception != null) Volatile.Write(ref failure, e.Exception); };
            output.Init(new RenderProvider(this).ToWaveProvider());
            output.Play();
        }
        catch { output.Dispose(); device.Dispose(); throw; }
    }

    public void Begin(long generation, AudioFormat format, bool cached)
    {
        CheckDevice();
        if (format != new AudioFormat(24000)) throw new InvalidDataException("The core output expects mono 24000Hz source audio.");
        lock (renderGate)
        {
            buffer.Begin(generation, cached);
            pipeline = CreatePipeline();
            Interlocked.Exchange(ref firstRenderedTimestamp, 0);
        }
    }
    public async ValueTask WriteAsync(long generation, ReadOnlyMemory<float> samples, CancellationToken token)
    {
        CheckDevice();
        await buffer.WriteAsync(generation, samples, token);
    }
    public async Task CompleteAsync(long generation, CancellationToken token)
    {
        buffer.Finish(generation);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            while (!buffer.IsDrained(generation))
            {
                CheckDevice(); await Task.Delay(5, deadline.Token);
            }
            // Include the final resampler block and the device's queued buffers.
            await Task.Delay(100, deadline.Token); CheckDevice();
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        { throw new TimeoutException("Audio device did not drain its bounded buffer."); }
    }
    public void Stop(long generation)
    {
        lock (renderGate)
        {
            buffer.Stop(generation);
            pipeline = CreatePipeline(); // Discard old resampler/filter history too.
        }
    }
    private ISampleProvider CreatePipeline()
    {
        ISampleProvider source = new BufferProvider(buffer);
        if (outputFormat.SampleRate != 24000) source = new WdlResamplingSampleProvider(source, outputFormat.SampleRate);
        if (outputFormat.Channels != 1)
        {
            var channels = new MultiplexingSampleProvider([source], outputFormat.Channels);
            for (var i = 0; i < outputFormat.Channels; i++) channels.ConnectInputToOutput(0, i);
            source = channels;
        }
        return source;
    }
    private void CheckDevice()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Volatile.Read(ref failure) is { } error) throw new IOException("Selected audio device failed or disconnected.", error);
        if (device.State != DeviceState.Active) throw new IOException("Selected audio device is no longer active.");
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        output.Stop(); output.Dispose(); device.Dispose();
    }
    private sealed class BufferProvider(GenerationAudioBuffer buffer) : ISampleProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(24000, 1);
        public int Read(float[] target, int offset, int count) { buffer.Read(target.AsSpan(offset, count)); return count; }
    }
    private sealed class RenderProvider(WasapiAudioSink owner) : ISampleProvider
    {
        public WaveFormat WaveFormat => owner.outputFormat;
        public int Read(float[] target, int offset, int count)
        {
            lock (owner.renderGate)
            {
                var read = owner.pipeline.Read(target, offset, count);
                AudioGain.Apply(target.AsSpan(offset, read), owner.Volume);
                if (owner.FirstRenderedTimestamp == 0)
                {
                    for (var i = offset; i < offset + read; i++)
                    {
                        if (Math.Abs(target[i]) < .0001f) continue;
                        Interlocked.CompareExchange(ref owner.firstRenderedTimestamp, Stopwatch.GetTimestamp(), 0); break;
                    }
                }
                return read;
            }
        }
    }
}
