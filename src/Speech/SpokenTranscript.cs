using System.Text;

namespace TheKrystalShip.Speech;

/// <summary>
/// What somebody actually said, out of what the recogniser handed back.
/// </summary>
/// <remarks>
/// <para>
/// <b>Whisper describes sound that is not speech instead of returning nothing for it.</b> A breath, a
/// keyboard or a held microphone comes back as <c>[BLANK_AUDIO]</c>, <c>[MUSIC]</c> or
/// <c>(wind blowing)</c>. Measured on a real channel with four people in it, three of the five things
/// recognised were <c>[BLANK_AUDIO]</c>. Those are notes about the audio rather than words, and a
/// surface that cannot tell the difference hands them on as a request.
/// </para>
/// <para>
/// <b>Cleaned here, for every surface that listens</b>, for the same reason
/// <see cref="SpokenSentences"/> and <see cref="SpokenVocabulary"/> are: which parts of a transcript
/// count as speech is a fact about the recogniser, and two surfaces answering it separately answer it
/// differently.
/// </para>
/// </remarks>
public static class SpokenTranscript
{
    /// <summary>
    /// The transcript with every annotation removed, trimmed. Empty when nothing in it was speech.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Only an annotation that closes is an annotation.</b> Whisper's bracketing is not guaranteed
    /// balanced, and an opener with nothing after it to close it is not the start of a note — it is a
    /// stray character in front of whatever the person said next. Reading it as a note would drop the
    /// rest of the sentence and leave a clean-looking transcript behind: "Hey assistant [restart
    /// factorio" would come back as a bare trigger, which opens a follow-up window instead of doing
    /// anything, and nothing anywhere would say a request had been lost. So a span is removed only when
    /// its closing mark is found, and the brackets left over are dropped as characters on their own.
    /// </para>
    /// <para>
    /// Nested annotations come out whole, innermost first, and square and round brackets are matched
    /// separately — a note in one never closes on the other.
    /// </para>
    /// </remarks>
    public static string Clean(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;

        string text = raw;
        string previous;
        do
        {
            previous = text;
            text = RemoveClosedSpans(text, '[', ']');
            text = RemoveClosedSpans(text, '(', ')');
        }
        while (text != previous);

        // Whatever bracket characters remain had no partner, so they were never notes.
        var builder = new StringBuilder(text.Length);
        foreach (char c in text)
            if (c is not ('[' or ']' or '(' or ')')) builder.Append(c);

        return builder.ToString().Trim();
    }

    /// <summary>
    /// Removes each innermost <paramref name="open"/>…<paramref name="close"/> span holding no further
    /// opener of the same kind. Repeated by the caller until nothing changes, which is what takes nested
    /// annotations out from the inside.
    /// </summary>
    private static string RemoveClosedSpans(string text, char open, char close)
    {
        var builder = new StringBuilder(text.Length);
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] == open)
            {
                int end = -1;
                for (int k = i + 1; k < text.Length; k++)
                {
                    if (text[k] == open) break;          // not innermost: leave it for a later pass
                    if (text[k] == close) { end = k; break; }
                }

                if (end >= 0)
                {
                    i = end + 1;
                    continue;
                }
            }

            builder.Append(text[i]);
            i++;
        }

        return builder.ToString();
    }
}
