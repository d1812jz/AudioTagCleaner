using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AudioTagCleaner.Models;

public enum TrackStatus { Waiting, Done, Error }

public partial class TrackItem : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FileName))]
    private string _fullPath = "";

    public string FileName => Path.GetFileName(FullPath);

    [ObservableProperty] private string _relativeFolder = "";
    [ObservableProperty] private string _currentArtist = "";
    [ObservableProperty] private string _currentTitle = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CoverText))]
    private bool _hasCover;

    public string CoverText => HasCover ? "Есть" : "Нет";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private TrackStatus _status = TrackStatus.Waiting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(StatusText))]
    private string? _statusDetail;

    public string StatusText => Status switch
    {
        TrackStatus.Waiting => "Ожидает",
        TrackStatus.Done => "Готово",
        TrackStatus.Error => string.IsNullOrEmpty(StatusDetail) ? "Ошибка" : $"Ошибка: {StatusDetail}",
        _ => ""
    };

    /// <summary>В тегах есть рекламные поля (Comment/Description) — требуется чистка.</summary>
    public bool HasPromoFields { get; set; }
}