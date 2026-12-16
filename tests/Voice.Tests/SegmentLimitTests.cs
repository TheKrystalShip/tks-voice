using FluentAssertions;

using KokoroSharp.Processing;

using TheKrystalShip.Voice.Engine.Kokoro;

using Xunit;

namespace Voice.Tests;

public sealed class SegmentLimitTests
{
    private static readonly int Space = Tokenizer.Vocab[' '];
    private static readonly int Period = Tokenizer.Vocab['.'];
    private static readonly int Comma = Tokenizer.Vocab[','];
    private static readonly int Word = Tokenizer.Vocab['a'];

    /// <summary>Words of three letters, joined by spaces, with <paramref name="mark"/> after each count of them.</summary>
    private static int[] Words(int count, int? mark = null, int every = 0)
    {
        var tokens = new List<int>();
        for (int i = 1; i <= count; i++)
        {
            tokens.AddRange([Word, Word, Word]);
            if (mark is not null && every > 0 && i % every == 0) tokens.Add(mark.Value);
            if (i < count) tokens.Add(Space);
        }

        return [.. tokens];
    }

    [Fact]
    public void ASentenceWithinTheLimitIsOnePiece()
    {
        int[] tokens = Words(5);

        SegmentLimit.Split(tokens, 96).Should().ContainSingle().Which.Should().Equal(tokens);
    }

    [Fact]
    public void NoPieceIsLongerThanTheLimit()
    {
        List<int[]> pieces = SegmentLimit.Split(Words(200), 40);

        pieces.Should().HaveCountGreaterThan(1);
        pieces.Should().OnlyContain(piece => piece.Length <= 40);
    }

    [Fact]
    public void EveryTokenThatIsNotASpaceIsKept()
    {
        int[] tokens = Words(120, Comma, 7);

        int kept = SegmentLimit.Split(tokens, 50).Sum(piece => piece.Count(t => t != Space));

        kept.Should().Be(tokens.Count(t => t != Space));
    }

    [Fact]
    public void ACutPrefersTheEndOfASentenceToAComma()
    {
        // Words 1-9 end in a comma at every third word, and the tenth ends the sentence. The limit lands
        // after the sentence's end, so the cut falls on the full stop rather than on the last comma.
        int[] tokens = [.. Words(10, Period, 10), Space, .. Words(10)];
        int limit = Words(10, Period, 10).Length + 5;

        List<int[]> pieces = SegmentLimit.Split(tokens, limit);

        pieces[0][^1].Should().Be(Period);
    }

    [Fact]
    public void ACutPrefersACommaToAWordBoundary()
    {
        int[] tokens = Words(60, Comma, 6);

        List<int[]> pieces = SegmentLimit.Split(tokens, 60);

        pieces.Take(pieces.Count - 1).Should().OnlyContain(piece => piece.Last() == Comma);
    }

    [Fact]
    public void ATextWithNoBreakIsCutAtAWordBoundary()
    {
        List<int[]> pieces = SegmentLimit.Split(Words(80), 50);

        pieces.Should().OnlyContain(piece => piece.First() == Word && piece.Last() == Word);
    }

    [Fact]
    public void NothingYieldsNoPieces()
    {
        SegmentLimit.Split([], 96).Should().BeEmpty();
        SegmentLimit.Split([Space, Space], 96).Should().BeEmpty();
    }
}
