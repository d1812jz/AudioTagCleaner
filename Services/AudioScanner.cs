using System.IO;
using AudioTagCleaner.Models;

namespace AudioTagCleaner.Services;

/// <summary>Рекурсивный обход выбранных каталогов + чтение текущих тегов (TagLibSharp).</summary>
public sealed class AudioScanner
{
    private const int BatchSize = 50;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
        { ".mp3", ".flac", ".wav", ".ogg", ".m4a", ".wma" };

    private static readonly HashSet<string> SkippedFolderNames = new(StringComparer.OrdinalIgnoreCase)
        { "$RECYCLE.BIN", "System Volume Information" };

    // Совместимость: один корень — частный случай множественного выбора
    public Task<ScanResult> ScanAsync(string root, IProgress<ScanProgress> progress, CancellationToken ct)
        => ScanAsync([root], progress, ct);

    public async Task<ScanResult> ScanAsync(IReadOnlyList<string> roots, IProgress<ScanProgress> progress, CancellationToken ct)
    {
        var effectiveRoots = NormalizeRoots(roots);

        // Фаза 1 — обход всех выбранных корней (недоступные и системные каталоги пропускаются)
        var files = await Task.Run(() =>
        {
            var list = new List<(string Path, string Root)>();
            foreach (var root in effectiveRoots)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var path in EnumerateAudioFiles(root, progress, ct, list.Count))
                    list.Add((path, root));
            }
            return list;
        }, ct);

        var folderCount = files.Select(f => Path.GetDirectoryName(f.Path)!)
                               .Distinct(StringComparer.OrdinalIgnoreCase)
                               .Count();

        // Фаза 2 — параллельное чтение тегов; UI обновляется батчами по BatchSize
        var processed = 0;
        var batch = new List<TrackItem>(BatchSize);
        var gate = new object();
        var rootCount = effectiveRoots.Count;

        await Task.Run(() =>
        {
            Parallel.ForEach(files,
                new ParallelOptions { MaxDegreeOfParallelism = 4, CancellationToken = ct },
                entry =>
                {
                    var item = ReadTrack(entry.Path, entry.Root, rootCount);
                    List<TrackItem>? flush = null;
                    int count;
                    lock (gate)
                    {
                        batch.Add(item);
                        count = ++processed;
                        if (batch.Count >= BatchSize) { flush = [.. batch]; batch.Clear(); }
                    }
                    if (flush is not null)
                        progress.Report(new ScanProgress("Чтение тегов", count, files.Count, false, flush));
                });
            if (batch.Count > 0)
                progress.Report(new ScanProgress("Чтение тегов", processed, files.Count, false, [.. batch]));
        }, ct);

        return new ScanResult(files.Count, folderCount);
    }

    /// <summary>Дубликаты убираем; вложенный корень покрыт родительским — оставляем только верхний.</summary>
    private static List<string> NormalizeRoots(IReadOnlyList<string> roots)
    {
        var full = roots
            .Select(Path.GetFullPath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(r => r.Length)
            .ToList();

        var result = new List<string>();
        foreach (var root in full)
        {
            var withSep = WithTrailingSeparator(root);
            if (result.Any(kept => withSep.StartsWith(WithTrailingSeparator(kept), StringComparison.OrdinalIgnoreCase)))
                continue;
            result.Add(root);
        }
        return result;
    }

    private static string WithTrailingSeparator(string path) =>
        path.EndsWith(Path.DirectorySeparatorChar) ? path : path + Path.DirectorySeparatorChar;

    private static IEnumerable<string> EnumerateAudioFiles(string root, IProgress<ScanProgress> progress, CancellationToken ct, int alreadyFound = 0)
    {
        var found = 0;
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var dir = stack.Pop();

            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    if (SkippedFolderNames.Contains(Path.GetFileName(sub))) continue;
                    try
                    {
                        var attrs = File.GetAttributes(sub);
                        // системные каталоги и symlink/junction (защита от петель)
                        if ((attrs & (FileAttributes.System | FileAttributes.ReparsePoint)) != 0) continue;
                    }
                    catch (Exception) { continue; }
                    stack.Push(sub);
                }
            }
            catch (Exception) { /* UnauthorizedAccessException / IOException — каталог пропускаем */ }

            List<string> dirFiles;
            try { dirFiles = [.. Directory.EnumerateFiles(dir)]; }
            catch (Exception) { continue; }

            foreach (var file in dirFiles)
            {
                if (!Extensions.Contains(Path.GetExtension(file))) continue;
                found++;
                if ((alreadyFound + found) % 200 == 0)
                    progress.Report(new ScanProgress("Поиск аудиофайлов", alreadyFound + found, 0, true, null));
                yield return file;
            }
        }
    }

    private static TrackItem ReadTrack(string path, string root, int rootCount)
    {
        var relative = Path.GetRelativePath(root, Path.GetDirectoryName(path)!);
        string folder;
        if (rootCount <= 1)
        {
            folder = relative == "." ? "Корень" : "\\" + relative + "\\";
        }
        else
        {
            // несколько корней — добавляем имя корня, чтобы подпапки разных корней не путались
            var rootName = new DirectoryInfo(root).Name.TrimEnd(Path.DirectorySeparatorChar);
            if (rootName.Length == 0) rootName = root; // например, диск D:\
            folder = relative == "."
                ? "\\" + rootName + "\\"
                : "\\" + rootName + "\\" + relative + "\\";
        }

        var item = new TrackItem { FullPath = path, RelativeFolder = folder };
        try
        {
            using var file = TagLib.File.Create(path);
            item.CurrentArtist = EncodingFixer.Repair(file.Tag.Performers.FirstOrDefault());
            item.CurrentTitle = EncodingFixer.Repair(file.Tag.Title);
            item.HasCover = file.Tag.Pictures.Length > 0;
            item.HasPromoFields = !string.IsNullOrWhiteSpace(file.Tag.Comment)
                               || !string.IsNullOrWhiteSpace(file.Tag.Description);
        }
        catch (Exception ex)
        {
            item.Status = TrackStatus.Error;
            item.StatusDetail = "теги не читаются: " + ex.Message;
        }
        return item;
    }
}