using System.Collections.ObjectModel;
using AudioTagCleaner.Models;
using AudioTagCleaner.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AudioTagCleaner.ViewModels;

public partial class MainViewModel(
    AudioScanner scanner,
    ChangePlanner planner,
    ChangeApplier applier,
    IDialogService dialogs) : ObservableObject
{
    private CancellationTokenSource? _cts;

    public ObservableCollection<TrackItem> Tracks { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChangeCommand))]
    [NotifyPropertyChangedFor(nameof(RootFoldersText))]
    [NotifyCanExecuteChangedFor(nameof(ChangeCommand))]
    private IReadOnlyList<string> _rootFolders = [];

    public string RootFoldersText => string.Join("; ", RootFolders);

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ChangeCommand))]
    [NotifyCanExecuteChangedFor(nameof(SelectFolderCommand))]
    private bool _isBusy;

    [ObservableProperty] private string _tracksCountText = "Папка не выбрана";
    [ObservableProperty] private string _progressText = "";
    [ObservableProperty] private double _progressValue;
    [ObservableProperty] private double _progressMaximum = 100;
    [ObservableProperty] private bool _progressIndeterminate;
    [ObservableProperty] private bool _isProgressVisible;

    private bool CanSelectFolder() => !IsBusy;
    private bool CanChange() => !IsBusy && RootFolders.Count > 0 && Tracks.Count > 0;


    [RelayCommand(CanExecute = nameof(CanSelectFolder))]
    private async Task SelectFolderAsync()
    {
        var folders = dialogs.PickRootFolders();
        if (folders is null || folders.Count == 0) return;

        RootFolders = folders;
        Tracks.Clear();
        TracksCountText = "Сканирование...";
        IsBusy = true;
        IsProgressVisible = true;
        ProgressValue = 0;
        _cts = new CancellationTokenSource();

        var progress = new Progress<ScanProgress>(OnScanProgress);
        try
        {
            var result = await scanner.ScanAsync(folders, progress, _cts.Token);
            TracksCountText = $"Найдено треков: {result.TotalTracks} в {result.FolderCount} {FoldersWord(result.FolderCount)}";
        }
        catch (OperationCanceledException)
        {
            TracksCountText = $"Сканирование отменено. Найдено треков: {Tracks.Count}";
        }
        catch (Exception ex)
        {
            TracksCountText = "Ошибка сканирования: " + ex.Message;
        }
        finally
        {
            IsBusy = false;
            IsProgressVisible = false;
            _cts.Dispose();
            _cts = null;
            ChangeCommand.NotifyCanExecuteChanged();
        }
    }

    private void OnScanProgress(ScanProgress p)
    {
        if (p.Batch is not null)
        {
            foreach (var item in p.Batch) Tracks.Add(item);
            ChangeCommand.NotifyCanExecuteChanged();
        }
        ProgressIndeterminate = p.Indeterminate;
        if (!p.Indeterminate)
        {
            ProgressMaximum = Math.Max(1, p.Total);
            ProgressValue = p.Processed;
        }
        ProgressText = p.Indeterminate
            ? $"{p.Phase}... найдено: {p.Processed}"
            : $"{p.Phase}: {p.Processed}/{p.Total}";
    }

    [RelayCommand(CanExecute = nameof(CanChange))]
    private async Task ChangeAsync()
    {
        IsBusy = true;
        IsProgressVisible = true;
        ProgressIndeterminate = false;
        ProgressValue = 0;
        _cts = new CancellationTokenSource();
        try
        {
            // 1) Фоновый анализ + поиск эталонных данных (Dry Run — диск не трогается)
            var analysisProgress = new Progress<AnalysisProgress>(p =>
            {
                ProgressMaximum = Math.Max(1, p.Total);
                ProgressValue = p.Processed;
                ProgressText = $"Анализ и поиск эталонных данных: {p.Processed}/{p.Total}";
            });
            var plans = await planner.BuildPlansAsync([.. Tracks], analysisProgress, _cts.Token);

            if (plans.Count == 0)
            {
                dialogs.ShowInfo("Все файлы уже соответствуют стандартному виду. Изменений не требуется.");
                return;
            }

            // 2) Предпросмотр «Было — Стало»
            IsProgressVisible = false;
            if (!dialogs.ConfirmChanges(plans)) return;

            // 3) Применение изменений
            IsProgressVisible = true;
            ProgressMaximum = plans.Count;
            ProgressValue = 0;
            var applyProgress = new Progress<ApplyProgress>(OnApplyProgress);
            await applier.ApplyAsync(plans, applyProgress, _cts.Token);

            var ok = Tracks.Count(t => t.Status == TrackStatus.Done);
            var err = Tracks.Count(t => t.Status == TrackStatus.Error);
            dialogs.ShowInfo($"Обработка завершена.\nГотово: {ok}\nОшибок: {err}\nПодробности — в колонке «Статус».");
        }
        catch (OperationCanceledException)
        {
            TracksCountText = $"Операция отменена. Найдено треков: {Tracks.Count}";
        }
        catch (Exception ex)
        {
            dialogs.ShowInfo("Ошибка: " + ex.Message);
        }
        finally
        {
            IsBusy = false;
            IsProgressVisible = false;
            _cts.Dispose();
            _cts = null;
        }
    }

    private void OnApplyProgress(ApplyProgress p)
    {
        ProgressMaximum = Math.Max(1, p.Total);
        ProgressValue = p.Processed;
        ProgressText = $"Применение изменений: {p.Processed}/{p.Total}";

        var r = p.Result;
        var t = r.Track;
        if (r.TagsWritten)
        {
            if (!string.IsNullOrEmpty(r.Artist)) t.CurrentArtist = r.Artist;
            t.CurrentTitle = r.Title;
            t.HasCover = false;
            t.HasPromoFields = false;
        }
        if (r.NewFullPath is not null) t.FullPath = r.NewFullPath;
        if (r.Success) { t.Status = TrackStatus.Done; t.StatusDetail = null; }
        else { t.Status = TrackStatus.Error; t.StatusDetail = r.Error; }
    }

    [RelayCommand]
    private void Cancel() => _cts?.Cancel();

    private static string FoldersWord(int n) =>
        n % 10 == 1 && n % 100 != 11 ? "папке" : "папках";
}