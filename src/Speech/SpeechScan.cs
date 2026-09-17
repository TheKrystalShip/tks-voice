namespace TheKrystalShip.Speech;

/// <summary>One token of a scan, and where in the audio whisper placed it.</summary>
/// <param name="Text">The token as whisper wrote it, leading space and all.</param>
/// <param name="StartMs">Milliseconds from the start of the scanned audio.</param>
/// <param name="EndMs">Milliseconds from the start of the scanned audio.</param>
public sealed record SpokenToken(string Text, int StartMs, int EndMs);

/// <summary>
/// What a scan heard: the text, and the tokens it is made of with their times.
/// </summary>
/// <remarks>
/// <para>
/// <b>The text is the tokens joined</b>, so a position in <see cref="Text"/> is a position in the
/// tokens and can be turned into a time without guessing.
/// </para>
/// <para>
/// <b>A token's own start is not a reliable place to cut.</b> Measured on whisper-small against a
/// trigger phrase at a known point: the phrase's first token was placed exactly twice in four, 800 ms
/// early once (whisper pins the first word of a window to the window's start) and 580 ms late once,
/// which would cut the phrase's first two words out of anything read from there. The end of the token
/// before it was right all four times, and that is what <see cref="StartOf"/> answers.
/// </para>
/// </remarks>
public sealed record SpeechScan(string Text, IReadOnlyList<SpokenToken> Tokens)
{
    /// <summary>Nothing heard, or nothing asked.</summary>
    public static SpeechScan Empty { get; } = new(string.Empty, []);

    /// <summary>
    /// The time from which the audio holds the words starting at <paramref name="charIndex"/> in
    /// <see cref="Text"/>: the end of the last token before them, or the start of the audio when they
    /// are the first thing said.
    /// </summary>
    public int StartOf(int charIndex)
    {
        int at = 0;
        int start = 0;

        foreach (SpokenToken token in Tokens)
        {
            at += token.Text.Length;
            if (at > charIndex) break;

            // Punctuation and quotes are tokens too; any token wholly before the words will do.
            start = Math.Max(start, token.EndMs);
        }

        return start;
    }
}
