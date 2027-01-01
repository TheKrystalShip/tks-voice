using FluentAssertions;

using TheKrystalShip.Voice;
using TheKrystalShip.Voice.Engine.Sherpa;

using Xunit;

namespace Voice.Tests;

/// <summary>
/// The text Peel Listen 1's recogniser writes, against what Peel's own wrapper (<c>peel_listen.py</c>) writes for the same
/// input. The number cases are the wrapper's own answers, with thousands written without a separator.
/// </summary>
public sealed class SherpaTextTests
{
    [Theory]
    [InlineData("stop<cap><.>", "Stop.")]
    [InlineData("can<cap> you check whether the minecraft<cap> server crashed last night and if it did<,> tell me why<.>",
        "Can you check whether the Minecraft server crashed last night and if it did, tell me why.")]
    [InlineData("is<cap> anyone on minecraft<cap><?>", "Is anyone on Minecraft?")]
    [InlineData("the tv<upp> is on", "the TV is on")]
    [InlineData("<cap>hello<unk> there", "hello there")]
    [InlineData("what's<cap> up", "What's up")]
    [InlineData("", "")]
    public void MarksBecomeCasingAndPunctuation(string raw, string expected)
    {
        PeelMarks.Apply(raw).Should().Be(expected);
    }

    [Fact]
    public void NamesAreListenedForAsPeelTakesThem()
    {
        PeelWords.From(["Factorio", "Project Zomboid", "Ocean's Eleven", "hey assistant", "FACTORIO", "", "  "])
            .Should().Equal("factorio", "project zomboid", "ocean's eleven", "hey assistant");
    }

    [Theory]
    [InlineData("Left 4 Dead 2", "left four dead two")]
    [InlineData("7dtd", "seven dtd")]
    [InlineData("Cyberpunk 2077", "cyberpunk two zero seven seven")]
    [InlineData("Satisfactory v1.2", "satisfactory v one two")]
    [InlineData("Room 101", "room one hundred one")]
    [InlineData("Area 51", "area fifty one")]
    public void ANumberInANameIsListenedForAsItIsSaid(string name, string expected)
    {
        PeelWords.From([name]).Should().Equal(expected);
    }

    [Theory]
    [InlineData("fifty three", "53", new string[0])]
    [InlineData("seven thirty pm", "7:30 pm", new string[0])]
    [InlineData("set the player limit to twenty", "set the player limit to 20", new string[0])]
    [InlineData("restart it", "restart it", new string[0])]
    [InlineData("rewind fifteen seconds", "rewind 15 seconds", new string[0])]
    [InlineData("go back thirty seconds", "go back 30 seconds", new string[0])]
    [InlineData("I have three cats", "I have three cats", new string[0])]
    [InlineData("three minutes", "3 minutes", new string[0])]
    [InlineData("one minute", "one minute", new string[0])]
    [InlineData("meet me at seven thirty", "meet me at 7:30", new string[0])]
    [InlineData("nine one one", "911", new string[0])]
    [InlineData("one two three four", "one two three four", new string[0])]
    [InlineData("one two three", "one two three", new string[0])]
    [InlineData("twenty twenty four", "2024", new string[0])]
    [InlineData("the twenty first of march", "the 21st of march", new string[0])]
    [InlineData("the second one", "the second one", new string[0])]
    [InlineData("march third", "march 3rd", new string[0])]
    [InlineData("the nineteen eighties", "the 1980s", new string[0])]
    [InlineData("fifty percent", "50%", new string[0])]
    [InlineData("five dollars and twenty cents", "$5.20", new string[0])]
    [InlineData("five or fifteen", "5 or 15", new string[0])]
    [InlineData("ten thousand players", "10000 players", new string[0])]
    [InlineData("a hundred", "a hundred", new string[0])]
    [InlineData("a hundred and twenty", "120", new string[0])]
    [InlineData("two million", "2 million", new string[0])]
    [InlineData("three point one four", "3.14", new string[0])]
    [InlineData("version two point oh", "version 2.0", new string[0])]
    [InlineData("page five", "page 5", new string[0])]
    [InlineData("install left four dead two", "install left four dead two", new[] { "left four dead two" })]
    [InlineData("ocean's eleven", "ocean's eleven", new[] { "ocean's eleven" })]
    [InlineData("twenty one pilots", "twenty one pilots", new string[0])]
    [InlineData("start the factorio server.", "start the factorio server.", new string[0])]
    [InlineData("is anyone playing, twenty minutes ago?", "is anyone playing, 20 minutes ago?", new string[0])]
    [InlineData("one hundred and one", "101", new string[0])]
    [InlineData("four thirty", "four thirty", new string[0])]
    [InlineData("at four thirty", "at 4:30", new string[0])]
    [InlineData("one seventy eight meters", "178 meters", new string[0])]
    [InlineData("twelve", "12", new string[0])]
    [InlineData("Set the limit to Twenty.", "Set the limit to 20.", new string[0])]
    [InlineData("", "", new string[0])]
    public void NumbersAreWrittenAsPeelsWrapperWritesThem(string text, string expected, string[] keep)
    {
        SpokenNumbers.ToDigits(text, keep).Should().Be(expected);
    }

    [Fact]
    public void ARecordingTheModelReadsWholeIsOnePiece()
    {
        var samples = new float[25 * 16000];

        QuietCuts.Of(samples).Should().ContainSingle().Which.Count.Should().Be(samples.Length);
    }

    [Fact]
    public void ALongRecordingIsCutAtItsQuietestPointBetweenFifteenAndTwentyFiveSeconds()
    {
        // Loud everywhere but a fifth of a second of silence twenty seconds in.
        var samples = new float[40 * 16000];
        for (int i = 0; i < samples.Length; i++) samples[i] = i % 2 == 0 ? 0.5f : -0.5f;
        Array.Clear(samples, 20 * 16000, 16000 / 5);

        List<ArraySegment<float>> pieces = [.. QuietCuts.Of(samples)];

        pieces.Should().HaveCount(2);
        pieces[0].Count.Should().BeInRange(20 * 16000, 20 * 16000 + 16000 / 5);
        pieces.Sum(p => p.Count).Should().Be(samples.Length);
    }

    [Fact]
    public void APieceShorterThanASecondIsPaddedToOne()
    {
        QuietCuts.Padded(new float[800]).Should().HaveCount(16000);
        QuietCuts.Padded(new float[32000]).Should().HaveCount(32000);
    }

    [Fact]
    public void AScansWordsAreItsTokensJoinedAndEachEndsWhereTheNextStarts()
    {
        // What sherpa-onnx gave for the lab's "Hey Gemma, is there any updates for Factorio?", word for word.
        SpeechScan scan = ScanWords.From(
            [(" he", 0.40f), ("y", 0.44f), (" ", 0.60f), ("<cap>", 0.64f), (" ", 0.80f), ("ge", 0.84f), ("m", 0.88f),
             ("ma", 0.96f), (" ", 1.08f), ("<cap>", 1.12f), (" ", 1.20f), ("<,>", 1.24f), (" is", 1.28f), (" there", 1.44f),
             (" any", 1.56f), (" up", 1.76f), ("d", 1.88f), ("ate", 1.92f), ("s", 2.00f), (" for", 2.12f), (" fact", 2.28f),
             ("or", 2.40f), ("i", 2.48f), ("al", 2.56f), (" ", 2.84f), ("<?>", 2.88f)],
            audioMs: 3000);

        scan.Text.Should().Be(" Hey Gemma, is there any updates for factorial?");
        scan.Tokens.Select(t => (t.Text, t.StartMs, t.EndMs)).Should().Equal(
            (" Hey", 400, 800), (" Gemma,", 800, 1280), (" is", 1280, 1440), (" there", 1440, 1560), (" any", 1560, 1760),
            (" updates", 1760, 2120), (" for", 2120, 2280), (" factorial?", 2280, 3000));
        scan.StartOf(scan.Text.IndexOf("is there", StringComparison.Ordinal)).Should().Be(1280);
    }

    [Fact]
    public void AWordStartIsAlsoTheModelsOwnMark()
    {
        SpeechScan scan = ScanWords.From([("▁stop", 0.2f), ("<cap>", 0.4f), ("<.>", 0.5f)], audioMs: 1000);

        scan.Text.Should().Be(" Stop.");
        scan.Tokens.Should().ContainSingle().Which.Should().Be(new SpokenToken(" Stop.", 200, 1000));
    }

    [Fact]
    public void AScanOfNothingIsEmpty()
    {
        SpeechScan scan = ScanWords.From([], audioMs: 3000);

        scan.Text.Should().BeEmpty();
        scan.Tokens.Should().BeEmpty();
    }
}
