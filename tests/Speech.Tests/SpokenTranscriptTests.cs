using FluentAssertions;

using TheKrystalShip.Speech;

using Xunit;

namespace Speech.Tests;

/// <summary>
/// Whisper describes sound that is not speech instead of returning nothing for it, and a channel with
/// four people in it produces far more of that than it does words. Measured on a real one: three of
/// the five things recognised were <c>[BLANK_AUDIO]</c>.
/// </summary>
public class SpokenTranscriptTests
{
    [Theory]
    [InlineData("[BLANK_AUDIO]")]
    [InlineData("[ Silence ]")]
    [InlineData("[MUSIC PLAYING]")]
    [InlineData("(wind blowing)")]
    [InlineData("[BLANK_AUDIO] [BLANK_AUDIO]")]
    public void SoundThatIsNotSpeechComesBackEmpty(string raw) =>
        // Left in, these reach a matcher as though they were words — and a bare trigger's follow-up
        // window would be spent by a cough, handing "[BLANK_AUDIO]" on as a request.
        SpokenTranscript.Clean(raw).Should().BeEmpty();

    [Fact]
    public void WordsSurviveTheAnnotationAroundThem()
    {
        SpokenTranscript.Clean("[BLANK_AUDIO] Hey assistant, restart factorio")
            .Should().Be("Hey assistant, restart factorio");

        SpokenTranscript.Clean("Hey assistant (coughs), restart factorio")
            .Should().Be("Hey assistant , restart factorio");
    }

    [Fact]
    public void OrdinarySpeechIsUntouched() =>
        SpokenTranscript.Clean(" Hey assistant, is stationeers running? ")
            .Should().Be("Hey assistant, is stationeers running?");

    [Theory]
    [InlineData("Hey assistant, restart factorio]", "Hey assistant, restart factorio")]
    [InlineData("Hey assistant) restart factorio", "Hey assistant restart factorio")]
    public void AStrayCloserIsDroppedAndTheWordsKept(string raw, string spoken) =>
        SpokenTranscript.Clean(raw).Should().Be(spoken);

    [Theory]
    [InlineData("Hey assistant [restart factorio", "Hey assistant restart factorio")]
    [InlineData("Hey moviebot (pause the film", "Hey moviebot pause the film")]
    [InlineData("pause [inaudible", "pause inaudible")]
    public void AnOpenerThatNeverClosesDoesNotSwallowTheRestOfTheSentence(string raw, string spoken) =>
        // The failure this rule exists for. Read as the start of a note, the stray opener takes
        // everything after it and leaves a bare trigger — which looks like a clean transcript, opens a
        // follow-up window, and drops the request without a word.
        SpokenTranscript.Clean(raw).Should().Be(spoken);

    [Fact]
    public void AnAnnotationInsideAnotherComesOutWhole() =>
        SpokenTranscript.Clean("pause [music [loud] playing] the film").Should().Be("pause  the film");

    [Fact]
    public void SquareAndRoundBracketsDoNotCloseEachOther() =>
        // A note opened with one kind and "closed" with the other was never a note.
        SpokenTranscript.Clean("go back [fifteen) seconds").Should().Be("go back fifteen seconds");

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void NothingAtAllIsEmptyRatherThanAFailure(string? raw) =>
        SpokenTranscript.Clean(raw).Should().BeEmpty();
}
