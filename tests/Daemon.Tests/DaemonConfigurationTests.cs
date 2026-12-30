using System.Text.RegularExpressions;

using FluentAssertions;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

using TheKrystalShip.Voice.Daemon;
using TheKrystalShip.Voice.Engine;
using TheKrystalShip.Voice.Engine.Kokoro;
using TheKrystalShip.Voice.Engine.Mesm;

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
            ModelPath = "/m/recognise.bin",
            UseGpu = false,
            RuntimesFolder = "/m/card",
            TurnModelPath = "/m/turn.onnx",
            TurnThreads = 3,
            SpeechModelPath = "/m/speak.onnx",
            SpeakUseGpu = false,
            SpeakGpuMemoryMiB = 700,
            SpeakSegmentTokens = 80,
            FlashAttention = false,
            Voice = "bf_emma",
            SpeechRate = 120,
            IdleMinutes = 7,
            SocketPath = "/run/elsewhere.sock",
        };

        SpeechEngineOptions engine = options.ForEngine();

        engine.ModelPath.Should().Be("/m/recognise.bin");
        engine.UseGpu.Should().BeFalse();
        engine.RuntimesFolder.Should().Be("/m/card");
        engine.TurnModelPath.Should().Be("/m/turn.onnx");
        engine.TurnThreads.Should().Be(3);
        engine.SpeechModelPath.Should().Be("/m/speak.onnx");
        engine.SpeakUseGpu.Should().BeFalse();
        engine.SpeakGpuMemoryMiB.Should().Be(700);
        engine.SpeakSegmentTokens.Should().Be(80);
        engine.FlashAttention.Should().BeFalse();
        engine.Voice.Should().Be("bf_emma");
        engine.SpeechRate.Should().Be(120);
        engine.IdleMinutes.Should().Be(7);
        engine.SocketPath.Should().Be("/run/elsewhere.sock");
    }

    [Fact]
    public void TheSettingChoosesWhatSpeaks()
    {
        new SpeechOptions().ForSpeaking().Should().BeOfType<MesmSynthesis>();
        new SpeechOptions { Synthesiser = "kokoro" }.ForSpeaking().Should().BeOfType<KokoroSynthesis>();
        new SpeechOptions { Synthesiser = "espeak" }.ForSpeaking().Should().BeNull();
    }

    [Fact]
    public void TheCardIsAskedForOnlyBySomethingThatRunsOnIt()
    {
        new SpeechOptions { UseGpu = false }.UsesCard.Should().BeFalse();
        new SpeechOptions { UseGpu = false, Synthesiser = "kokoro" }.UsesCard.Should().BeTrue();
        new SpeechOptions().UsesCard.Should().BeTrue();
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
        options.ModelPath.Should().StartWith(directory);
        options.SpeechModelPath.Should().StartWith(directory);
        options.TurnModelPath.Should().StartWith(directory);
    }

    [Fact]
    public void EveryOverrideTheEnvTemplateOffersNamesASetting()
    {
        // A variable naming a key the settings file does not declare binds to nothing, and the host
        // keeps running on its defaults with no sign that the override was ignored.
        string template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "tks-voice.env.example"));
        string[] known = typeof(SpeechOptions).GetProperties().Select(p => p.Name).ToArray();

        var offered = Regex.Matches(template, @"^#?\s*Speech__(\w+)=", RegexOptions.Multiline)
            .Select(m => m.Groups[1].Value)
            .ToArray();

        offered.Should().NotBeEmpty();
        offered.Should().OnlyContain(key => known.Contains(key));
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
        GpuSpeechCard.For(new SpeechOptions { UseGpu = false, SpeakUseGpu = false }, loggers).Should().BeNull();

        await using GpuSpeechCard? shares = GpuSpeechCard.For(new SpeechOptions(), loggers);
        shares.Should().NotBeNull();
        shares!.Arbitrated.Should().BeTrue();
    }

    [Fact]
    public async Task WithNoBrokerOnTheHostWorkIsGrantedAtOnce()
    {
        using ILoggerFactory loggers = LoggerFactory.Create(_ => { });
        var options = new SpeechOptions { GpuSocketPath = Path.Combine(Path.GetTempPath(), "no-broker-" + Guid.NewGuid().ToString("N")[..8] + ".sock") };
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
}
