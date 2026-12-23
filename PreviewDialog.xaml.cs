using System.Windows;

namespace AudioTagCleaner;

public partial class PreviewDialog : Window
{
    public PreviewDialog() => InitializeComponent();

    private void Yes_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void No_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}