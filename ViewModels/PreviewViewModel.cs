using AudioTagCleaner.Models;

namespace AudioTagCleaner.ViewModels;

public sealed class PreviewViewModel
{
    public IReadOnlyList<PreviewRow> Rows { get; }
    public string Summary { get; }

    public PreviewViewModel(IReadOnlyList<ChangePlan> plans)
    {
        Rows = [.. plans.Select(p => new PreviewRow(
            p.Track.RelativeFolder,
            p.Track.FileName,
            p.NewFileName,
            FormatTags(p.Track.CurrentArtist, p.Track.CurrentTitle),
            FormatTags(p.NewArtist, p.NewTitle),
            p.Track.HasCover ? "Будет удалена" : "Отсутствует"))];
        Summary = $"Файлов к изменению: {plans.Count}. Изменения ещё не записаны на диск.";
    }

    private static string FormatTags(string artist, string title) =>
        (string.IsNullOrWhiteSpace(artist), string.IsNullOrWhiteSpace(title)) switch
        {
            (true, true) => "—",
            (true, false) => title,
            (false, true) => artist,
            _ => $"{artist} — {title}"
        };
}