using System.Text;
using System.Text.RegularExpressions;

using TheKrystalShip.Voice;

namespace TheKrystalShip.Voice.Engine.Sherpa;

/// <summary>
/// Peel Listen 1 writes in lower case, with marks for what is not a word: <c>&lt;cap&gt;</c> after a word that starts with a
/// capital, <c>&lt;upp&gt;</c> after one in capitals, <c>&lt;.&gt;</c>, <c>&lt;,&gt;</c> and <c>&lt;?&gt;</c> after a word the
/// mark ends. This turns them into text, as Peel's own wrapper does.
/// </summary>
internal static partial class PeelMarks
{
    /// <summary>The text the marks describe: "hey &lt;cap&gt; peel &lt;cap&gt; &lt;,&gt;" is "Hey Peel,".</summary>
    public static string Apply(string raw)
    {
        var words = new List<string>();
        foreach (string piece in Mark().Replace(raw, " $1 ").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Change(words, piece) && piece is not ("<unk>" or "<cap>" or "<upp>")) words.Add(piece);
        }

        return string.Join(' ', words);
    }

    /// <summary>
    /// Applies <paramref name="piece"/> to the last of <paramref name="words"/> when it is a mark that changes a word. True
    /// when it was such a mark, whether or not there was a word to change.
    /// </summary>
    public static bool Change(List<string> words, string piece)
    {
        switch (piece)
        {
            case "<cap>":
                if (words.Count > 0) words[^1] = Capitalised(words[^1]);
                return true;
            case "<upp>":
                if (words.Count > 0) words[^1] = words[^1].ToUpperInvariant();
                return true;
            case "<.>" or "<,>" or "<?>":
                if (words.Count > 0) words[^1] += piece[1];
                return true;
            default:
                return false;
        }
    }

    /// <summary>Whether a piece of the model's output is a mark rather than part of a word.</summary>
    public static bool IsMark(string piece) => piece.Length > 2 && piece[0] == '<' && piece[^1] == '>';

    // The first lower-case letter in capitals.
    private static string Capitalised(string word)
    {
        for (int i = 0; i < word.Length; i++)
        {
            if (word[i] is >= 'a' and <= 'z') return string.Concat(word.AsSpan(0, i), char.ToUpperInvariant(word[i]).ToString(), word.AsSpan(i + 1));
        }

        return word;
    }

    [GeneratedRegex("(<[^<> ]+>)")]
    private static partial Regex Mark();
}

/// <summary>
/// The names to expect, as Peel Listen 1 takes them: lower case, letters, apostrophes and spaces alone.
/// </summary>
/// <remarks>
/// A name with a number in it keeps the number as the words it is said as, so "Left 4 Dead 2" is listened for as "left four
/// dead two" rather than as "left dead".
/// </remarks>
internal static partial class PeelWords
{
    private static readonly string[] Ones =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
         "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];

    private static readonly string[] Tens = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    /// <summary>Each term as Peel listens for it, in order, without the empty ones or repeats.</summary>
    public static IReadOnlyList<string> From(IEnumerable<string> terms)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var words = new List<string>();
        foreach (string term in terms)
        {
            string spelled = Digits().Replace(term, m => ' ' + Spoken(m.Value) + ' ');
            string cleaned = string.Join(' ', NotLetters().Replace(spelled.ToLowerInvariant(), " ")
                .Split(' ', StringSplitOptions.RemoveEmptyEntries));
            if (cleaned.Length > 0 && seen.Add(cleaned)) words.Add(cleaned);
        }

        return words;
    }

    /// <summary>A number as it is said: whole below a thousand, digit by digit above.</summary>
    internal static string Spoken(string digits)
    {
        if (digits.Length > 3 || digits.Length > 1 && digits[0] == '0')
            return string.Join(' ', digits.Select(d => Ones[d - '0']));

        int n = int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture);
        var parts = new List<string>();
        if (n >= 100)
        {
            parts.Add(Ones[n / 100]);
            parts.Add("hundred");
            n %= 100;
            if (n == 0) return string.Join(' ', parts);
        }

        if (n < 20) parts.Add(Ones[n]);
        else
        {
            parts.Add(Tens[n / 10]);
            if (n % 10 != 0) parts.Add(Ones[n % 10]);
        }

        return string.Join(' ', parts);
    }

    [GeneratedRegex("[0-9]+")]
    private static partial Regex Digits();

    [GeneratedRegex("[^a-z' ]")]
    private static partial Regex NotLetters();
}

/// <summary>
/// A recording longer than Peel Listen 1 reads whole, cut where it is quietest.
/// </summary>
/// <remarks>
/// The model leaves out words past thirty seconds, so anything longer than 25 s is cut at its quietest fifth of a second
/// between 15 and 25 s from its start, and so on for what is left, as Peel's own wrapper does.
/// </remarks>
internal static class QuietCuts
{
    private const int Rate = 16000;
    private const int Shortest = 15;
    private const int Longest = 25;

    /// <summary>The pieces of <paramref name="samples"/>, in order; the whole of it when it is short enough.</summary>
    public static IEnumerable<ArraySegment<float>> Of(float[] samples)
    {
        int at = 0;
        while (samples.Length - at > Longest * Rate)
        {
            const int step = Rate / 5;
            int from = at + Shortest * Rate;
            int window = (Longest - Shortest) * Rate;
            int quietest = 0;
            double least = double.MaxValue;
            for (int i = 0, k = 0; i < window - step; i += step / 2, k++)
            {
                double sum = 0;
                for (int j = 0; j < step; j++) sum += (double)samples[from + i + j] * samples[from + i + j];
                double loud = sum / step;
                if (loud < least)
                {
                    least = loud;
                    quietest = k;
                }
            }

            int cut = Shortest * Rate + quietest * (step / 2) + step / 2;
            yield return new ArraySegment<float>(samples, at, cut);
            at += cut;
        }

        if (samples.Length > at) yield return new ArraySegment<float>(samples, at, samples.Length - at);
    }

    /// <summary>A piece padded with silence to one second, the least the model reads.</summary>
    public static float[] Padded(ArraySegment<float> piece)
    {
        var padded = new float[Math.Max(piece.Count, Rate)];
        piece.AsSpan().CopyTo(padded);
        return padded;
    }
}

/// <summary>
/// The words of a scan, each placed in time, out of the model's tokens.
/// </summary>
/// <remarks>
/// <para>
/// A transducer places each token at the moment it starts and gives no end, so a word ends where the next one starts, and
/// the last where the audio ends. <see cref="SpeechScan.StartOf"/> takes the end of the word before a phrase as the
/// phrase's start, which is then the start of the phrase's first token.
/// </para>
/// <para>
/// Each word carries a leading space and its own punctuation, so the scan's text is its words joined and a position in the
/// text is a position in the words.
/// </para>
/// </remarks>
internal static class ScanWords
{
    /// <summary>The scan of one window.</summary>
    /// <param name="tokens">
    /// The model's tokens and the second each starts at, as sherpa-onnx gives them: a piece that starts a word starts with
    /// a space, and the space alone is a piece of its own when what follows it is a mark or letters that start no piece.
    /// </param>
    /// <param name="audioMs">How long the window is.</param>
    public static SpeechScan From(IReadOnlyList<(string Token, float Start)> tokens, int audioMs)
    {
        var words = new List<string>();
        var starts = new List<int>();
        int? boundary = null;
        foreach ((string token, float start) in tokens)
        {
            int at = (int)System.Math.Round(start * 1000);
            if (PeelMarks.IsMark(token))
            {
                PeelMarks.Change(words, token);
                boundary = null;
                continue;
            }

            bool starting = token.Length > 0 && (char.IsWhiteSpace(token[0]) || token[0] == '▁');
            string letters = token.TrimStart(' ', '▁');
            if (letters.Length == 0)
            {
                if (starting) boundary ??= at;
                continue;
            }

            if (starting || boundary is not null || words.Count == 0)
            {
                words.Add(letters);
                starts.Add(boundary ?? at);
            }
            else
            {
                words[^1] += letters;
            }

            boundary = null;
        }

        var spoken = new List<SpokenToken>(words.Count);
        var text = new StringBuilder();
        for (int i = 0; i < words.Count; i++)
        {
            string written = ' ' + words[i];
            int end = i + 1 < words.Count ? starts[i + 1] : Math.Max(starts[i], audioMs);
            spoken.Add(new SpokenToken(written, starts[i], end));
            text.Append(written);
        }

        return new SpeechScan(text.ToString(), spoken);
    }
}
