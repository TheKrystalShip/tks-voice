using System.Text.RegularExpressions;

using FluentAssertions;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

using TheKrystalShip.Voice.Daemon;
using TheKrystalShip.Voice.Engine;
using TheKrystalShip.Voice.Engine.Kokoro;
using TheKrystalShip.Voice.Engine.Mesm;
using TheKrystalShip.Voice.Engine.Sherpa;
using TheKrystalShip.Voice.Engine.Whisper;

using Xunit;

namespace Daemon.Tests;

public class DaemonConfigurationTests
{
    private static SpeechOptions ShippedSettings()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "tks-voice.settings.json"), optional: false)
            .Build();

        var options = new SpeechOptions();
        configuration.GetSection(SpeechOptions.Section).Bind(options);
        return options;
    }

    [Fact]
    public void TheSettingsFileDeclaresTheSameDefaultsAsTheBoundType()
    {
        // The file is the documented default and the type is the fallback when a key is absent; a
        // value that differs between them is a host whose behaviour depends on which one was read.
        SpeechOptions shipped = ShippedSettings();
        var coded = new SpeechOptions();

        shipped.Should().BeEquivalentTo(coded);
    }

    [Fact]
    public void EverySettingIsHandedToTheEngine()
    {
        var options = new SpeechOptions
        {
            TurnModelPath = "/m/turn.onnx",
            TurnThreads = 3,
            SpeechModelPath = "/m/speak.onnx",
            SpeakUseGpu = false,
            SpeakGpuMemoryMiB = 700,
            SpeakSegmentTokens = 80,
            Voice = "bf_emma",
            SpeechRate = 120,
            IdleMinutes = 7,
            SocketPath = "/run/elsewhere.sock",
        };

        SpeechEngineOptions engine = options.ForEngine();

        engine.TurnModelPath.Should().Be("/m/turn.onnx");
        engine.TurnThreads.Should().Be(3);
        engine.SpeechModelPath.Should().Be("/m/speak.onnx");
        engine.SpeakUseGpu.Should().BeFalse();
        engine.SpeakGpuMemoryMiB.Should().Be(700);
        engine.SpeakSegmentTokens.Should().Be(80);
        engine.Voice.Should().Be("bf_emma");
        engine.SpeechRate.Should().Be(120);
        engine.IdleMinutes.Should().Be(7);
        engine.SocketPath.Should().Be("/run/elsewhere.sock");
    }

    [Fact]
    public void EveryWhisperSettingIsHandedToWhisper()
    {
        var settings = new WhisperSettings
        {
            ModelPath = "/m/recognise.bin",
            UseGpu = false,
            RuntimesFolder = "/m/card",
            FlashAttention = false,
            KeepMemory = false,
            AudioContextFrames = 300,
            ScanAudioContextFrames = 150,
            Accelerators = ["vulkan", "cpu"],
            NativeLibraryPath = "/m/libwhisper.so",
        };

        WhisperOptions whisper = settings.ForRecogniser();

        whisper.ModelPath.Should().Be("/m/recognise.bin");
        whisper.UseGpu.Should().BeFalse();
        whisper.RuntimesFolder.Should().Be("/m/card");
        whisper.FlashAttention.Should().BeFalse();
        whisper.KeepMemory.Should().BeFalse();
        whisper.AudioContextFrames.Should().Be(300);
        whisper.ScanAudioContextFrames.Should().Be(150);
        whisper.Accelerators.Should().Equal("vulkan", "cpu");
        whisper.NativeLibraryPath.Should().Be("/m/libwhisper.so");
    }

    [Fact]
    public void EveryPeelSettingIsHandedToTheRecogniser()
    {
        var settings = new PeelSettings { ModelFolder = "/m/peel", Size = "46mb", Threads = 4, HotwordsScore = 1.5f, Digits = false };

        TransducerOptions peel = settings.ForRecogniser();

        peel.ModelFolder.Should().Be("/m/peel");
        peel.Size.Should().Be("46mb");
        peel.Threads.Should().Be(4);
        peel.HotwordsScore.Should().Be(1.5f);
        peel.Digits.Should().BeFalse();
    }

    [Fact]
    public void TheSettingChoosesWhatSpeaks()
    {
        new SpeechOptions().ForSpeaking().Should().BeOfType<MesmSynthesis>();
        new SpeechOptions { Synthesiser = "kokoro" }.ForSpeaking().Should().BeOfType<KokoroSynthesis>();
        new SpeechOptions { Synthesiser = "espeak" }.ForSpeaking().Should().BeNull();
    }

    [Fact]
    public void TheSettingChoosesWhatHears()
    {
        new SpeechOptions().ForHearing().Should().BeOfType<TransducerRecogniserFactory>();
        new SpeechOptions { Recogniser = "whisper" }.ForHearing().Should().BeOfType<WhisperRecogniserFactory>();
        new SpeechOptions { Recogniser = "vosk" }.ForHearing().Should().BeNull();
    }

    [Theory]
    [InlineData("whisper", true, "mesm", true)]
    [InlineData("whisper", false, "mesm", false)]
    [InlineData("whisper", false, "kokoro", true)]
    [InlineData("peel", true, "mesm", false)]
    [InlineData("peel", true, "kokoro", true)]
    public void TheCardIsAskedForOnlyBySomethingThatRunsOnIt(string recogniser, bool whisperOnCard, string synthesiser, bool uses)
    {
        var options = new SpeechOptions { Recogniser = recogniser, Synthesiser = synthesiser };
        options.Whisper.UseGpu = whisperOnCard;

        options.UsesCard.Should().Be(uses);
        options.ForHearing()!.UsesCard.Should().Be(recogniser == "whisper" && whisperOnCard);
    }

    [Fact]
    public void TheRecognisersSectionsBindAsAHostWritesThem()
    {
        // Environment variables arrive in this form: Speech__Peel__Threads is Speech:Peel:Threads.
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(AppContext.BaseDirectory, "tks-voice.settings.json"), optional: false)
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Speech:Recogniser"] = "peel",
                ["Speech:Whisper:ModelPath"] = "/m/other.bin",
                ["Speech:Peel:Threads"] = "4",
            })
            .Build();

        var options = new SpeechOptions();
        configuration.GetSection(SpeechOptions.Section).Bind(options);

        options.Recogniser.Should().Be("peel");
        options.Whisper.ModelPath.Should().Be("/m/other.bin");
        options.Peel.Threads.Should().Be(4);
        options.Peel.ModelFolder.Should().Be("/var/lib/tks-voice/models/peel-listen-1");
        SpeechOptions.MovedKeys(configuration.GetSection(SpeechOptions.Section)).Should().BeEmpty();
    }

    [Fact]
    public void AKeyWhisperHadBeforeItsSectionIsFound()
    {
        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Speech:UseGpu"] = "false",
                ["Speech:ModelPath"] = "/m/old.bin",
                ["Speech:Voice"] = "af_heart",
            })
            .Build();

        SpeechOptions.MovedKeys(configuration.GetSection(SpeechOptions.Section)).Should().Equal("ModelPath", "UseGpu");
    }

    [Fact]
    public void TheConfiguredVoiceIsOneTheConfiguredSynthesiserHas()
    {
        var options = new SpeechOptions();
        options.ForSpeaking()!.VoiceNamed(options.Voice).Should().Be(options.Voice);
    }

    [Fact]
    public void TheSocketPathAgreesWithTheSocketUnit()
    {
        // systemd binds the unit's path and hands the socket over; the setting is only consulted when
        // the daemon is started by hand. A disagreement leaves a hand-started daemon serving a path
        // nobody connects to.
        string unit = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "tks-voice.socket"));
        Match listen = Regex.Match(unit, @"^ListenStream=(.+)$", RegexOptions.Multiline);

        listen.Success.Should().BeTrue();
        listen.Groups[1].Value.Trim().Should().Be(new SpeechOptions().SocketPath);
    }

    [Fact]
    public void TheModelPathsAreTheDirectoryTheServiceOwns()
    {
        string unit = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "tks-voice.service"));
        Match state = Regex.Match(unit, @"^StateDirectory=(.+)$", RegexOptions.Multiline);

        state.Success.Should().BeTrue();
        string directory = $"/var/lib/{state.Groups[1].Value.Trim()}/models/";

        var options = new SpeechOptions();
        options.Whisper.ModelPath.Should().StartWith(directory);
        options.Peel.ModelFolder.Should().StartWith(directory);
        options.SpeechModelPath.Should().StartWith(directory);
        options.TurnModelPath.Should().StartWith(directory);
    }

    [Fact]
    public void EveryOverrideTheEnvTemplateOffersNamesASetting()
    {
        // A variable naming a key the settings file does not declare binds to nothing, and the host
        // keeps running on its defaults with no sign that the override was ignored.
        string template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "tks-voice.env.example"));
        var offered = Regex.Matches(template, @"^#?\s*Speech__(\w+)=", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value)
            .ToArray();

        offered.Should().NotBeEmpty();
        offered.Where(key => !Names(typeof(SpeechOptions), key.Split("__"))).Should().BeEmpty();
    }

    [Fact]
    public void TheBrokerIsReachedOnItsOwnSocketAndAsksForTheMeasuredPeak()
    {
        var options = new SpeechOptions();

        options.GpuSocketPath.Should().Be("/run/tks-gpu/gpu.sock");
        options.GpuBudgetMiB.Should().Be(928);
    }

    [Fact]
    public async Task ADaemonThatDoesNotUseTheCardOrNamesNoBrokerSharesNothing()
    {
        using ILoggerFactory loggers = LoggerFactory.Create(_ => { });

        GpuSpeechCard.For(new SpeechOptions { GpuSocketPath = "" }, loggers).Should().BeNull();
        GpuSpeechCard.For(new SpeechOptions { Whisper = { UseGpu = false }, SpeakUseGpu = false }, loggers).Should().BeNull();

        GpuSpeechCard.For(new SpeechOptions(), loggers).Should().BeNull();

        await using GpuSpeechCard? shares = GpuSpeechCard.For(new SpeechOptions { Recogniser = "whisper" }, loggers);
        shares.Should().NotBeNull();
        shares!.Arbitrated.Should().BeTrue();
    }

    [Fact]
    public async Task WithNoBrokerOnTheHostWorkIsGrantedAtOnce()
    {
        using ILoggerFactory loggers = LoggerFactory.Create(_ => { });
        var options = new SpeechOptions { Recogniser = "whisper", GpuSocketPath = Path.Combine(Path.GetTempPath(), "no-broker-" + Guid.NewGuid().ToString("N")[..8] + ".sock") };
        await using GpuSpeechCard card = GpuSpeechCard.For(options, loggers)!;

        await using IAsyncDisposable lease = await card.BeginAsync("read-1", CancellationToken.None);

        lease.Should().NotBeNull();
    }

    [Fact]
    public void ThisHostCarriesASynthesiserToRegister()
    {
        // Every surface speaks with this daemon's voice. Synthesis is a project reference rather than
        // a setting, so the way it silently disappears is the reference being dropped — which would
        // leave every surface answering in text with nothing saying why.
        typeof(KokoroSynthesis).Should().BeAssignableTo<ISynthesiserFactory>();
    }

    [Fact]
    public void TheConfiguredVoiceIsOneTheHostPrefers()
    {
        new SpeechOptions().Voice.Should().BeOneOf(SpeechVoices.Preferred);
    }

    /// <summary>Whether a key, or a section's key, is one <paramref name="type"/> declares.</summary>
    private static bool Names(Type type, string[] path)
    {
        System.Reflection.PropertyInfo? property = type.GetProperty(path[0]);
        return property is not null && (path.Length == 1 || Names(property.PropertyType, path[1..]));
    }
}
