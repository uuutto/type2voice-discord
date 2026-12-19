using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Type2Voice.Core;
using Type2Voice.Windows;

Console.OutputEncoding = Encoding.UTF8;
return await Host.RunAsync(args);

internal static class Host
{
    public static async Task<int> RunAsync(string[] args)
    {
        try
        {
            if (args.Length == 0 || args[0] is "help" or "--help") { Usage(); return 0; }
            var command = args[0]; var options = Parse(args.Skip(1).ToArray());
            if (command == "devices") { Console.WriteLine(JsonSerializer.Serialize(AudioDevices.List(), new JsonSerializerOptions { WriteIndented = true })); return 0; }
            if (command is not ("speak" or "prepare" or "interactive" or "probe" or "hardware-check")) throw new ArgumentException("Unknown command. Use help.");
            var request = new SpeechRequest(Get(options, "text", "你好，核心链路测试。"), Get(options, "voice", "Chinese (Mandarin)_Crisp_Girl"),
                Get(options, "model", "speech-2.8-turbo"), double.Parse(Get(options, "speed", "1"), CultureInfo.InvariantCulture),
                int.Parse(Get(options, "pitch", "0"), CultureInfo.InvariantCulture), Get(options, "language", "Chinese"),
                Get(options, "endpoint", "wss://api.minimaxi.com/ws/v1/t2a_v2"));
            request.Validate();
            var key = ReadKey(options);
            var provider = new CountingProvider(new MiniMaxProvider(key));
            var cache = new PhraseCache(Get(options, "cache", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Type2Voice", "cache-v1")));
            using var shutdown = new CancellationTokenSource();
            ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; shutdown.Cancel(); };
            Console.CancelKeyPress += handler;
            try
            {
                if (command == "prepare")
                {
                    await using var prep = new SpeechCoordinator(provider, new DiscardSink(), cache);
                    await prep.PrepareAsync(request, shutdown.Token); Console.WriteLine("Phrase prepared; subsequent playback can work offline."); return 0;
                }
                var selector = Get(options, "device", "CABLE Input");
                var sink = new WasapiAudioSink(selector);
                Console.WriteLine($"Output: {sink.Device.Name} ({sink.Device.SampleRate} Hz, {sink.Device.Channels} ch)");
                if (command == "hardware-check") return await HardwareCheckAsync(sink, cache, request, shutdown.Token);
                if (command == "probe") return await ProbeAsync(provider, sink, cache, request, shutdown.Token);
                await using var coordinator = new SpeechCoordinator(provider, sink, cache);
                if (command == "speak")
                {
                    var start = Stopwatch.GetTimestamp(); var result = await coordinator.SpeakAsync(request, shutdown.Token);
                    PrintResult(result, sink, start); return 0;
                }
                Console.WriteLine("输入后 Enter 播报；新句打断旧句。/stop 停止；/prepare 文本 缓存；/quit 退出。");
                var reports = new List<Task>();
                using var registration = shutdown.Token.Register(coordinator.Stop);
                while (!shutdown.IsCancellationRequested)
                {
                    var line = await Console.In.ReadLineAsync(shutdown.Token);
                    if (line == null || line == "/quit") break;
                    if (line == "/stop") { coordinator.Stop(); Console.WriteLine("Stopped."); continue; }
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    if (line.StartsWith("/prepare ", StringComparison.Ordinal))
                    {
                        await coordinator.PrepareAsync(request with { Text = line[9..] }, shutdown.Token); Console.WriteLine("Prepared."); continue;
                    }
                    var start = Stopwatch.GetTimestamp();
                    var speech = coordinator.SpeakAsync(request with { Text = line }, shutdown.Token);
                    reports.RemoveAll(t => t.IsCompleted);
                    reports.Add(ReportAsync(speech, sink, start));
                }
                coordinator.Stop(); await Task.WhenAll(reports); return 0;
            }
            finally { Console.CancelKeyPress -= handler; }
        }
        catch (OperationCanceledException) { Console.Error.WriteLine("Cancelled."); return 2; }
        catch (Exception error)
        {
            // Do not print raw network responses, headers, keys, or full text.
            Console.Error.WriteLine($"{error.GetType().Name}: {error.Message}"); return 1;
        }
    }

    private static async Task ReportAsync(Task<SpeechResult> task, WasapiAudioSink sink, long start)
    {
        try { PrintResult(await task, sink, start); }
        catch (OperationCanceledException) { Console.WriteLine("Previous speech cancelled."); }
        catch (Exception error) { Console.Error.WriteLine($"Speech failed: {error.GetType().Name}: {error.Message}"); }
    }

    private static void PrintResult(SpeechResult result, WasapiAudioSink sink, long start)
    {
        var rendered = sink.FirstRenderedTimestamp;
        Console.WriteLine(JsonSerializer.Serialize(new
        {
            result.CacheHit, result.Samples, FirstPcmMs = Math.Round(result.FirstAudioMs, 1),
            FirstRenderCallbackMs = rendered == 0 ? (double?)null : Math.Round(Stopwatch.GetElapsedTime(start, rendered).TotalMilliseconds, 1),
            TotalMs = Math.Round(result.TotalMs, 1), sink.Underruns
        }));
    }

    private static async Task<int> ProbeAsync(CountingProvider provider, WasapiAudioSink sink, PhraseCache cache, SpeechRequest request, CancellationToken token)
    {
        var endpoint = sink.Device.Id;
        using var monitor = new LoopbackMonitor(endpoint);
        await Task.Delay(250, token);
        Console.WriteLine("Loopback format: " + monitor.Format);
        var latencies = new List<double>();
        await using (var coordinator = new SpeechCoordinator(provider, sink, cache))
        {
            for (var trial = 0; trial < 6; trial++)
            {
                monitor.Reset(); var start = Stopwatch.GetTimestamp(); var framesBefore = provider.Frames;
                var speech = coordinator.SpeakAsync(request, token);
                // Await either success or failure too, so authentication errors do not become capture timeouts.
                var detection = monitor.WaitFirstAsync(TimeSpan.FromSeconds(15));
                var first = await Task.WhenAny(speech, detection);
                if (first == speech) await speech;
                var capturedAt = await detection;
                var result = await speech;
                var latency = Stopwatch.GetElapsedTime(start, capturedAt).TotalMilliseconds;
                Console.WriteLine($"trial={trial} cache={result.CacheHit} frames={provider.Frames - framesBefore} first_pcm_ms={result.FirstAudioMs:F1} loopback_ms={latency:F1}");
                if (result.CacheHit) latencies.Add(latency);
                if (trial > 0 && !result.CacheHit) throw new InvalidOperationException("Cache replay unexpectedly used the network.");
                await Task.Delay(150, token);
            }
            Console.WriteLine($"cached_trials={latencies.Count} cached_loopback_p95_ms={Percentile95(latencies):F1} underruns={sink.Underruns}");
            if (Percentile95(latencies) > 100) throw new InvalidOperationException("Cached playback exceeded the 100ms engineering target.");
        }
        // Use synthetic audio to test the real output stop path without more paid requests.
        using var toneSink = new WasapiAudioSink(endpoint);
        await using var tone = new SpeechCoordinator(new ToneProvider(), toneSink, cache);
        monitor.Reset();
        var playing = tone.SpeakAsync(request with { Text = "__probe_tone__" }, token);
        await monitor.WaitFirstAsync(TimeSpan.FromSeconds(3));
        await Task.Delay(200, token);
        var stoppedAt = Stopwatch.GetTimestamp(); tone.Stop();
        try { await playing.WaitAsync(TimeSpan.FromSeconds(2), token); throw new InvalidOperationException("Tone was not cancelled."); }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
        await Task.Delay(500, token);
        var last = monitor.LastNonSilent;
        var residual = Math.Max(0, Stopwatch.GetElapsedTime(stoppedAt, last).TotalMilliseconds);
        await Task.Delay(300, token);
        if (monitor.LastNonSilent != last) throw new InvalidOperationException("Audio resumed after stop (or another application is using this endpoint).");
        Console.WriteLine($"stop_loopback_residual_ms={residual:F1} stale_audio_resumed=false");
        if (residual > 150) throw new InvalidOperationException("Stop residual exceeded the 150ms engineering target.");
        Console.WriteLine("PROBE PASSED (local endpoint only; Discord remote latency is not measured).");
        return 0;
    }

    private static double Percentile95(List<double> values) => values.Count == 0 ? double.NaN : values.Order().ElementAt((int)Math.Ceiling(values.Count * .95) - 1);
    private static async Task<int> HardwareCheckAsync(WasapiAudioSink sink, PhraseCache cache, SpeechRequest request, CancellationToken token)
    {
        using var monitor = new LoopbackMonitor(sink.Device.Id);
        await using var coordinator = new SpeechCoordinator(new ToneProvider(64), sink, cache);
        var synthetic = request with { Text = "__hardware_6.4s_tone_v1__", Model = "synthetic-test", Voice = "test-tone" };
        await coordinator.PrepareAsync(synthetic, token);
        var result = await coordinator.SpeakAsync(synthetic, token);
        if (!result.CacheHit || result.Samples != 153600 || result.TotalMs < 6000) throw new InvalidOperationException("Long cached audio did not drain completely.");
        Console.WriteLine($"long_cached_seconds={result.Samples / 24000.0:F1} elapsed_ms={result.TotalMs:F1} complete=true");
        var tasks = new List<Task<SpeechResult>>();
        for (var i = 0; i < 500; i++)
        {
            tasks.Add(coordinator.SpeakAsync(synthetic with { Text = "__stress_" + i }, token));
            await Task.Delay(2, token);
        }
        monitor.Reset(); await monitor.WaitFirstAsync(TimeSpan.FromSeconds(3));
        var stoppedAt = Stopwatch.GetTimestamp(); coordinator.Stop();
        var cancelled = 0;
        foreach (var task in tasks)
        {
            try { await task.WaitAsync(TimeSpan.FromSeconds(3), token); }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { cancelled++; }
        }
        await Task.Delay(500, token);
        var last = monitor.LastNonSilent;
        var residual = Math.Max(0, Stopwatch.GetElapsedTime(stoppedAt, last).TotalMilliseconds);
        await Task.Delay(300, token);
        if (last != monitor.LastNonSilent || residual > 150 || cancelled != 500) throw new InvalidOperationException("Hardware interruption stress check failed.");
        Console.WriteLine($"replacement_requests=500 cancelled={cancelled} stop_residual_ms={residual:F1} stale_audio_resumed=false");
        monitor.Reset();
        var gainCheck = coordinator.SpeakAsync(synthetic, token);
        await monitor.WaitFirstAsync(TimeSpan.FromSeconds(3));
        sink.Volume = 0;
        await Task.Delay(200, token); monitor.Reset();
        try { await monitor.WaitFirstAsync(TimeSpan.FromMilliseconds(300)); throw new InvalidOperationException("Muted output was still audible."); }
        catch (TimeoutException) { }
        monitor.Reset(); var resume = System.Diagnostics.Stopwatch.GetTimestamp(); sink.Volume = .5;
        var audible = await monitor.WaitFirstAsync(TimeSpan.FromSeconds(2));
        coordinator.Stop();
        try { await gainCheck; } catch (OperationCanceledException) { }
        Console.WriteLine($"live_volume_mute=true live_volume_resume_ms={Stopwatch.GetElapsedTime(resume, audible).TotalMilliseconds:F1}");
        Console.WriteLine("HARDWARE CHECK PASSED (synthetic audio; no cloud requests)."); return 0;
    }
    private static string ReadKey(Dictionary<string, string> options)
    {
        var key = Environment.GetEnvironmentVariable("MINIMAX_API_KEY") ?? "";
        if (key.Length > 0 || !options.TryGetValue("legacy-key-file", out var path)) return key;
        // Explicit one-time compatibility bridge for credentials, not an old application dependency.
        var match = Regex.Match(File.ReadAllText(path), "(?m)^\\s*api_key:\\s*[\"']([^\"'\\r\\n]+)[\"']\\s*$");
        if (!match.Success) throw new ArgumentException("No quoted api_key found in the specified legacy file.");
        return match.Groups[1].Value;
    }
    private static string Get(Dictionary<string, string> options, string name, string fallback) => options.GetValueOrDefault(name, fallback);
    private static Dictionary<string, string> Parse(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        var known = new HashSet<string>(["text", "voice", "model", "speed", "pitch", "language", "endpoint", "cache", "device", "legacy-key-file"]);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length || !known.Contains(args[i][2..])) throw new ArgumentException("Options must be supported --name value pairs. Use help.");
            if (!options.TryAdd(args[i][2..], args[i + 1])) throw new ArgumentException("Duplicate option.");
        }
        return options;
    }
    private static void Usage() => Console.WriteLine("""
        Type2Voice core verification host
        devices
        speak       --text "你好" --device "CABLE Input"
        prepare     --text "撤退"
        interactive --device "CABLE Input"
        probe       --device "CABLE Input" --cache "fresh-test-cache"
        hardware-check --device "CABLE Input" --cache "test-cache"

        Options: --voice ID --model MODEL --speed 1 --pitch 0 --language Chinese
                 --endpoint wss://api.minimaxi.com/ws/v1/t2a_v2 --cache DIRECTORY
                 --legacy-key-file PATH (explicit opt-in credential lookup)
        Uses MINIMAX_API_KEY. Cache hits need no key or network.
        Probe performs one short cloud synthesis on a cache miss, then local replays.
        Run probe on an otherwise quiet virtual endpoint; it captures its mixed output.
        """);
}

internal sealed class DiscardSink : IAudioSink
{
    public void Begin(long generation, AudioFormat format, bool cached) { }
    public ValueTask WriteAsync(long generation, ReadOnlyMemory<float> samples, CancellationToken token) => ValueTask.CompletedTask;
    public Task CompleteAsync(long generation, CancellationToken token) => Task.CompletedTask;
    public void Stop(long generation) { }
    public void Dispose() { }
}
internal sealed class CountingProvider(ITtsProvider inner) : ITtsProvider
{
    public int Frames { get; private set; }
    public async IAsyncEnumerable<PcmChunk> SynthesizeAsync(SpeechRequest request, [EnumeratorCancellation] CancellationToken token)
    {
        await foreach (var chunk in inner.SynthesizeAsync(request, token)) { Frames++; yield return chunk; }
    }
}
internal sealed class ToneProvider(int frameCount = 200) : ITtsProvider
{
    public async IAsyncEnumerable<PcmChunk> SynthesizeAsync(SpeechRequest request, [EnumeratorCancellation] CancellationToken token)
    {
        for (var frame = 0; frame < frameCount; frame++)
        {
            token.ThrowIfCancellationRequested();
            var samples = new float[2400];
            for (var i = 0; i < samples.Length; i++) samples[i] = .12f * (float)Math.Sin(2 * Math.PI * 660 * i / 24000);
            yield return new(samples, new(24000)); await Task.Delay(30, token);
        }
    }
}
