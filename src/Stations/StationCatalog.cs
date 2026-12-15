using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace IsraelRailMcp.Stations;

/// <summary>
/// The station list, taken from Better Rail's shared stations package (packages/stations in better-rail/app),
/// with a forgiving search over every name, alias and the Hebrew names as typed on an English keyboard.
/// </summary>
public sealed partial class StationCatalog
{
    private const double MinScore = 0.45;
    private const double ClearLead = 0.08;

    private static readonly Dictionary<char, char> HebrewKeys = new()
    {
        ['ק'] = 'e', ['ר'] = 'r', ['א'] = 't', ['ט'] = 'y', ['ו'] = 'u', ['ן'] = 'i', ['ם'] = 'o', ['פ'] = 'p',
        ['ש'] = 'a', ['ד'] = 's', ['ג'] = 'd', ['כ'] = 'f', ['ע'] = 'g', ['י'] = 'h', ['ח'] = 'j', ['ל'] = 'k',
        ['ך'] = 'l', ['ף'] = ';', ['ז'] = 'z', ['ס'] = 'x', ['ב'] = 'c', ['ה'] = 'v', ['נ'] = 'b', ['מ'] = 'n',
        ['צ'] = 'm', ['ת'] = ',', ['ץ'] = '.'
    };

    private readonly Dictionary<string, Station> byId;
    private readonly List<(Station Station, string[] Keys)> index;

    public StationCatalog(IEnumerable<Station> stations)
    {
        All = stations.ToList();
        byId = All.ToDictionary(s => s.Id);
        index = All.Select(s => (s, Keys(s).ToArray())).ToList();
    }

    public IReadOnlyList<Station> All { get; }

    public static StationCatalog LoadEmbedded()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("stations.json")
            ?? throw new InvalidOperationException("The embedded station list is missing.");
        List<Station> stations = JsonSerializer.Deserialize<List<Station>>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("The embedded station list is empty.");
        return new StationCatalog(stations);
    }

    public Station? ById(string id) => byId.GetValueOrDefault(id.Trim());

    public Station? ById(int id) => byId.GetValueOrDefault(id.ToString(CultureInfo.InvariantCulture));

    /// <summary>Best matches first. An empty query gives nothing.</summary>
    public IReadOnlyList<StationMatch> Search(string query, int limit = 5)
    {
        string q = Normalize(query);
        if (q.Length == 0)
        {
            return [];
        }

        return index
            .Select(e => new StationMatch(e.Station, e.Keys.Max(k => Score(q, k))))
            .Where(m => m.Score >= MinScore)
            .OrderByDescending(m => m.Score)
            .ThenBy(m => m.Station.English, StringComparer.Ordinal)
            .Take(Math.Max(1, limit))
            .ToList();
    }

    /// <summary>
    /// Turns what the user typed (a station id, or a name in any of the four languages) into one station.
    /// Throws <see cref="StationNotFoundException" /> when nothing matches or two stations match about equally well.
    /// </summary>
    public Station Resolve(string input)
    {
        if (string.IsNullOrWhiteSpace(input))
        {
            throw new StationNotFoundException("No station was given.", []);
        }

        if (ById(input) is { } exact)
        {
            return exact;
        }

        IReadOnlyList<StationMatch> matches = Search(input, 5);
        if (matches.Count == 0)
        {
            throw new StationNotFoundException($"No station matches \"{input}\". Use search_stations to find the right name.", []);
        }

        StationMatch best = matches[0];

        // A clear winner: an exact name match, or well ahead of the runner-up.
        if (best.Score >= 0.999 || matches.Count == 1 || (best.Score - matches[1].Score) >= ClearLead)
        {
            return best.Station;
        }

        throw new StationNotFoundException(
            $"\"{input}\" matches more than one station. Pass the station id of the one you mean.",
            matches.TakeWhile(m => (best.Score - m.Score) < ClearLead).ToList());
    }

    internal static string Normalize(string text)
    {
        string decomposed = text.Normalize(NormalizationForm.FormKD);
        StringBuilder sb = new(decomposed.Length);
        foreach (char ch in decomposed)
        {
            // Drop Hebrew points and Latin accents.
            bool isMark = ch is >= '֑' and <= 'ׇ' || CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark;
            if (!isMark)
            {
                sb.Append(ch);
            }
        }

        string s = sb.ToString().ToLowerInvariant();
        s = Quotes().Replace(s, string.Empty);
        s = Separators().Replace(s, " ");
        return Spaces().Replace(s, " ").Trim();
    }

    internal static string HebrewToQwerty(string text) =>
        new(text.Select(c => HebrewKeys.TryGetValue(c, out char k) ? k : c).ToArray());

    private static IEnumerable<string> Keys(Station s)
    {
        IEnumerable<string> names = new[] { s.Hebrew, s.English, s.Russian, s.Arabic }.Concat(s.Alias ?? []);
        foreach (string name in names)
        {
            string n = Normalize(name);
            if (n.Length > 0)
            {
                yield return n;
            }
        }

        // Hebrew names typed with the keyboard left on English, e.g. "השלום" -> "vakuo".
        foreach (string name in new[] { s.Hebrew }.Concat((s.Alias ?? []).Where(HasHebrew)))
        {
            string q = Normalize(HebrewToQwerty(name));
            if (q.Length > 0)
            {
                yield return q;
            }
        }
    }

    private static double Score(string query, string key)
    {
        if (query == key)
        {
            return 1.0;
        }

        double lengthRatio = (double)query.Length / key.Length;
        if (key.StartsWith(query, StringComparison.Ordinal))
        {
            return 0.92 - (0.1 * (1 - lengthRatio));
        }

        if (key.Contains(query, StringComparison.Ordinal))
        {
            return 0.85 - (0.1 * (1 - lengthRatio));
        }

        // Every word of the query begins a word of the name: "tel aviv hagana" -> "tel aviv hahagana".
        string[] queryWords = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string[] keyWords = key.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        int wordHits = queryWords.Count(t => keyWords.Any(k => k.Contains(t, StringComparison.Ordinal)));
        double wordScore = queryWords.Length == 0 ? 0 : 0.8 * wordHits / queryWords.Length;

        return Math.Max(wordScore, Dice(query, key));
    }

    /// <summary>Bigram similarity, forgiving of small spelling differences ("Beer Sheva" vs "Be'er Sheva").</summary>
    private static double Dice(string a, string b)
    {
        a = a.Replace(" ", string.Empty, StringComparison.Ordinal);
        b = b.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (a.Length < 2 || b.Length < 2)
        {
            return 0;
        }

        Dictionary<string, int> grams = [];
        for (int i = 0; i < a.Length - 1; i++)
        {
            string g = a.Substring(i, 2);
            grams[g] = grams.GetValueOrDefault(g) + 1;
        }

        int overlap = 0;
        for (int i = 0; i < b.Length - 1; i++)
        {
            string g = b.Substring(i, 2);
            if (grams.TryGetValue(g, out int c) && c > 0)
            {
                overlap++;
                grams[g] = c - 1;
            }
        }

        return 2.0 * overlap / (a.Length - 1 + b.Length - 1);
    }

    private static bool HasHebrew(string text) => text.Any(c => c is >= '֐' and <= '׿');

    [GeneratedRegex("[׳״'\"’‘`]")]
    private static partial Regex Quotes();

    [GeneratedRegex("[-–—/,.()]+")]
    private static partial Regex Separators();

    [GeneratedRegex("\\s+")]
    private static partial Regex Spaces();
}