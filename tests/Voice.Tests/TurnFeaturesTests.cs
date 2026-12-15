using FluentAssertions;

using TheKrystalShip.Voice.Engine;

using Xunit;

namespace Voice.Tests;

/// <summary>
/// The features Smart Turn reads must be the ones its own extractor makes, or its probabilities mean
/// nothing. The references were computed with the official extractor (transformers'
/// <c>WhisperFeatureExtractor</c> with an 8 s chunk) from public-domain audio, a LibriVox reading, and
/// from a deterministic generated signal; each file holds the fp32 model's probability and every third
/// band of every fourth frame.
/// </summary>
public class TurnFeaturesTests
{
    private const int BandStep = 3;
    private const int FrameStep = 4;

    [Theory]
    [InlineData("short")]
    [InlineData("phrase")]
    [InlineData("tone")]
    public void FeaturesMatchTheOfficialExtractor(string name)
    {
        float[] audio = TurnFeatures.FromPcm16(Pcm(name));
        float[] features = TurnFeatures.Compute(audio);
        float[] reference = Reference(name);

        features.Should().HaveCount(TurnFeatures.Bands * TurnFeatures.Frames);

        double largest = 0;
        int at = 0;
        for (int band = 0; band < TurnFeatures.Bands; band += BandStep)
        {
            for (int frame = 0; frame < TurnFeatures.Frames; frame += FrameStep)
            {
                largest = Math.Max(largest,
                    Math.Abs(features[band * TurnFeatures.Frames + frame] - reference[at++]));
            }
        }

        at.Should().Be(reference.Length);
        largest.Should().BeLessThan(1e-4);
    }

    [Fact]
    public void OnlyTheLastEightSecondsCount()
    {
        float[] audio = TurnFeatures.FromPcm16(Pcm("tone"));
        float[] longer = [.. TurnFeatures.FromPcm16(Pcm("phrase")), .. audio];

        TurnFeatures.Compute(longer).Should().Equal(TurnFeatures.Compute(audio));
    }

    [Fact]
    public void ShorterAudioIsPaddedWithSilenceInFront()
    {
        float[] audio = TurnFeatures.FromPcm16(Pcm("phrase"));
        float[] padded = [.. new float[TurnFeatures.WindowSamples - audio.Length], .. audio];

        TurnFeatures.Compute(audio).Should().Equal(TurnFeatures.Compute(padded));
    }

    [Fact]
    public void SilenceMakesFeaturesWithoutNotANumber()
    {
        // A window of zeros has no variance to normalise by; the epsilon keeps it finite.
        float[] features = TurnFeatures.Compute(new float[TurnFeatures.WindowSamples]);

        features.Should().OnlyContain(f => float.IsFinite(f));
    }

    [Fact]
    public void PcmIsReadAsSignedLittleEndianOverThirtyTwoThousandSevenSixtyEight()
    {
        float[] samples = TurnFeatures.FromPcm16([0x00, 0x40, 0x00, 0x80, 0xFF, 0x7F]);

        samples.Should().Equal(0.5f, -1f, 32767f / 32768f);
    }

    [Fact]
    public void AMissingModelGivesNoVerdictRatherThanAGuess()
    {
        using var verdict = new TurnVerdict(
            "/nonexistent/smart-turn.onnx", 2, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        verdict.IsAvailable.Should().BeFalse();
        verdict.Judge(Pcm("phrase")).Should().BeNull();
        verdict.Reported().Available.Should().BeFalse();
    }

    [Fact]
    public void NoConfiguredModelIsReportedAsSuch()
    {
        using var verdict = new TurnVerdict(
            string.Empty, 2, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

        verdict.IsAvailable.Should().BeFalse();
        verdict.Detail.Should().Contain("no end-of-turn model");
    }

    private static string Fixture(string file) =>
        Path.Combine(AppContext.BaseDirectory, "Fixtures", "turn", file);

    // The reference's audio: a WAV cut of the reading, or the generated signal the reference was made from.
    private static byte[] Pcm(string name)
    {
        if (name != "tone") return File.ReadAllBytes(Fixture(name + ".wav"))[44..];

        byte[] pcm = new byte[9 * 16000 * 2];
        int state = 12345;
        for (int i = 0; i < 9 * 16000; i++)
        {
            state = (int)(((long)state * 1103515245 + 12345) & 0x7FFFFFFF);
            int noise = (state >> 16) % 2001 - 1000;
            double tone = 6000 * Math.Sin(2 * Math.PI * 220 * i / 16000)
                * (0.5 + 0.5 * Math.Sin(2 * Math.PI * 0.7 * i / 16000));
            short sample = (short)(int)(Math.Round(tone, MidpointRounding.ToEven) + noise);
            pcm[2 * i] = (byte)(sample & 0xFF);
            pcm[2 * i + 1] = (byte)((sample >> 8) & 0xFF);
        }

        return pcm;
    }

    private static float[] Reference(string name)
    {
        byte[] bytes = File.ReadAllBytes(Fixture(name + ".ref"));
        float[] values = new float[(bytes.Length - 4) / 4];
        Buffer.BlockCopy(bytes, 4, values, 0, values.Length * 4);
        return values;
    }
}
