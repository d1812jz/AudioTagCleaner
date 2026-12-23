using System.Text;

namespace AudioTagCleaner.Services;

/// <summary>Приближенная транслитерация для сравнения "Vishe" ↔ "Выше", "Nyusha" ↔ "Нюша".</summary>
public static class Transliterator
{
    // Порядок важен: сначала диграфы, потом одиночные буквы
    public static bool HasCyrillic(string s) => s.Any(c => c is >= '\u0400' and <= '\u04FF');
    private static readonly (string From, string To)[] LatToCyr =
    [
        ("shch", "щ"), ("sch", "щ"), ("zh", "ж"), ("ch", "ч"), ("sh", "ш"), ("kh", "х"),
        ("ts", "ц"), ("yu", "ю"), ("ju", "ю"), ("ya", "я"), ("ja", "я"), ("yo", "ё"), ("jo", "ё"),
        ("a", "а"), ("b", "б"), ("c", "к"), ("d", "д"), ("e", "е"), ("f", "ф"), ("g", "г"),
        ("h", "х"), ("i", "и"), ("j", "й"), ("k", "к"), ("l", "л"), ("m", "м"), ("n", "н"),
        ("o", "о"), ("p", "п"), ("q", "к"), ("r", "р"), ("s", "с"), ("t", "т"), ("u", "у"),
        ("v", "в"), ("w", "в"), ("x", "кс"), ("y", "ы"), ("z", "з")
    ];

    private static readonly Dictionary<char, string> CyrToLat = new()
    {
        ['а'] = "a",
        ['б'] = "b",
        ['в'] = "v",
        ['г'] = "g",
        ['д'] = "d",
        ['е'] = "e",
        ['ё'] = "e",
        ['ж'] = "zh",
        ['з'] = "z",
        ['и'] = "i",
        ['й'] = "y",
        ['к'] = "k",
        ['л'] = "l",
        ['м'] = "m",
        ['н'] = "n",
        ['о'] = "o",
        ['п'] = "p",
        ['р'] = "r",
        ['с'] = "s",
        ['т'] = "t",
        ['у'] = "u",
        ['ф'] = "f",
        ['х'] = "h",
        ['ц'] = "ts",
        ['ч'] = "ch",
        ['ш'] = "sh",
        ['щ'] = "sch",
        ['ъ'] = "",
        ['ы'] = "y",
        ['ь'] = "",
        ['э'] = "e",
        ['ю'] = "yu",
        ['я'] = "ya"
    };

    public static string ToCyrillic(string s)
    {
        s = s.ToLowerInvariant();
        foreach (var (from, to) in LatToCyr) s = s.Replace(from, to);
        return s;
    }

    public static string ToLatin(string s)
    {
        var sb = new StringBuilder(s.Length * 2);
        foreach (var c in s.ToLowerInvariant())
            sb.Append(CyrToLat.TryGetValue(c, out var m) ? m : c.ToString());
        return sb.ToString();
    }
}

/// <summary>Схожесть строк 0..1: Левенштейн + транслитерация в обе стороны.</summary>
public static class TextSimilarity
{
    public static bool HasCyrillic(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return false;

        foreach (var c in text)
        {
            if (c is >= '\u0400' and <= '\u04FF')
                return true;
        }

        return false;
    }

    public static double Score(string a, string b)
    {
        var na = Norm(a);
        var nb = Norm(b);
        if (na.Length == 0 || nb.Length == 0) return 0;
        return Math.Max(
            Ratio(na, nb),
            Math.Max(
                Math.Max(Ratio(Norm(Transliterator.ToCyrillic(na)), nb),
                         Ratio(na, Norm(Transliterator.ToCyrillic(nb)))),
                Math.Max(Ratio(Norm(Transliterator.ToLatin(na)), nb),
                         Ratio(na, Norm(Transliterator.ToLatin(nb))))));
    }

    private static string Norm(string s) =>
        new(s.ToLowerInvariant().Replace('ё', 'е').Where(char.IsLetterOrDigit).ToArray());

    private static double Ratio(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return 0;
        if (a == b) return 1;
        return 1.0 - (double)Levenshtein(a, b) / Math.Max(a.Length, b.Length);
    }

    private static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var cur = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++) prev[j] = j;
        for (var i = 1; i <= a.Length; i++)
        {
            cur[0] = i;
            for (var j = 1; j <= b.Length; j++)
                cur[j] = Math.Min(Math.Min(prev[j] + 1, cur[j - 1] + 1),
                                  prev[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
            (prev, cur) = (cur, prev);
        }
        return prev[b.Length];
    }
}