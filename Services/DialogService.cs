using System.Windows;
using AudioTagCleaner.Models;
using AudioTagCleaner.ViewModels;

namespace AudioTagCleaner.Services;

public interface IDialogService
{
    IReadOnlyList<string>? PickRootFolders();
    bool ConfirmChanges(IReadOnlyList<ChangePlan> plans);
    void ShowInfo(string message);
}

public sealed class DialogService : IDialogService
{
    public IReadOnlyList<string>? PickRootFolders()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog
        {
            Title = "Выберите одну или несколько папок (Ctrl/Shift + клик)",
            Multiselect = true
        };
        return dialog.ShowDialog() == true && dialog.FolderNames.Length > 0
            ? dialog.FolderNames
            : null;
    }

    public bool ConfirmChanges(IReadOnlyList<ChangePlan> plans)
    {
        var dialog = new PreviewDialog
        {
            DataContext = new PreviewViewModel(plans),
            Owner = Application.Current.MainWindow
        };
        return dialog.ShowDialog() == true;
    }

    public void ShowInfo(string message) =>
        MessageBox.Show(message, "Audio Tag Cleaner", MessageBoxButton.OK, MessageBoxImage.Information);
}