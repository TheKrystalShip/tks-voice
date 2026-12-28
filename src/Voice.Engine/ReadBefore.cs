using System.Runtime.InteropServices;

namespace TheKrystalShip.Voice.Engine;

/// <summary>
/// The last recording that was read whole and what it said, for the same one with a little more quiet at its end.
/// </summary>
/// <remarks>
/// Whoever cuts a sentence at a silence has all of its words before the silence is long enough. It can have them read at the first quiet, and by the
/// time the sentence is known to be over the answer is there. The two recordings differ by nothing but that quiet, so what comes second finds its
/// answer here, whoever asks. Kept for a moment, and never longer: it is what somebody said.
/// </remarks>
internal sealed class ReadBefore(TimeProvider clock)
{
    /// <summary>The most quiet that may have come since, in bytes: a quarter of a second of 16 kHz 16-bit audio.</summary>
    public const int MostQuiet = 16000 * 2 / 4;

    /// <summary>How long it is kept.</summary>
    public static readonly TimeSpan Kept = TimeSpan.FromSeconds(2);

    // Quiet is this much of the loudest tenth of a second of the recording, or less.
    private const double Quiet = 0.2;
    private const int Tenth = 1600;

    private byte[] _pcm = [];
    private string _vocabulary = "";
    private string _text = "";
    private long _at;

    public void Keep(byte[] pcm, string vocabulary, string text) => (_pcm, _vocabulary, _text, _at) = (pcm, vocabulary, text, clock.GetTimestamp());

    /// <summary>What <paramref name="pcm"/> says, when it is the last recording and quiet; null when it has to be read.</summary>
    public string? Of(byte[] pcm, string vocabulary)
    {
        if (_pcm.Length > 0 && clock.GetElapsedTime(_at) > Kept) _pcm = [];
        if (_pcm.Length == 0 || vocabulary != _vocabulary || pcm.Length < _pcm.Length || pcm.Length - _pcm.Length > MostQuiet || !pcm.AsSpan().StartsWith(_pcm))
            return null;

        ReadOnlySpan<short> samples = MemoryMarshal.Cast<byte, short>(pcm);
        ReadOnlySpan<short> since = samples[(_pcm.Length / 2)..];
        double loudest = 0;
        for (int i = 0; i < samples.Length; i += Tenth)
            loudest = Math.Max(loudest, Loudness(samples.Slice(i, Math.Min(Tenth, samples.Length - i))));
        return Loudness(since) <= loudest * Quiet ? _text : null;
    }

    private static double Loudness(ReadOnlySpan<short> samples)
    {
        if (samples.Length == 0) return 0;
        double sum = 0;
        foreach (short s in samples) sum += (double)s * s;
        return Math.Sqrt(sum / samples.Length);
    }
}
