namespace AudioTagCleaner.Models;

/// <summary>Dry-run план изменений одного файла (диск ещё не тронут).</summary>
public sealed record ChangePlan(
    TrackItem Track,
    string NewFileName,
    string NewArtist,
    string NewTitle,
    bool RenameRequired,
    bool TagsRequired);

/// <summary>Строка таблицы «Было — Стало» в PreviewDialog.</summary>
public sealed record PreviewRow(
    string Folder,
    string OldFileName,
    string NewFileName,
    string OldTags,
    string NewTags,
    string Cover);