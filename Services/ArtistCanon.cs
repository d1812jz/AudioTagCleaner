namespace AudioTagCleaner.Services;

/// <summary>
/// Канонические кириллические написания русскоязычных исполнителей, которых в тегах
/// часто пишут транслитом ("Mikhail Krug", "LOLITA", "Belyy Orel", "БумеR").
/// Страховка на случай, если API не дал результата. Применяется ТОЛЬКО при
/// кириллическом названии трека — чтобы не задеть западных исполнителей.
/// </summary>
public static class ArtistCanon
{
    private static readonly Dictionary<string, string> Map = Build();

    private static Dictionary<string, string> Build()
    {
        (string Key, string Canon)[] raw =
        [
            ("Mikhail Krug", "Михаил Круг"),
            ("Bely Orel", "Белый Орёл"),
            ("Belyy Orel", "Белый Орёл"),
            ("Beliy Orel", "Белый Орёл"),
            ("LOLITA", "Лолита"),
            ("Lolita", "Лолита"),
            ("Bumer", "Бумер"),
            ("Kino", "Кино"),
            ("Nyusha", "Нюша"),
            ("Ruki Vverh", "Руки Вверх!"),
            ("Leningrad", "Ленинград"),
            ("Korol i Shut", "Король и Шут"),
            ("Grazhdanskaya Oborona", "Гражданская Оборона"),
            ("Agata Kristi", "Агата Кристи"),
            ("Bi-2", "Би-2"),
            ("Bravo", "Браво"),
            ("Lyapis Trubetskoy", "Ляпис Трубецкой"),
            ("Mumiy Troll", "Мумий Тролль"),
            ("Nautilus Pompilius", "Наутилус Помпилиус"),
            ("Mashina Vremeni", "Машина Времени"),
            ("Kalinov Most", "Калинов Мост"),
            ("Lyube", "Любэ"),
            ("Zveri", "Звери"),
            ("Splean", "Сплин"),
            ("DDT", "ДДТ"),
            ("Aria", "Ария"),
            ("Alisa", "Алиса"),
            ("Chayf", "Чайф"),
            ("Piknik", "Пикник"),
            ("Kukryniksy", "Кукрыниксы"),
            ("Voskresenie", "Воскресение"),
            ("Krematorij", "Крематорий"),
        ];
        var map = new Dictionary<string, string>();
        foreach (var (key, canon) in raw) map[Key(key)] = canon;
        return map;
    }

    public static string Canonicalize(string artist, string title)
    {
        if (string.IsNullOrWhiteSpace(artist)) return artist;
        if (!TextSimilarity.HasCyrillic(title)) return artist; // латинское название — не трогаем
        return Map.TryGetValue(Key(artist), out var canon) ? canon : artist;
    }

    // Ключи нормализуются так же, как входные данные: транслит + только буквы/цифры
    private static string Key(string s) =>
        new(Transliterator.ToCyrillic(s).ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
}