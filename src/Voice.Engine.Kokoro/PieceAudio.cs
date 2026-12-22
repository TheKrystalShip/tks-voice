using KokoroSharp;
using KokoroSharp.Core;
using KokoroSharp.Processing;

namespace TheKrystalShip.Voice.Engine.Kokoro;

/// <summary>
/// What a model made of one piece of a sentence, as the audio a listener is given.
/// </summary>
/// <remarks>
/// The model's silence at each end is trimmed and the pause its last mark of punctuation calls for is put
/// after it, so the gap between two pieces is the punctuation's and not whatever the model left there.
/// </remarks>
internal static class PieceAudio
{
    private static readonly KokoroTTSPipelineConfig Pauses = new();

    /// <summary>24kHz mono signed 16-bit PCM.</summary>
    public static byte[] From(float[] samples, int[] tokens)
    {
        byte[] audio = KokoroPlayback.GetBytes(KokoroPlayback.PostProcessSamples(samples));

        if (tokens.Length == 0 || !Tokenizer.PunctuationTokens.Contains(tokens[^1])) return audio;

        float pause = Pauses.SecondsOfPauseBetweenProperSegments[Tokenizer.TokenToChar[tokens[^1]]];
        return [.. audio, .. KokoroPlayback.GetBytes(new float[(int)(pause * KokoroPlayback.waveFormat.SampleRate)])];
    }
}
