using KokoroSharp.Processing;

namespace TheKrystalShip.Voice.Engine.Kokoro;

/// <summary>
/// Cuts a sentence's tokens into pieces no longer than a limit.
/// </summary>
internal static class SegmentLimit
{
    private static readonly int Newline = Tokenizer.Vocab['\n'];
    private static readonly int Space = Tokenizer.Vocab[' '];

    // Strongest cut first: the end of a sentence, then a comma, then a word boundary.
    private static readonly int[][] Preference =
    [
        [Tokenizer.Vocab['.'], Tokenizer.Vocab['!'], Tokenizer.Vocab['?'], Tokenizer.Vocab[':']],
        [Tokenizer.Vocab[',']],
        [Space],
    ];

    public static List<int[]> Split(int[] tokens, int limit)
    {
        var pieces = new List<int[]>();
        int start = 0;

        while (start < tokens.Length)
        {
            if (tokens[start] == Space || tokens[start] == Newline)
            {
                start++;
                continue;
            }

            int end = Math.Min(tokens.Length, start + limit);
            int newline = Array.IndexOf(tokens, Newline, start, end - start);
            if (newline >= 0)
            {
                end = newline + 1;
            }
            else if (end < tokens.Length)
            {
                end = CutBefore(tokens, start, end);
            }

            int last = end;
            while (last > start && (tokens[last - 1] == Space || tokens[last - 1] == Newline)) last--;
            if (last > start) pieces.Add(tokens[start..last]);

            start = end;
        }

        return pieces;
    }

    private static int CutBefore(int[] tokens, int start, int end)
    {
        foreach (int[] cuts in Preference)
        {
            int at = Array.FindLastIndex(tokens, end - 1, end - start, t => Array.IndexOf(cuts, t) >= 0);
            if (at >= start) return at + 1;
        }

        return end;
    }
}
