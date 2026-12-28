using TheKrystalShip.Voice.Engine;

using Xunit;

namespace Voice.Tests;

public class ReadBeforeTests
{
    private sealed class Hand : TimeProvider
    {
        private long _now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _now;
        public void Pass(TimeSpan time) => _now += time.Ticks;
    }

    private readonly Hand _clock = new();

    private static byte[] Sound(int ms, short level) => [.. Enumerable.Range(0, 16 * ms).SelectMany(i => BitConverter.GetBytes((short)(i % 2 == 0 ? level : -level)))];

    private ReadBefore Read(byte[] pcm)
    {
        var before = new ReadBefore(_clock);
        before.Keep(pcm, "Ketchup", "Stop Ketchup.");
        return before;
    }

    [Fact]
    public void The_same_sentence_with_a_little_more_quiet_is_not_read_again()
    {
        byte[] said = [.. Sound(900, 5000), .. Sound(64, 100)];

        Assert.Equal("Stop Ketchup.", Read(said).Of([.. said, .. Sound(136, 100)], "Ketchup"));
        Assert.Equal("Stop Ketchup.", Read(said).Of(said, "Ketchup"));
    }

    [Fact]
    public void A_sentence_that_went_on_is_read()
    {
        byte[] said = [.. Sound(900, 5000), .. Sound(64, 100)];

        Assert.Null(Read(said).Of([.. said, .. Sound(136, 4000)], "Ketchup"));
        Assert.Null(Read(said).Of([.. said, .. Sound(400, 100)], "Ketchup"));
        Assert.Null(Read(said).Of([.. Sound(900, 4999), .. Sound(200, 100)], "Ketchup"));
        Assert.Null(Read(said).Of(Sound(500, 5000), "Ketchup"));
    }

    [Fact]
    public void Other_names_to_expect_or_a_moment_gone_by_are_read()
    {
        byte[] said = Sound(900, 5000);
        Assert.Null(Read(said).Of(said, "Valheim"));

        ReadBefore before = Read(said);
        _clock.Pass(ReadBefore.Kept + TimeSpan.FromMilliseconds(1));
        Assert.Null(before.Of(said, "Ketchup"));
        Assert.Null(new ReadBefore(_clock).Of([], ""));
    }
}
