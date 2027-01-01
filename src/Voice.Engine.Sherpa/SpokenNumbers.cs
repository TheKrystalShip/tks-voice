using System.Globalization;
using System.Text.RegularExpressions;

namespace TheKrystalShip.Voice.Engine.Sherpa;

/// <summary>
/// Numbers written the way people type them, out of the words Peel Listen 1 writes: "fifty three" is 53, and "seven thirty
/// pm" is 7:30 pm.
/// </summary>
/// <remarks>
/// <para>
/// A port of Peel's own <c>to_digits</c>, rule for rule, so the daemon writes what Peel's wrapper writes. Numbers under ten
/// stay words unless a unit, a time, or another number beside them calls for digits, and a name the host listens for is
/// never rewritten. A number never runs on past a comma or a full stop.
/// </para>
/// <para>
/// One departure: ten thousand and more is written without a thousands separator, because a reader of these transcripts
/// takes a comma between digits for a decimal point.
/// </para>
/// </remarks>
internal static partial class SpokenNumbers
{
    private static readonly string[] OnesWords =
        ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
         "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"];

    private static readonly string[] TensWords = ["twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"];

    private static readonly HashSet<string> Digit = [.. OnesWords[..10]];

    private static readonly Dictionary<string, int> Value = Values();

    private static readonly Dictionary<string, long> Scale =
        new() { ["thousand"] = 1_000, ["million"] = 1_000_000, ["billion"] = 1_000_000_000 };

    private static readonly Dictionary<string, int> Place = Places();

    private static readonly Dictionary<string, int> Decade =
        TensWords.ToDictionary(w => w[..^1] + "ies", w => Value[w]);

    private static readonly HashSet<string> Months =
        [.. "january february march april may june july august september october november december".Split(' ')];

    private static readonly HashSet<string> Units =
        [.. ("seconds minutes hours degrees miles kilometers meters feet inches pounds ounces grams kilograms cups tablespoons "
             + "teaspoons liters litres gallons quarts pints megabytes gigabytes minute hour second cents degree percent dollars").Split(' ')];

    private static readonly HashSet<string> Clock = ["am", "pm", "o'clock"];

    private static readonly HashSet<string> BeforeTime =
        [.. "at for to by until till from around about before after it's is".Split(' ')];

    private static readonly HashSet<string> Labels =
        [.. "number chapter episode season page room channel level step volume route highway".Split(' ')];

    private static readonly HashSet<string> Sums = [.. "plus minus times divided multiplied".Split(' ')];

    private static readonly HashSet<string> Links =
        [.. "and or to by plus minus times over than".Split(' '), "divided by", "multiplied by"];

    // Twenty One Pilots, Forty Niners, twenty something.
    private static readonly HashSet<string> Names = ["pilots", "niners", "something", "somethings"];

    /// <summary>The text with its numbers written as digits.</summary>
    /// <param name="text">What was said, with its casing and punctuation.</param>
    /// <param name="keep">Phrases to leave as they are, such as the names the host listens for.</param>
    public static string ToDigits(string text, IEnumerable<string> keep) => new Pass(text, keep).Run();

    private static Dictionary<string, int> Values()
    {
        var value = new Dictionary<string, int>();
        for (int i = 0; i < OnesWords.Length; i++) value[OnesWords[i]] = i;
        for (int i = 0; i < TensWords.Length; i++) value[TensWords[i]] = 20 + 10 * i;
        return value;
    }

    private static Dictionary<string, int> Places()
    {
        string[] first =
            ("first second third fourth fifth sixth seventh eighth ninth tenth eleventh twelfth thirteenth fourteenth "
             + "fifteenth sixteenth seventeenth eighteenth nineteenth").Split(' ');
        var place = new Dictionary<string, int>();
        for (int i = 0; i < first.Length; i++) place[first[i]] = i + 1;
        foreach (string tens in TensWords) place[tens[..^1] + "ieth"] = Value[tens];
        return place;
    }

    private static int ValueOr(string word, int otherwise) => Value.TryGetValue(word, out int v) ? v : otherwise;

    [GeneratedRegex(@"^(.*?)([.,?!]*)$", RegexOptions.Singleline)]
    private static partial Regex WordAndMarks();

    [GeneratedRegex(@"^[\d,]+$")]
    private static partial Regex Plain();

    /// <summary>One text, with the state of the port's closures.</summary>
    private sealed class Pass
    {
        private readonly (string Word, string Marks)[] _parts;
        private readonly string[] _w;
        private readonly bool[] _end;
        private readonly HashSet<int> _kept = [];

        public Pass(string text, IEnumerable<string> keep)
        {
            _parts = [.. text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(word =>
            {
                Match m = WordAndMarks().Match(word);
                return (m.Groups[1].Value, m.Groups[2].Value);
            })];
            _w = [.. _parts.Select(p => p.Word.ToLowerInvariant()), "", "", "", ""];
            _end = [.. _parts.Select(p => p.Marks.Length > 0), true, true, true, true];

            foreach (string phrase in keep)
            {
                string[] k = phrase.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (k.Length == 0) continue;
                for (int i = 0; i < _parts.Length; i++)
                {
                    if (i + k.Length > _w.Length) break;
                    bool match = true;
                    for (int n = 0; n < k.Length && match; n++) match = _w[i + n] == k[n];
                    if (match) for (int n = 0; n < k.Length; n++) _kept.Add(i + n);
                }
            }
        }

        // Python reads a list at a negative index from its end, and the padding makes every end a stop.
        private string W(int i) => i < 0 ? _w[^1] : i < _w.Length ? _w[i] : "";

        private bool End(int i) => i < 0 ? _end[^1] : i >= _end.Length || _end[i];

        private string Follows(int j) => End(j - 1) ? "" : W(j);

        // 0 to 99.
        private (int V, int Next)? Small(int i)
        {
            if (!Value.TryGetValue(W(i), out int v)) return null;
            int next = ValueOr(Follows(i + 1), 0);
            if (v >= 20 && next is > 0 and < 10) return (v + Value[W(i + 1)], i + 2);
            return (v, i + 1);
        }

        // The small number that continues one ending before j, with or without "and".
        private (int V, int Next)? After(int j)
        {
            int a = j + (Follows(j) == "and" && !End(j) ? 1 : 0);
            (int V, int Next)? more = End(j - 1) ? null : Small(a);
            return more is { V: not 0 } m && Follows(m.Next) != "hundred" ? more : null;
        }

        private (long Total, int Next)? Number(int i)
        {
            long total = 0;
            int j = i;
            long limit = 1_000_000_000_000;
            while (true)
            {
                (int V, int Next)? part = j == i || !End(j - 1) ? Small(j) : null;
                if (j > i && part is null && Follows(j) == "and" && !End(j))
                {
                    part = Small(j + 1);
                    if (part is { } p && Follows(p.Next) == "hundred") part = null;
                }

                if (part is null) return j > i ? (total, j) : null;

                long v = part.Value.V;
                int k = part.Value.Next;
                if (v != 0 && Follows(k) == "hundred")
                {
                    v *= 100;
                    k++;
                    if (After(k) is { } more)
                    {
                        v += more.V;
                        k = more.Next;
                    }
                }

                long scale = Scale.TryGetValue(Follows(k), out long s) ? s : 0;
                if (v != 0 && scale > 0 && scale < limit)
                {
                    total += v * scale;
                    j = k + 1;
                    limit = scale;
                    continue;
                }

                return v < limit && (v != 0 || total == 0) ? (total + v, k) : (total, j);
            }
        }

        private static string Write(long v)
        {
            foreach (string name in (string[])["billion", "million"])
            {
                if (v >= Scale[name] && v % Scale[name] == 0) return $"{v / Scale[name]} {name}";
            }

            return v.ToString(CultureInfo.InvariantCulture);
        }

        private static string Ordinal(long v) =>
            v.ToString(CultureInfo.InvariantCulture)
            + (v % 100 is 11 or 12 or 13 ? "th" : (v % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

        private string Words(int from, int to) => string.Join(' ', _parts[from..System.Math.Min(to, _parts.Length)].Select(p => p.Word));

        // (text, next word, sure) for whatever starts at word i; sure is null when it depends on the neighbours.
        private (string Text, int Next, bool? Sure)? Find(int i)
        {
            string before = i == 0 || End(i - 1) ? "" : W(i - 1);
            bool dated = Months.Contains(before)
                || before == "the" && Place.ContainsKey(W(i)) && Follows(i + 1) == "of" && Months.Contains(W(i + 2));
            if (Place.TryGetValue(W(i), out int placed) && (dated || placed >= 10))
                return (Ordinal(placed), i + 1, true);
            if (TensWords.Contains(W(i)) && Place.TryGetValue(Follows(i + 1), out int unit) && unit is > 0 and < 10)
            {
                if (W(i + 1) != "second" || Months.Contains(before) || before == "the" && (End(i + 1) || W(i + 2) == "of"))
                    return (Ordinal(Value[W(i)] + Place[W(i + 1)]), i + 2, true);
            }

            int run = i;
            while (Digit.Contains(W(run)) || run > i && W(run) == "oh")
            {
                run++;
                if (End(run - 1)) break;
            }

            int[] said = [.. Enumerable.Range(i, run - i).Select(x => W(x) == "oh" ? 0 : Value[W(x)])];
            bool sums = Sums.Contains(before) || before == "by" && i > 1 && Sums.Contains(W(i - 2));
            if (said.Length > 2 && (said.SequenceEqual([9, 1, 1]) || Units.Contains(Follows(run))
                || said.Length > 3 && !said.SequenceEqual(Enumerable.Range(said[0], said.Length))))
                return (string.Concat(said), run, true);

            bool few = W(i) == "a" && (Follows(i + 1) == "hundred" || Scale.ContainsKey(Follows(i + 1)));
            if (few) _w[i] = "one";
            (long Total, int Next)? got = Number(i);
            if (few) _w[i] = "a";
            if (got is null) return null;

            (long v, int j) = got.Value;
            string nxt = Follows(j);
            (int V, int Next)? two = End(j - 1) ? null : Small(j);
            if (W(j) == "oh" && !End(j - 1) && !End(j) && ValueOr(W(j + 1), 0) is > 0 and < 10)
                two = (Value[W(j + 1)], j + 2);
            if (v is >= 17 and <= 20 && j == i + 1 && Decade.TryGetValue(nxt, out int decade))
                return ($"{v}{decade}s", j + 1, true);
            if (v is >= 11 and <= 20 && nxt == "hundreds")
                return ($"{v}00s", j + 1, true);
            if (two is { } t && j == i + 1 && (t.V >= 10 || W(j) == "oh") && !Value.ContainsKey(Follows(t.Next)))
            {
                bool clock = Clock.Contains(Follows(t.Next));
                bool measured = Units.Contains(Follows(t.Next));
                if (v is >= 1 and <= 12 && t.V < 60 && (clock || BeforeTime.Contains(before) && !(measured || sums)))
                    return ($"{v}:{t.V:00}", t.Next, true);
                if (v is >= 1 and <= 9 && (measured || sums || Sums.Contains(Follows(t.Next))))
                {
                    // "one seventy eight meters" is 178.
                    v = v * 100 + t.V;
                    j = t.Next;
                    two = null;
                    nxt = Follows(j);
                }
                else if (v is >= 17 and <= 20 && !measured)
                {
                    return ($"{v}{t.V:00}", t.Next, true);
                }
            }

            if (two is not null || Names.Contains(nxt))
            {
                // "three fifty" could mean many things, so the words stay.
                while (two is { } more)
                {
                    j = more.Next;
                    two = End(j - 1) ? null : Small(j);
                }

                return (Words(i, j), j, null);
            }

            string written = Write(v);
            bool sure = v >= 10 || Labels.Contains(before) || Clock.Contains(nxt) || Units.Contains(nxt) && v != 1;
            if (nxt is "point" or "dot" && !End(j))
            {
                int k = j + 1;
                string tail = "";
                while (Digit.Contains(W(k)) || W(k) == "oh")
                {
                    tail += W(k) == "oh" ? "0" : Value[W(k)].ToString(CultureInfo.InvariantCulture);
                    k++;
                    if (End(k - 1)) break;
                }

                if (tail.Length == 0 && Small(k) is { } tens)
                {
                    tail = tens.V.ToString(CultureInfo.InvariantCulture);
                    k = tens.Next;
                }

                if (tail.Length > 0)
                {
                    written = $"{written}.{tail}";
                    j = k;
                    sure = true;
                    if (Scale.ContainsKey(Follows(j)))
                    {
                        written = $"{written} {W(j)}";
                        j++;
                    }
                }
            }

            if (Follows(j) == "percent") return (written + "%", j + 1, true);
            if (Follows(j) is "dollars" or "dollar")
            {
                j++;
                if (After(j) is { } cents && Follows(cents.Next) is "cents" or "cent" && Plain().IsMatch(written))
                    return ($"${written}.{cents.V:00}", cents.Next + 1, true);
                return ("$" + written, j, true);
            }

            if (few && j == i + 2) return ($"{_parts[i].Word} {_parts[i + 1].Word}", j, null);
            return (written, j, sure);
        }

        public string Run()
        {
            // [text, first word, next word, sure]
            var found = new List<Found>();
            int i = 0;
            while (i < _parts.Length)
            {
                (string Text, int Next, bool? Sure)? got = _kept.Contains(i) ? null : Find(i);
                found.Add(got is { } g ? new Found(g.Text, i, g.Next, g.Sure) : new Found(_parts[i].Word, i, i + 1, null));
                i = found[^1].Next;
            }

            // "five or fifteen" should not become "five or 15".
            List<Found> numbers = [.. found.Where(f => f.Sure is not null)];
            foreach (List<Found> order in (List<Found>[])[numbers, [.. Enumerable.Reverse(numbers)]])
            {
                for (int n = 0; n + 1 < order.Count; n++)
                {
                    Found a = order[n], b = order[n + 1];
                    (Found first, Found last) = a.First <= b.First ? (a, b) : (b, a);
                    string[] between = first.Next < last.First ? _w[first.Next..last.First] : [];
                    bool linked = Links.Contains(string.Join(' ', between))
                        || between.Length > 0 && Units.Contains(between[0]) && (between.Length == 1 || between is [_, "and"]);
                    bool stopped = false;
                    for (int e = first.Next - 1; e < last.First; e++) stopped |= End(e);
                    if (a.Sure == true && b.Sure == false && linked && !stopped) b.Sure = true;
                }
            }

            return string.Join(' ', found.Select(f => (f.Sure == false ? Words(f.First, f.Next) : f.Text) + _parts[f.Next - 1].Marks));
        }

        private sealed class Found(string text, int first, int next, bool? sure)
        {
            public string Text { get; } = text;
            public int First { get; } = first;
            public int Next { get; } = next;
            public bool? Sure { get; set; } = sure;
        }
    }
}
