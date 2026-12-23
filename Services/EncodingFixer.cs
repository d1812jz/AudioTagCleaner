using System.Text;

namespace AudioTagCleaner.Services;

/// <summary>
/// Чинит «кракозябры» из старых тегов/имён:
///   1) байты CP1251, помеченные как ISO-8859-1:  "Êèíî"        → "Кино"
///   2) UTF-8, прочитанный как CP1251/Latin-1:    "РљРёРЅРѕ"/"ÐšÐ¸Ð½Ð¾" → "Кино"
/// Эвристика консервативная: чистую латиницу ("Bodybangers", "Mötley Crüe")
/// и корректную кириллицу не трогает.
/// </summary>
public static class EncodingFixer
{
    private static readonly Encoding Cp1251;
    private static readonly Encoding Cp1252;
    private static readonly Encoding Utf8Strict;

    // Символы, которыми CP1252 отображает байты 0x80..0x9F
    private const string Cp1252Specials = "€‚ƒ„…†‡ˆ‰Š‹ŒŽ‘’“”•–—˜™š›œžŸ";

    static EncodingFixer()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Cp1251 = Encoding.GetEncoding(1251);
        Cp1252 = Encoding.GetEncoding(1252);
        Utf8Strict = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);
    }

    public static string Repair(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return value ?? "";

        var best = value;
        var bestScore = Score(value);

        // Семья 1: CP1251, прочитанный как Latin-1/CP1252 ("Êèíî")
        if (LooksLikeCp1251Mojibake(value))
            foreach (var from in new[] { Encoding.Latin1, Cp1252 })
                Consider(value, from, Cp1251, ref best, ref bestScore);

        // Семья 2: UTF-8, прочитанный как CP1251 ("РљРёРЅРѕ") или Latin-1 ("ÐšÐ¸Ð½Ð¾").
        // Строгий UTF-8 декодер сам по себе мощнейший валидатор: обычный текст
        // почти никогда не образует валидные UTF-8 последовательности.
        foreach (var from in new[] { Cp1251, Encoding.Latin1, Cp1252 })
            Consider(value, from, Utf8Strict, ref best, ref bestScore);

        return best;
    }

    private static void Consider(string source, Encoding from, Encoding to, ref string best, ref int bestScore)
    {
        var candidate = TryRoundTrip(source, from, to);
        if (candidate is null || candidate == source) return;
        if (CountCyrillic(candidate) == 0 || HasSuspicious(candidate)) return;
        var score = Score(candidate);
        if (score > bestScore) { best = candidate; bestScore = score; }
    }

    private static string? TryRoundTrip(string s, Encoding from, Encoding to)
    {
        try
        {
            var bytes = from.GetBytes(s);
            if (from.GetString(bytes) != s) return null; // потеря байтов — строка не из этой кодировки
            var result = to.GetString(bytes);
            return result.Contains('\uFFFD') ? null : result;
        }
        catch (DecoderFallbackException) { return null; }
        catch (EncoderFallbackException) { return null; }
    }

    /// <summary>
    /// Признаки семьи 1: кириллицы нет, а «подозрительных» символов (0x80–0xFF
    /// и спецсимволы CP1252) много — не меньше половины всех букв.
    /// Это отсекает легитимную латиницу с диакритикой: "Mötley Crüe", "Téléphone",
    /// "Árstíðir", "Björk" — у них 1–2 таких символа на слово.
    /// </summary>
    private static bool LooksLikeCp1251Mojibake(string s)
    {
        int suspicious = 0, asciiLetters = 0;
        foreach (var c in s)
        {
            if (c is >= '\u0400' and <= '\u04FF') return false; // уже кириллица — не этот случай
            if (c is >= '\u0080' and <= '\u00FF' || Cp1252Specials.Contains(c)) suspicious++;
            else if (char.IsAsciiLetter(c)) asciiLetters++;
        }
        return suspicious >= 2 && suspicious >= asciiLetters;
    }

    private static bool HasSuspicious(string s) =>
        s.Any(c => c is >= '\u0080' and <= '\u00FF' || Cp1252Specials.Contains(c) || c < ' ');

    private static int CountCyrillic(string s) => s.Count(c => c is >= '\u0400' and <= '\u04FF');

    /// <summary>«Читабельность»: кириллица/ASCII в плюс, латиница 0x80–0xFF в минус.</summary>
    private static int Score(string s)
    {
        var score = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c is >= '\u0400' and <= '\u04FF') score += 2;
            else if (char.IsAsciiLetterOrDigit(c) || char.IsWhiteSpace(c) || (c <= '\u007F' && char.IsPunctuation(c))) score += 1;

            else if (c is >= '\u0080' and <= '\u00FF' || Cp1252Specials.Contains(c)) score -= 2;
            else if (c < ' ') score -= 4;
            else score -= 1;

            // Сигнатура UTF-8→CP1251: «Р» перед буквой младшего кириллического диапазона
            // ("РљРёРЅРѕ"). Без этого штрафа мусор и результат набрали бы одинаковые очки.
            if (c == 'Р' && i + 1 < s.Length && s[i + 1] is >= '\u0400' and <= '\u045F') score -= 3;
        }
        return score;
    }
}