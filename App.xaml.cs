using System.Windows;
using AudioTagCleaner.Services;
using AudioTagCleaner.ViewModels;

namespace AudioTagCleaner;

public partial class App : Application
{
    private DeezerLookupService? _lookup;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        TagLib.Id3v2.Tag.DefaultEncoding = TagLib.StringType.UTF16;
        TagLib.Id3v2.Tag.ForceDefaultEncoding = true;
        var cleaner = new NameCleaner();
        _lookup = new DeezerLookupService(cleaner);
        var scanner = new AudioScanner();
        var planner = new ChangePlanner(cleaner, _lookup);
        var applier = new ChangeApplier();
        var dialogs = new DialogService();

        var vm = new MainViewModel(scanner, planner, applier, dialogs);
        var window = new MainWindow { DataContext = vm };
        MainWindow = window;
        window.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _lookup?.Dispose();
        base.OnExit(e);
    }
}