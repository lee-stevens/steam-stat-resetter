using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using SteamStatResetter.ViewModels;

namespace SteamStatResetter.Views;

public partial class ConfirmWindow : Window
{
    public sealed record Item(int Number, GameRow Game, bool HiddenByFilter)
    {
        public string Note => HiddenByFilter ? "Hidden by filters" : "";
    }

    private readonly ResetPlan _plan;
    private readonly string _expected;

    public ConfirmWindow(ResetPlan plan)
    {
        InitializeComponent();
        _plan = plan;
        var games = plan.Games;
        _expected = games.Count.ToString(CultureInfo.InvariantCulture);

        GamesList.ItemsSource = games.Select((g, i) => new Item(i + 1, g, plan.HiddenByFilter.Contains(g.AppId))).ToList();
        IdList.Text = string.Join(Environment.NewLine, games.Select(g => $"{g.AppId,-8} {g.Name}"));

        var unlocked = games.Sum(g => g.Achievements?.Unlocked ?? 0);
        var unknown = games.Count(g => g.Achievements is null);

        Heading.Text = $"Reset {games.Count} game{(games.Count == 1 ? "" : "s")}";
        ModeText.Text = plan.AchievementsToo
            ? "All stats AND all achievements in the games below will be wiped."
            : "All stats in the games below will be wiped. Achievements are kept.";
        GamesValue.Text = _expected;
        PlaytimeValue.Text = GameRow.FormatPlaytime(games.Sum(g => g.PlaytimeMinutes));
        AchievementsValue.Text = plan.AchievementsToo ? unlocked.ToString("N0", CultureInfo.CurrentCulture) : "0";
        AchievementsLabel.Text = plan.AchievementsToo ? "unlocked achievements re-locked" : "achievements affected";
        UnknownValue.Text = unknown.ToString(CultureInfo.CurrentCulture);

        var hidden = plan.HiddenByFilter.Count;
        HiddenWarning.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
        HiddenWarningText.Text = $"{hidden} of these game(s) are ticked but hidden by your current filters, so you may not " +
                                 "have seen them in the main list. They are highlighted below. Cancel if they shouldn't be here.";

        Warning.Text = "This changes your Steam account and cannot be undone. Only the App IDs listed here will be reset; " +
                       "anything not on this list is untouched. Protected games are never included.";
        CountToType.Text = _expected;
        ConfirmButton.Content = $"Reset {games.Count} game{(games.Count == 1 ? "" : "s")}";

        Loaded += (_, _) => ConfirmInput.Focus();
    }

    private void OnConfirmInputChanged(object sender, TextChangedEventArgs e) =>
        ConfirmButton.IsEnabled = _plan.Games.Count > 0 && ConfirmInput.Text.Trim() == _expected;

    private void OnCopyIds(object sender, RoutedEventArgs e)
    {
        Clipboard.SetText(string.Join(", ", _plan.Games.Select(g => g.AppId)));
        CopyButton.Content = "Copied";
    }

    private void OnConfirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
