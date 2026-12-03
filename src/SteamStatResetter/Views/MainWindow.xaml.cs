using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Navigation;
using SteamStatResetter.ViewModels;

namespace SteamStatResetter.Views;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;
        ApiKeyBox.Password = _vm.ApiKey;
        _vm.ConfirmReset = plan => new ConfirmWindow(plan) { Owner = this }.ShowDialog() == true;
        Loaded += OnLoaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (!_vm.NeedsNotice) return;

        if (new NoticeWindow(requireAcceptance: true) { Owner = this }.ShowDialog() == true)
            _vm.AcceptNotice();
        else
            Close();
    }

    private void OnAboutRisks(object sender, RoutedEventArgs e) =>
        new NoticeWindow(requireAcceptance: false) { Owner = this }.ShowDialog();

    // PasswordBox.Password is deliberately not bindable.
    private void OnApiKeyChanged(object sender, RoutedEventArgs e) => _vm.ApiKey = ApiKeyBox.Password;

    private void OnGridKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || !_vm.IsIdle || GamesGrid.SelectedItems.Count == 0) return;
        _vm.ToggleRows(GamesGrid.SelectedItems.Cast<GameRow>().ToList());
        e.Handled = true;
    }

    private void OnLogChanged(object sender, TextChangedEventArgs e) => ((TextBox)sender).ScrollToEnd();

    private void OnRequestNavigate(object sender, RequestNavigateEventArgs e)
    {
        Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true })?.Dispose();
        e.Handled = true;
    }
}
