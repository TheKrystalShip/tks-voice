using TheKrystalShip.Voice.Engine.Whisper;
using FluentAssertions;

using TheKrystalShip.Voice.Engine;

using Xunit;

namespace Voice.Tests;

public sealed class CardRoomTests
{
    [Fact]
    public void APassStartsWhenTheCardHasWhatItNeeds()
    {
        var room = new CardRoom(() => 400, 320);

        room.Enough(out int? free).Should().BeTrue();
        free.Should().Be(400);
    }

    [Fact]
    public void APassIsTurnedAwayWhenTheCardHasLess()
    {
        var room = new CardRoom(() => 319, 320);

        room.Enough(out int? free).Should().BeFalse();
        free.Should().Be(319);
    }

    [Fact]
    public void APassStartsWhenTheCardCannotBeRead()
    {
        var room = new CardRoom(() => null, 320);

        room.Enough(out int? free).Should().BeTrue();
        free.Should().BeNull();
    }

    [Fact]
    public void TheCardIsReadAtEveryPassBecauseWhatIsFreeMoves()
    {
        int free = 100;
        var room = new CardRoom(() => free, 320);

        room.Enough(out _).Should().BeFalse();
        free = 900;
        room.Enough(out _).Should().BeTrue();
    }
}
