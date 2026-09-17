using FluentAssertions;

using TheKrystalShip.Speech;
using TheKrystalShip.Speech.Engine;

using Xunit;

namespace Speech.Tests;

/// <summary>
/// A scan is how a surface notices it is being addressed while people keep talking, and where it
/// starts listening from. The wire shape, the time a capture starts at, and the rule that a scan never
/// stands in front of somebody's command are each a silent failure when wrong: a trigger missed, a
/// command with its first words cut off, or a room waiting behind speculative work.
/// </summary>
public class SpeechScanTests
{
    // Token sequences as whisper-small produced them on a Quadro P2000 for three-second windows with
    // "Hey MovieBot, pause." starting at a known point.
    private static SpeechScan Scanned(params (string Text, int Start, int End)[] tokens) =>
        new(string.Concat(tokens.Select(t => t.Text)),
            [.. tokens.Select(t => new SpokenToken(t.Text, t.Start, t.End))]);

    [Fact]
    public void AScanSurvivesTheWireWithEveryTokenTime()
    {
        SpeechScan scan = Scanned((" Hey", 300, 300), (" movie", 300, 780), ("bot", 790, 1090), (" pause", 1090, 1270));

        byte[] payload = SpeechProtocol.Scanned(42, SpeechProtocol.Outcome.Done, scan);
        (uint id, SpeechProtocol.Outcome outcome, SpeechScan read) = SpeechProtocol.ReadScanned(payload);

        id.Should().Be(42);
        outcome.Should().Be(SpeechProtocol.Outcome.Done);
        read.Text.Should().Be(" Hey moviebot pause");
        read.Tokens.Should().Equal(scan.Tokens);
    }

    [Fact]
    public void ABusyScanIsAnAnswerWithNothingInIt()
    {
        byte[] payload = SpeechProtocol.Scanned(7, SpeechProtocol.Outcome.Busy, SpeechScan.Empty);

        (_, SpeechProtocol.Outcome outcome, SpeechScan read) = SpeechProtocol.ReadScanned(payload);

        outcome.Should().Be(SpeechProtocol.Outcome.Busy);
        read.Text.Should().BeEmpty();
        read.Tokens.Should().BeEmpty();
    }

    [Fact]
    public void AScanRequestCarriesItsAudioWhole()
    {
        byte[] audio = [1, 2, 3, 4, 5, 6];

        (uint id, byte[] read) = SpeechProtocol.ReadScan(SpeechProtocol.Scan(9, audio));

        id.Should().Be(9);
        read.Should().Equal(audio);
    }

    [Fact]
    public void WordsSaidLateInTheWindowStartWhereTheWordBeforeThemEnded()
    {
        // Real onset 1800 ms. Whisper placed "Hey" at 2380 ms; reading from there loses "hey movie".
        SpeechScan scan = Scanned(
            (" and", 60, 250), (" he", 250, 390), (" just", 500, 720), (" laughed", 760, 1060),
            (" at", 1360, 1530), (" me", 1720, 1720), (".", 1780, 1780),
            (" Hey", 2380, 2380), (" movie", 2390, 2490), ("bot", 2490, 2550), (" pause", 2550, 2700));

        scan.StartOf(scan.Text.IndexOf("Hey", StringComparison.Ordinal)).Should().Be(1780);
    }

    [Fact]
    public void WordsThatOpenTheWindowStartAtTheWindow()
    {
        // Real onset 800 ms, behind the silence that ended the last sentence; whisper put "Hey" at 0.
        SpeechScan scan = Scanned((" Hey", 0, 100), (" movie", 770, 770), (" bot", 810, 1060), (" pause", 1060, 1560));

        scan.StartOf(scan.Text.IndexOf("Hey", StringComparison.Ordinal)).Should().Be(0);
    }

    [Fact]
    public void AQuoteBeforeTheWordsCountsAsWhatCameBefore()
    {
        SpeechScan scan = Scanned(
            (" laughed", 0, 550), (" at", 810, 810), (" me", 810, 1000), (".", 1160, 1160),
            (" \"", 1210, 1210), ("Hey", 1300, 1370), (" movie", 1370, 1610));

        scan.StartOf(scan.Text.IndexOf("Hey", StringComparison.Ordinal)).Should().Be(1210);
    }

    [Fact]
    public async Task AScanGivesWayToAReadThatIsWaiting()
    {
        using var gate = new RecognitionGate();

        gate.TryEnter(yieldToReads: true).Should().BeTrue();          // a scan is running
        Task read = gate.EnterReadAsync(CancellationToken.None);        // somebody's command arrives
        read.IsCompleted.Should().BeFalse();

        gate.Leave();                                                   // the scan finishes
        await read.WaitAsync(TimeSpan.FromSeconds(5));

        gate.TryEnter(yieldToReads: true).Should().BeFalse();          // the command has the card
        gate.Leave();

        gate.TryEnter(yieldToReads: true).Should().BeTrue();           // and scanning resumes after
        gate.Leave();
    }

    [Fact]
    public async Task AScanNeverTakesTheCardFromAQueuedRead()
    {
        using var gate = new RecognitionGate();

        await gate.EnterReadAsync(CancellationToken.None);              // one command reading
        Task second = gate.EnterReadAsync(CancellationToken.None);      // another waiting behind it

        gate.TryEnter(yieldToReads: true).Should().BeFalse();

        gate.Leave();
        await second.WaitAsync(TimeSpan.FromSeconds(5));
        gate.TryEnter(yieldToReads: true).Should().BeFalse();          // still held, by the second
        gate.Leave();
    }

    [Fact]
    public async Task ASpeculativeReadDoesNotGiveWay()
    {
        // An early look at an unfinished sentence is still somebody's sentence; it only refuses to wait.
        using var gate = new RecognitionGate();

        await gate.EnterReadAsync(CancellationToken.None);
        gate.TryEnter(yieldToReads: false).Should().BeFalse();
        gate.Leave();

        gate.TryEnter(yieldToReads: false).Should().BeTrue();
        gate.Leave();
    }

    [Fact]
    public void TheScanningLaneSurvivesTheStatusReport()
    {
        var status = new SpeechStatus
        {
            Scanning = new SpeechLane { Available = true, Done = 120, Rejected = 31, MeanMilliseconds = 251 },
        };

        SpeechStatus read = SpeechStatus.Parse(status.ToText());

        read.Scanning.Available.Should().BeTrue();
        read.Scanning.Done.Should().Be(120);
        read.Scanning.Rejected.Should().Be(31);
        read.Scanning.MeanMilliseconds.Should().Be(251);
        read.Hearing.Available.Should().BeFalse();
    }

    [Fact]
    public void ADaemonWithNoScanningLaneReadsAsUnavailable() =>
        SpeechStatus.Parse("hear.available=true\n").Scanning.Available.Should().BeFalse();
}
