using System.IO;
using AudioTagCleaner.Models;

namespace AudioTagCleaner.Services;

/// <summary>Применяет подтверждённый план: теги → удаление обложки → переименование. Ошибки не прерывают очередь.</summary>
public sealed class ChangeApplier
{
    public async Task ApplyAsync(IReadOnlyList<ChangePlan> plans, IProgress<ApplyProgress> progress, CancellationToken ct)
    {
        await Task.Run(() =>
        {
            for (var i = 0; i < plans.Count; i++)
            {
                ct.ThrowIfCancellationRequested();
                var result = ApplyOne(plans[i]);
                progress.Report(new ApplyProgress(i + 1, plans.Count, result));
            }
        }, ct);
    }

    private static ApplyResult ApplyOne(ChangePlan plan)
    {
        var track = plan.Track;
        var tagsWritten = false;
        string? newPath = null;
        try
        {
            if (!File.Exists(track.FullPath))
                throw new FileNotFoundException("файл не найден на диске");
            if (File.GetAttributes(track.FullPath).HasFlag(FileAttributes.ReadOnly))
                throw new UnauthorizedAccessException("атрибут «Только для чтения»");

            if (plan.TagsRequired)
            {
                using (var file = TagLib.File.Create(track.FullPath))
                {
                    if (!string.IsNullOrWhiteSpace(plan.NewArtist))
                        file.Tag.Performers = [plan.NewArtist];
                    file.Tag.Title = plan.NewTitle;
                    file.Tag.Comment = null;     // рекламные комментарии
                    file.Tag.Description = null; // описания/ссылки
                    file.Tag.Pictures = Array.Empty<TagLib.IPicture>(); // все встроенные обложки
                    file.Save();
                }
                tagsWritten = true;
            }

            if (plan.RenameRequired)
            {
                var dir = Path.GetDirectoryName(track.FullPath)!;
                var target = ResolveTargetName(dir, plan.NewFileName, track.FullPath);
                newPath = Path.Combine(dir, target);
                File.Move(track.FullPath, newPath);
            }

            return new ApplyResult(track, true, null, newPath, tagsWritten, plan.NewArtist, plan.NewTitle);
        }
        catch (Exception ex) // заблокированный файл, нет доступа, битые теги — пропускаем, очередь продолжается
        {
            return new ApplyResult(track, false, Describe(ex), newPath, tagsWritten, plan.NewArtist, plan.NewTitle);
        }
    }

    /// <summary>Повторная проверка коллизий в момент применения: (1), (2)...</summary>
    private static string ResolveTargetName(string dir, string desired, string ownPath)
    {
        var baseName = Path.GetFileNameWithoutExtension(desired);
        var ext = Path.GetExtension(desired);
        var candidate = desired;
        var n = 1;
        while (true)
        {
            var full = Path.Combine(dir, candidate);
            if (!File.Exists(full) || string.Equals(full, ownPath, StringComparison.OrdinalIgnoreCase))
                return candidate;
            candidate = $"{baseName} ({n++}){ext}";
        }
    }

    private static string Describe(Exception ex) => ex switch
    {
        UnauthorizedAccessException => "нет доступа / «только для чтения»: " + ex.Message,
        FileNotFoundException or DirectoryNotFoundException => "файл не найден",
        IOException => "файл занят другим процессом: " + ex.Message,
        TagLib.CorruptFileException => "повреждённые теги: " + ex.Message,
        TagLib.UnsupportedFormatException => "формат не поддерживается",
        _ => ex.Message
    };

}