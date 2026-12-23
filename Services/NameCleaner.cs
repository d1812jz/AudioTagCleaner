using System.IO;
using System.Text.RegularExpressions;

namespace AudioTagCleaner.Services;

/// <summary>Очистка имён файлов и значений тегов от рекламы, доменов, скобок и спецсимволов.</summary>
public sealed class NameCleaner
{
    private static readonly RegexOptions Opts = RegexOptions.Compiled | RegexOptions.IgnoreCase;
    private static readonly Regex UrlRx = new(@"(?:https?://|www\.)\S+", Opts);
    private static readonly Regex BracketsRx = new(@"\([^()]*\)|\[[^\[\]]*\]|\{[^{}]*\}", RegexOptions.Compiled);
    private static readonly Regex DomainRx = new(@"\b[\w-]+\.(?:ru|su|com|net|org|info|biz|xyz|top|site|online|club|pro|fm|me|tv|cc|io|co|ua|by|kz|pw|life|world|today|space|website|download|mp3|fan)(?:\.[a-z]{2,3})?\b", Opts);
    private static readonly Regex PromoRx = new(@"\b(?:official\s+(?:audio|video|music\s+video)|lyrics?\s*video|премьера|новинка|скачать|бесплатно|promo|mp3[-\s]?fan)\b", Opts);
    private static readonly Regex BitrateRx = new(@"\b\d{2,4}\s*(?:kbps|kbit|кбит)\b", Opts);
    // Номер трека: "01 - ", "01.", "01)" или padded "01 ".
    // Числа без разделителя ("50 Cent", "100 gecs") намеренно не трогаем.
    private static readonly Regex LeadingTrackRx = new(@"^\s*(?:\d{1,3}\s*[-.)]\s*|0\d{1,2}\s+)", RegexOptions.Compiled);
    private static readonly Regex MultiSpaceRx = new(@"\s{2,}", RegexOptions.Compiled);

    public string CleanFileName(string fileNameWithoutExtension) => CleanCore(fileNameWithoutExtension);

    public string CleanTagValue(string? value) => string.IsNullOrWhiteSpace(value) ? "" : CleanCore(value);

    private static string CleanCore(string s)
    {
        s = s.Replace('_', ' ');
        s = UrlRx.Replace(s, " ");
        for (var i = 0; i < 4 && BracketsRx.IsMatch(s); i++)
            s = BracketsRx.Replace(s, " "); // вложенные скобки — за несколько проходов
        s = DomainRx.Replace(s, " ");
        s = PromoRx.Replace(s, " ");
        s = BitrateRx.Replace(s, " ");
        s = LeadingTrackRx.Replace(s, "");
        s = MultiSpaceRx.Replace(s, " ");
        return s.Trim().Trim('-', '–', '—', '.', ' ');
    }

    /// <summary>"Исполнитель - Название" → пара; null, если разделителя нет.</summary>
    public (string Artist, string Title)? SplitArtistTitle(string s)
    {
        var normalized = s.Replace('–', '-').Replace('—', '-');
        var idx = normalized.IndexOf(" - ", StringComparison.Ordinal);
        if (idx <= 0) return null;
        var artist = normalized[..idx].Trim();
        var title = normalized[(idx + 3)..].Trim();
        return artist.Length > 0 && title.Length > 0 ? (artist, title) : null;
    }

    /// <summary>Маска {Исполнитель} - {Название} без символов, запрещённых в Windows.</summary>
    public string BuildFileBaseName(string artist, string title)
    {
        var name = string.IsNullOrWhiteSpace(artist) ? title : $"{artist} - {title}";
        foreach (var c in Path.GetInvalidFileNameChars())
            name = name.Replace(c.ToString(), "");
        name = MultiSpaceRx.Replace(name, " ").Trim().TrimEnd('.', ' ');
        if (name.Length > 180) name = name[..180].TrimEnd('.', ' '); // запас под лимиты пути
        return name;
    }
}