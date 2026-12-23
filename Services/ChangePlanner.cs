using System.IO;
using AudioTagCleaner.Models;

namespace AudioTagCleaner.Services;

public sealed class ChangePlanner(NameCleaner cleaner, IMetadataLookupService lookup)
{
    public async Task<List<ChangePlan>> BuildPlansAsync(
        IReadOnlyList<TrackItem> tracks, IProgress<AnalysisProgress> progress, CancellationToken ct)
    {
        var resolved = new (string Artist, string Title)?[tracks.Count];
        var done = 0;

        // Фаза A — резолюция метаданных (частоту запросов к API ограничивает сервис)
        await Parallel.ForEachAsync(Enumerable.Range(0, tracks.Count),
            new ParallelOptions { MaxDegreeOfParallelism = 3, CancellationToken = ct },
            async (i, token) =>
            {
                if (tracks[i].Status != TrackStatus.Error)
                    resolved[i] = await ResolveAsync(tracks[i], token);
                var d = Interlocked.Increment(ref done);
                if (d % 10 == 0 || d == tracks.Count)
                    progress.Report(new AnalysisProgress(d, tracks.Count));
            });

        // Фаза B — новые имена + разрешение коллизий внутри каждой подпапки
        var plans = new List<ChangePlan>();
        var reserved = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        for (var i = 0; i < tracks.Count; i++)
        {
            var track = tracks[i];
            if (resolved[i] is not { } meta) continue;
            var (artist, title) = meta;

            var baseName = cleaner.BuildFileBaseName(artist, title);
            if (baseName.Length == 0) continue;

            var dir = Path.GetDirectoryName(track.FullPath)!;
            if (!reserved.TryGetValue(dir, out var names))
            {
                names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                try { foreach (var f in Directory.EnumerateFiles(dir)) names.Add(Path.GetFileName(f)); }
                catch (Exception) { names.Add(track.FileName); }
                reserved[dir] = names;
            }

            var ext = Path.GetExtension(track.FullPath);
            var finalName = baseName + ext;
            // смена только регистра — не конфликт; иначе добавляем (1), (2)...
            if (!string.Equals(finalName, track.FileName, StringComparison.OrdinalIgnoreCase))
            {
                var n = 1;
                while (names.Contains(finalName)) finalName = $"{baseName} ({n++}){ext}";
            }
            names.Add(finalName);

            var renameRequired = !string.Equals(finalName, track.FileName, StringComparison.Ordinal);
            var tagsRequired = !string.Equals(artist, track.CurrentArtist, StringComparison.Ordinal)
                            || !string.Equals(title, track.CurrentTitle, StringComparison.Ordinal)
                            || track.HasCover
                            || track.HasPromoFields;

            if (renameRequired || tagsRequired)
                plans.Add(new ChangePlan(track, finalName, artist, title, renameRequired, tagsRequired));
        }
        return plans;
    }

    private async Task<(string Artist, string Title)> ResolveAsync(TrackItem track, CancellationToken ct)
    {
        //var cleanedName = cleaner.CleanFileName(Path.GetFileNameWithoutExtension(track.FullPath));
        var cleanedName = EncodingFixer.Repair(
    cleaner.CleanFileName(Path.GetFileNameWithoutExtension(track.FullPath)));
        var tagArtist = cleaner.CleanTagValue(track.CurrentArtist);
        var tagTitle = cleaner.CleanTagValue(track.CurrentTitle);

        string? artist = tagArtist.Length > 0 ? tagArtist : null;
        string? title = tagTitle.Length > 0 ? tagTitle : null;

        if (cleaner.SplitArtistTitle(cleanedName) is { } fromName)
        {
            artist ??= fromName.Artist;
            title ??= fromName.Title;
        }
        title ??= cleanedName;

        // Случай "Artist - Title" целиком в теге Title
        if (artist is null && cleaner.SplitArtistTitle(title) is { } fromTag)
        {
            artist = fromTag.Artist;
            title = fromTag.Title;
        }
        if (artist is { Length: > 0 } && title.StartsWith(artist + " - ", StringComparison.OrdinalIgnoreCase))
            title = title[(artist.Length + 3)..].Trim();

        if (title.Length == 0)
            title = Path.GetFileNameWithoutExtension(track.FullPath).Trim();

        (string Artist, string Title)? match = null;
        try { match = await lookup.FindAsync(artist, title, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { /* API недоступен — используем очищенные локальные данные */ }

        var (finalArtist, finalTitle) = match ?? (artist ?? "", title);
        finalArtist = ArtistCanon.Canonicalize(finalArtist, finalTitle);
        return (finalArtist, finalTitle);
    }
}