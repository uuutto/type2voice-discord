using System.Text.Json;
using System.Text.Json.Nodes;
using NAudio.Wave;
using Type2Voice.Core;
using Type2Voice.Presentation;
using Type2Voice.Windows;
using Xunit.Abstractions;

namespace Type2Voice.Tests;

public sealed class SovitsTests(ITestOutputHelper output)
{
    [Fact]
    public void V5CacheKeysSeparateSpeakersSettingsAndTranslations()
    {
        SpeechRequest Key(string voice, string lang = "C", double speed = 1, string custom = "") =>
            StudioProfile.Request("收到", "g", voice, lang, speed, "ignored", "cn", custom);
        Assert.NotEqual(Key("a"), Key("b"));
        Assert.NotEqual(Key("a"), Key("a", speed: 1.2));
        Assert.NotEqual(Key("a"), Key("a", "J"));
        Assert.NotEqual(Key("a", "J"), Key("a", "J", custom: "了解"));
        Assert.NotEqual(Key("a"), StudioProfile.Request("收到", "m", "a", "C", 1, "speech-2.8-turbo", "cn", ""));
        Assert.Equal("GPT-SoVITS-v5", Key("a").Model);
        Assert.Throws<ArgumentException>(() => Key("a", "bad"));
    }

    [Fact]
    public void BackupRetainsVoiceIdentityButDoesNotContainLocalFiles()
    {
        var state = StudioProfile.Migrate(new DesktopSettings());
        state["voices"]!.AsArray().Add(new JsonObject
        {
            ["src"] = "g", ["name"] = "测试音色", ["id"] = "demo", ["vid"] = "v5demo", ["speed"] = 1, ["vol"] = 100
        });
        state["voice"] = "demo";
        var restored = StudioProfile.ReadBackup(state.ToJsonString(), "", "");
        Assert.Equal("demo", restored["voice"]!.ToString());
        Assert.DoesNotContain(".ckpt", restored.ToJsonString());
    }

    [Fact]
    public void InvalidProfilesCannotStartPython()
    {
        var p = new SovitsProfile("", "", "", "", "", "ja", "", "auto");
        Assert.Contains("参考", Assert.Throws<ArgumentException>(() => p.Validate()).Message);
        Assert.Throws<ArgumentException>(() => (p with { Language = "bad", Prompt = "text" }).Validate());
        Assert.Throws<ArgumentException>(() => (p with { Device = "bad", Prompt = "text" }).Validate());
        Assert.Throws<ArgumentException>(() => (p with { Root = ".", Prompt = "text" }).Validate());
    }

    [Fact]
    public async Task UnconfiguredOrCancelledRequestsNeverFallBackToAnotherVoice()
    {
        var folder = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        await using var engine = new SovitsEngine(folder, "unused.py");
        Assert.Throws<InvalidOperationException>(() => engine.Resolve("missing"));
        Assert.Throws<ArgumentException>(() => engine.Save("../bad", new("", "", "", "", "", "ja", "text", "auto")));
        var invalid = new SovitsSelection("invalid", new("", "", "", "", "", "zh", "text", "auto"), "");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => engine.WarmAsync(invalid, new CancellationToken(true)));
        Assert.Equal("", engine.LoadedId);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task ProfileValidatesReferenceAndInvalidatesCacheAfterEdits()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            string Marker(string path)
            {
                string file = Path.Combine(temp.FullName, path);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, "");
                return file;
            }
            Marker(@"GPT_SoVITS\TTS_infer_pack\TTS.py");
            Marker(@"GPT_SoVITS\module\models_v5.py");
            Marker(@"GPT_SoVITS\pretrained_models\gsv-v5-pretrained\vocoder.pth");
            var python = Marker(@"runtime\python.exe");
            var profile = new SovitsProfile(temp.FullName, python, Marker("test.ckpt"), Marker("test.pth"),
                Marker("ref.wav"), "zh", "第一句", "cpu");
            Assert.Equal(python, SovitsProfile.FindPython(temp.FullName));
            void Reference(int seconds)
            {
                using var audio = new WaveFileWriter(profile.Reference, new WaveFormat(16000, 16, 1));
                audio.Write(new byte[seconds * 32000], 0, seconds * 32000);
            }
            foreach (int length in new[] { 2, 11 })
            {
                Reference(length);
                Assert.Contains("3–10", Assert.Throws<ArgumentException>(profile.Validate).Message);
            }
            Reference(3);
            await using var engine = new SovitsEngine(temp.FullName, "unused.py");
            string id = Guid.NewGuid().ToString("N");
            engine.Save(id, profile);
            var original = engine.Resolve(id);
            Assert.Equal(profile, original.Profile);
            Assert.NotEqual(original.Revision, (profile with { Language = "ja" }).Fingerprint());
            Assert.NotEqual(original.Revision, (profile with { Prompt = "另一句" }).Fingerprint());
            File.SetLastWriteTimeUtc(profile.SoVits, DateTime.UtcNow.AddDays(-1));
            Assert.NotEqual(original.Revision, engine.Resolve(id).Revision);
            engine.Forget(id);
            Assert.Null(engine.Read(id));
        }
        finally { temp.Delete(recursive: true); }
    }

    private sealed class InstalledV5Attribute : FactAttribute
    {
        public InstalledV5Attribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TYPE2VOICE_TEST_V5")))
                Skip = "Set TYPE2VOICE_TEST_V5 to a trusted local V5 profile JSON for real inference.";
        }
    }

    [InstalledV5]
    public async Task RealV5SynthesizesAndReusesWorker()
    {
        var json = File.ReadAllText(Environment.GetEnvironmentVariable("TYPE2VOICE_TEST_V5")!);
        var profile = JsonSerializer.Deserialize<SovitsProfile>(json, JsonSerializerOptions.Web)!;
        var script = Path.GetFullPath("../../../../../src/Type2Voice.Studio/local/sovits_worker.py", AppContext.BaseDirectory);
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            await using var engine = new SovitsEngine(temp.FullName, script);
            var id = Guid.NewGuid().ToString("N");
            engine.Save(id, profile);
            var selected = engine.Resolve(id);
            using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(6));
            var timer = System.Diagnostics.Stopwatch.StartNew();
            await engine.WarmAsync(selected, deadline.Token);
            output.WriteLine($"Load {engine.Status}: {timer.ElapsedMilliseconds} ms");
            foreach (var text in new[] { "收到。", "等我一下。马上就到。" })
            {
                timer.Restart();
                int count = 0;
                await foreach (var samples in engine.Synthesize(selected, text, "C", 1.0, deadline.Token))
                {
                    Assert.Contains(samples, x => Math.Abs(x) > 0.001f);
                    Assert.All(samples, sample => Assert.InRange(sample, -1f, 1f));
                    count++;
                    output.WriteLine($"Fragment {count}: {timer.ElapsedMilliseconds} ms, {samples.Length} samples");
                }
                Assert.Equal(text.Count(c => c == '。'), count);
            }
            Assert.Equal(id, engine.LoadedId);
        }
        finally { temp.Delete(recursive: true); }
    }
}
