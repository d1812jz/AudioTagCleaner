using System.Collections.Concurrent;
using System.Net.Http;
using System.Text.Json;

namespace AudioTagCleaner.Services;

public interface IMetadataLookupService
{
    /// <summary>Возвращает эталонные Artist/Title или null (нет уверенного совпадения).</summary>
    Task<(string Artist, string Title)?> FindAsync(string? artist, string title, CancellationToken ct);
}

/// <summary>
/// Поиск эталонных данных через публичный Deezer API (без ключа).
/// Rate-limit ~6 запросов/с, кэш, транслитерация и нечёткое сравнение.
/// </summary>
public sealed class DeezerLookupService : IMetadataLookupService, IDisposable
{
    private const int MinIntervalMs = 150;
    private const double TitleGate = 0.65;      // порог названия (когда исполнитель известен)
    private const double ArtistGate = 0.60;
    private const double TitleOnlyGate = 0.75;  // исполнитель неизвестен — строже
    private const double TopTitleGate = 0.66;
    private const double TopArtistGate = 0.70;

    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    private readonly NameCleaner _cleaner;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly ConcurrentDictionary<string, (string Artist, string Title)?> _cache = new();
    private DateTime _lastRequestUtc = DateTime.MinValue;

    public DeezerLookupService(NameCleaner cleaner)
    {
        _cleaner = cleaner;
        _http = new HttpClient { BaseAddress = new Uri("https://api.deezer.com/"), Timeout = TimeSpan.FromSeconds(12) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("AudioTagCleaner/1.0 (desktop audio tag normalizer)");
    }

    public async Task<(string Artist, string Title)?> FindAsync(string? artist, string title, CancellationToken ct)
    {
        var key = $"{artist?.ToLowerInvariant()}\u0001{title.ToLowerInvariant()}";
        if (_cache.TryGetValue(key, out var cached)) return cached;
        var result = await FindCoreAsync(artist, title, ct);
        _cache[key] = result;
        return result;
    }

    private async Task<(string Artist, string Title)?> FindCoreAsync(string? artist, string title, CancellationToken ct)
    {
        var cyrArtist = string.IsNullOrWhiteSpace(artist) ? null : Transliterator.ToCyrillic(artist!);
        var cyrTitle = Transliterator.ToCyrillic(title);

        // 1) Точный запрос по полям исполнителя и названия
        if (!string.IsNullOrWhiteSpace(artist))
        {
            var r = await SearchBestAsync($"artist:\"{artist}\" track:\"{title}\"", artist, title, ct);
            if (r is not null) return r;
        }

        // 2) Обычный текстовый запрос
        var plain = string.IsNullOrWhiteSpace(artist) ? title : $"{artist} {title}";
        var r2 = await SearchBestAsync(plain, artist, title, ct);
        if (r2 is not null) return r2;

        // 3) Название кириллицей, исполнитель транслитом ("Bely Orel - Дождь смывает все следы"):
        //    ищем по одному названию — API вернёт каноническое имя исполнителя,
        //    а нечёткий гейт подтвердит, что это тот самый исполнитель.
        if (!string.IsNullOrWhiteSpace(artist) && TextSimilarity.HasCyrillic(title))
        {
            var r3 = await SearchBestAsync(title, artist, title, ct);
            if (r3 is not null) return r3;
        }

        // 4) Транслитерированные варианты исполнителя / названия
        if (!string.IsNullOrWhiteSpace(artist))
        {
            if (!string.Equals(cyrArtist, artist, StringComparison.OrdinalIgnoreCase))
            {
                var r4 = await SearchBestAsync($"artist:\"{cyrArtist}\" track:\"{title}\"", cyrArtist, title, ct);
                if (r4 is not null) return r4;
            }
            if (!string.Equals(cyrTitle, title, StringComparison.OrdinalIgnoreCase))
            {
                var r5 = await SearchBestAsync($"{artist} {cyrTitle}", artist, cyrTitle, ct);
                if (r5 is not null) return r5;
            }
        }

        // 5) Топ-треки исполнителя (оба варианта написания)
        if (!string.IsNullOrWhiteSpace(artist))
            return await FindViaArtistTopAsync(artist!, cyrArtist, title, ct);
        return null;
    }

    private async Task<(string Artist, string Title)?> SearchBestAsync(string query, string? artist, string title, CancellationToken ct)
    {
        var response = await GetJsonAsync<SearchResponse>($"search?q={Uri.EscapeDataString(query)}&limit=8", ct);
        if (response?.Data is null) return null;

        (string Artist, string Title)? best = null;
        var bestScore = 0.0;
        foreach (var track in response.Data)
        {
            if (string.IsNullOrEmpty(track.Title) || string.IsNullOrEmpty(track.Artist?.Name)) continue;
            var candTitle = _cleaner.CleanTagValue(track.Title); // срезаем "(Radio Edit)" и т.п.
            var candArtist = track.Artist!.Name!.Trim();
            var titleScore = TextSimilarity.Score(title, candTitle);

            if (artist is null)
            {
                if (titleScore >= TitleOnlyGate && titleScore > bestScore)
                { bestScore = titleScore; best = (candArtist, candTitle); }
            }
            else
            {
                var artistScore = TextSimilarity.Score(artist, candArtist);
                if (titleScore >= TitleGate && artistScore >= ArtistGate)
                {
                    var score = (titleScore + artistScore) / 2;
                    if (score > bestScore) { bestScore = score; best = (candArtist, candTitle); }
                }
            }
        }
        return best;
    }

    private async Task<(string Artist, string Title)?> FindViaArtistTopAsync(string artist, string? cyrArtist, string title, CancellationToken ct)
    {
        var matched = await FindArtistAsync(artist, ct);
        if (matched is null && !string.IsNullOrWhiteSpace(cyrArtist)
            && !string.Equals(cyrArtist, artist, StringComparison.OrdinalIgnoreCase))
            matched = await FindArtistAsync(cyrArtist!, ct);
        if (matched is null) return null;

        var top = await GetJsonAsync<SearchResponse>($"artist/{matched.Id}/top?limit=100", ct);
        if (top?.Data is null) return null;

        string? bestTitle = null;
        var bestScore = 0.0;
        foreach (var track in top.Data)
        {
            if (string.IsNullOrEmpty(track.Title)) continue;
            var candTitle = _cleaner.CleanTagValue(track.Title);
            var score = TextSimilarity.Score(title, candTitle);
            if (score >= TopTitleGate && score > bestScore) { bestScore = score; bestTitle = candTitle; }
        }
        return bestTitle is null ? null : (matched.Name!, bestTitle);
    }

    private async Task<ArtistDto?> FindArtistAsync(string query, CancellationToken ct)
    {
        var artists = await GetJsonAsync<ArtistSearchResponse>($"search/artist?q={Uri.EscapeDataString(query)}&limit=3", ct);
        return artists?.Data?.FirstOrDefault(a =>
            !string.IsNullOrEmpty(a.Name) && TextSimilarity.Score(query, a.Name!) >= TopArtistGate);
    }

    /// <summary>Единая точка запросов: ограничение частоты + сетевые ошибки не рвут очередь.</summary>
    private async Task<T?> GetJsonAsync<T>(string url, CancellationToken ct) where T : class
    {
        await _gate.WaitAsync(ct);
        try
        {
            var delay = MinIntervalMs - (int)(DateTime.UtcNow - _lastRequestUtc).TotalMilliseconds;
            if (delay > 0) await Task.Delay(delay, ct);
            _lastRequestUtc = DateTime.UtcNow;

            using var response = await _http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode) return null; // в т.ч. 429 (квота)
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            return await JsonSerializer.DeserializeAsync<T>(stream, JsonOpts, ct);
        }
        catch (HttpRequestException) { return null; }
        catch (JsonException) { return null; }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested) { return null; } // таймаут
        finally { _gate.Release(); }
    }

    public void Dispose() { _http.Dispose(); _gate.Dispose(); }

    private sealed record SearchResponse(List<TrackDto>? Data);
    private sealed record ArtistSearchResponse(List<ArtistDto>? Data);
    private sealed record TrackDto(string? Title, ArtistDto? Artist);
    private sealed record ArtistDto(long Id, string? Name);
}