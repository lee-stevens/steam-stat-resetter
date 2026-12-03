using System.Windows;

namespace SteamStatResetter.Views;

/// <summary>
/// Explains what the app does and its risks. On first run it must be accepted to continue;
/// opened later from "About &amp; risks" it is informational only.
/// </summary>
public partial class NoticeWindow : Window
{
    public NoticeWindow(bool requireAcceptance)
    {
        InitializeComponent();
        if (requireAcceptance) return;

        Title = "About & risks";
        Understood.Visibility = Visibility.Collapsed;
        QuitButton.Visibility = Visibility.Collapsed;
        ContinueButton.Content = "Close";
        ContinueButton.IsCancel = true;
        ContinueButton.ClearValue(IsEnabledProperty); // drop the "I understand" binding
    }

    private void OnContinue(object sender, RoutedEventArgs e) => DialogResult = true;
}
