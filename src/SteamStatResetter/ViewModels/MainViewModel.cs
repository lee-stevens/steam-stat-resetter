using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SteamStatResetter.Services;
using SteamStatResetter.Steam;

namespace SteamStatResetter.ViewModels;

/// <summary>
/// A frozen list of games to reset. Built once, shown in full on the confirmation screen,
/// and then run exactly as shown: later ticks, unticks or filter changes cannot alter it.
/// </summary>
public sealed record ResetPlan(IReadOnlyList<GameRow> Games, bool AchievementsToo, IReadOnlySet<uint> HiddenByFilter);

public sealed partial class MainViewModel : ObservableObject
{
    private const int AchievementFetchParallelism = 8;

    /// <summary>Bump when the first-run notice changes materially, so everyone sees it again.</summary>
    public const int NoticeVersion = 1;

    // Gap between workers so Steam logs "Game process removed" before the next app attaches.
    private static readonly TimeSpan GapBetweenResets = TimeSpan.FromMilliseconds(400);

    private readonly SynchronizationContext _ui = SynchronizationContext.Current
        ?? throw new InvalidOperationException("MainViewModel must be created on the UI thread.");
    private readonly StringBuilder _log = new();
    private readonly HashSet<uint> _protectedAppIds;
    private CancellationTokenSource? _resetCts;
    private int _acceptedNoticeVersion;

    public MainViewModel()
    {
        GamesView = CollectionViewSource.GetDefaultView(Games);
        GamesView.Filter = o => o is GameRow row && Filter.Matches(row, DateTimeOffset.Now);
        Filter.Changed += (_, _) => RefreshFilter();

        var settings = AppData.LoadSettings(out var settingsWarning);
        _protectedAppIds = [.. settings.ProtectedAppIds ?? []];
        _acceptedNoticeVersion = settings.AcceptedNoticeVersion;
        ApiKey = settings.ApiKey;
        SteamId = string.IsNullOrWhiteSpace(settings.SteamId)
            ? SteamLocal.ActiveSteamId()?.ToString(CultureInfo.InvariantCulture) ?? ""
            : settings.SteamId;
        AchievementsToo = true;
        StatusText = "Enter your Web API key and load your library.";
        if (settingsWarning is not null)
        {
            StatusText = settingsWarning;
            AppendLog(settingsWarning);
        }
    }

    public ObservableCollection<GameRow> Games { get; } = [];

    public ICollectionView GamesView { get; }

    public GameFilter Filter { get; } = new();

    /// <summary>Shows the plan and returns true only if the user confirmed it. Supplied by the view.</summary>
    public Func<ResetPlan, bool>? ConfirmReset { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadGamesCommand))]
    public partial string SteamId { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadGamesCommand))]
    public partial string ApiKey { get; set; }

    [ObservableProperty]
    public partial bool AchievementsToo { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(LoadGamesCommand), nameof(ResetSelectedCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    public partial bool IsBusy { get; set; }

    [ObservableProperty]
    public partial bool IsResetting { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ResetSelectedCommand))]
    public partial int SelectedCount { get; set; }

    /// <summary>Ticked games the current filters hide, which are easy to forget about.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasHiddenSelection))]
    public partial int HiddenSelectedCount { get; set; }

    [ObservableProperty]
    public partial int ShownCount { get; set; }

    [ObservableProperty]
    public partial int ProtectedCount { get; set; }

    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial double ProgressMax { get; set; }

    [ObservableProperty]
    public partial string StatusText { get; set; }

    [ObservableProperty]
    public partial string LogText { get; set; } = "";

    public bool IsIdle => !IsBusy;

    public bool HasHiddenSelection => HiddenSelectedCount > 0;

    public bool NeedsNotice => _acceptedNoticeVersion < NoticeVersion;

    public void AcceptNotice()
    {
        _acceptedNoticeVersion = NoticeVersion;
        SaveSettings();
    }

    private bool CanLoad() => !IsBusy && ulong.TryParse(SteamId, out _) && !string.IsNullOrWhiteSpace(ApiKey);

    [RelayCommand(CanExecute = nameof(CanLoad))]
    private async Task LoadGamesAsync()
    {
        var steamId = ulong.Parse(SteamId, CultureInfo.InvariantCulture);
        var api = new SteamWebApi(ApiKey.Trim());
        SaveSettings();

        IsBusy = true;
        try
        {
            StatusText = "Loading library…";
            var owned = await api.GetOwnedGamesAsync(steamId, CancellationToken.None);

            foreach (var row in Games) row.PropertyChanged -= OnRowChanged;
            Games.Clear();
            foreach (var game in owned)
            {
                var row = new GameRow(game, _protectedAppIds.Contains(game.AppId));
                row.PropertyChanged += OnRowChanged;
                Games.Add(row);
            }
            UpdateCounts();
            AppendLog($"Loaded {owned.Count} games.");

            var withStats = Games.Where(g => g.HasStats).ToList();
            foreach (var row in withStats) row.AchievementsNote = "…";
            Progress = 0;
            ProgressMax = withStats.Count;
            var done = 0;
            var failed = 0;

            await Parallel.ForEachAsync(withStats, new ParallelOptions { MaxDegreeOfParallelism = AchievementFetchParallelism }, async (row, ct) =>
            {
                AchievementCount? count = null;
                string? error = null;
                try
                {
                    count = await api.GetAchievementCountAsync(steamId, row.AppId, ct);
                }
                catch (Exception e) when (e is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
                {
                    error = e.Message;
                    Interlocked.Increment(ref failed);
                }

                var finished = Interlocked.Increment(ref done);
                Post(() =>
                {
                    row.Achievements = count;
                    row.AchievementsNote = error is null ? "" : "unavailable";
                    if (error is not null) row.Status = error;
                    Progress = finished;
                    StatusText = $"Loading achievements {finished}/{withStats.Count}…";
                });
            });

            RefreshFilter();
            StatusText = failed == 0
                ? $"{Games.Count} games loaded."
                : $"{Games.Count} games loaded; achievements unavailable for {failed} (see Status column).";
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            StatusText = $"Could not load library: {e.Message}";
            AppendLog(StatusText);
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool CanReset() => !IsBusy && SelectedCount > 0;

    [RelayCommand(CanExecute = nameof(CanReset))]
    private async Task ResetSelectedAsync()
    {
        if (!SteamLocal.IsRunning())
        {
            StatusText = "Steam isn't running. Start Steam and log in first.";
            return;
        }

        var shown = GamesView.Cast<GameRow>().ToHashSet();
        var targets = Games.Where(g => g.IsSelected && !g.IsProtected).ToArray();
        var plan = new ResetPlan(
            targets,
            AchievementsToo,
            targets.Where(g => !shown.Contains(g)).Select(g => g.AppId).ToHashSet());

        if (ConfirmReset?.Invoke(plan) != true)
        {
            StatusText = "Reset cancelled. Nothing was changed.";
            return;
        }

        IsBusy = true;
        IsResetting = true;
        using var cts = _resetCts = new CancellationTokenSource();
        Progress = 0;
        ProgressMax = plan.Games.Count;
        int succeeded = 0, failed = 0, skipped = 0;
        TryAppendHistory($"BATCH {plan.Games.Count} game(s), achievements {(plan.AchievementsToo ? "included" : "kept")}: " +
                         string.Join(", ", plan.Games.Select(g => g.AppId)));
        try
        {
            foreach (var (index, row) in plan.Games.Index())
            {
                if (cts.IsCancellationRequested)
                {
                    AppendLog("Stopped by user.");
                    break;
                }

                Progress = index + 1;
                // Protecting a game mid-run still saves it.
                if (row.IsProtected)
                {
                    skipped++;
                    row.Status = "Skipped: protected.";
                    AppendLog($"── {row.Name} ({row.AppId}) skipped: protected");
                    TryAppendHistory($"SKIP {row.AppId} {row.Name}: protected");
                    continue;
                }

                StatusText = $"Resetting {index + 1}/{plan.Games.Count}: {row.Name}";
                row.State = RowState.Working;
                row.Status = "Resetting…";
                AppendLog($"── {row.Name} ({row.AppId})");

                ResetOutcome outcome;
                try
                {
                    outcome = await ResetRunner.RunAsync(row.AppId, plan.AchievementsToo, line => Post(() => AppendLog("   " + line)));
                }
                catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
                {
                    outcome = new ResetOutcome(false, $"Could not start the reset worker: {e.Message}");
                }

                row.State = outcome.Succeeded ? RowState.Succeeded : RowState.Failed;
                row.Status = outcome.Message;
                AppendLog("   " + outcome.Message);
                TryAppendHistory($"{(outcome.Succeeded ? "OK  " : "FAIL")} {row.AppId} {row.Name}: {outcome.Message}");
                if (outcome.Succeeded)
                {
                    succeeded++;
                    row.IsSelected = false;
                    if (plan.AchievementsToo && row.Achievements is { } a)
                        row.Achievements = a with { Unlocked = 0 };
                }
                else
                {
                    failed++;
                }

                await Task.Delay(GapBetweenResets);
            }

            StatusText = $"Done: {succeeded} reset, {failed} failed" +
                         (skipped > 0 ? $", {skipped} skipped" : "") +
                         (cts.IsCancellationRequested ? ", stopped early" : "") + ".";
        }
        finally
        {
            _resetCts = null;
            IsResetting = false;
            IsBusy = false;
            UpdateCounts();
        }
    }

    [RelayCommand]
    private void StopReset() => _resetCts?.Cancel();

    [RelayCommand]
    private void TickShown()
    {
        foreach (var row in GamesView.Cast<GameRow>().Where(r => r.CanTick)) row.IsSelected = true;
    }

    [RelayCommand]
    private void UntickShown()
    {
        foreach (var row in GamesView.Cast<GameRow>()) row.IsSelected = false;
    }

    [RelayCommand]
    private void UntickAll()
    {
        foreach (var row in Games) row.IsSelected = false;
    }

    [RelayCommand]
    private void ClearFilters() => Filter.Clear();

    [RelayCommand]
    private void ShowTicked()
    {
        Filter.Clear();
        Filter.OnlyWithStats = false;
        Filter.OnlyTicked = true;
    }

    /// <summary>Ticks all given rows, or unticks them if they are all ticked already. Protected rows are left alone.</summary>
    public void ToggleRows(IReadOnlyCollection<GameRow> rows)
    {
        var tickable = rows.Where(r => r.CanTick).ToList();
        var tick = tickable.Any(r => !r.IsSelected);
        foreach (var row in tickable) row.IsSelected = tick;
    }

    private void RefreshFilter()
    {
        GamesView.Refresh();
        UpdateCounts();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(GameRow.IsSelected):
                UpdateCounts();
                break;
            case nameof(GameRow.IsProtected) when sender is GameRow row:
                if (row.IsProtected) _protectedAppIds.Add(row.AppId);
                else _protectedAppIds.Remove(row.AppId);
                SaveSettings();
                UpdateCounts();
                AppendLog($"{row.Name} ({row.AppId}) {(row.IsProtected ? "protected" : "no longer protected")}.");
                break;
        }
    }

    private void UpdateCounts()
    {
        var shown = GamesView.Cast<GameRow>().ToHashSet();
        ShownCount = shown.Count;
        SelectedCount = Games.Count(g => g.IsSelected);
        HiddenSelectedCount = Games.Count(g => g.IsSelected && !shown.Contains(g));
        ProtectedCount = Games.Count(g => g.IsProtected);
    }

    private void SaveSettings()
    {
        try
        {
            AppData.SaveSettings(new Settings(ApiKey.Trim(), SteamId.Trim(), [.. _protectedAppIds.Order()], _acceptedNoticeVersion));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            StatusText = $"Could not save settings: {e.Message}";
            AppendLog(StatusText);
        }
    }

    /// <summary>The history log is a record, not a gate: a write failure is reported but never stops a batch.</summary>
    private void TryAppendHistory(string line)
    {
        try
        {
            AppData.AppendHistory(line);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            AppendLog($"   Warning: could not write {AppData.HistoryPath}: {e.Message}");
        }
    }

    private void AppendLog(string line)
    {
        _log.Append(DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)).Append("  ").AppendLine(line);
        LogText = _log.ToString();
    }

    private void Post(Action action) => _ui.Post(_ => action(), null);
}
