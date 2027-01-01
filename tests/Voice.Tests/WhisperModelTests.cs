using TheKrystalShip.Voice.Engine.Whisper;
using TheKrystalShip.Voice.Engine;

using Whisper.net.LibraryLoader;

using Xunit;

namespace Voice.Tests;

public class WhisperModelTests
{
    // No model: only that the library which ships has its parameters where they are written.
    [Fact]
    public void The_library_that_ships_is_laid_out_as_it_is_called()
    {
        RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Cpu];
        WhisperModel.Check(WhisperModel.Library(""));
    }
}
