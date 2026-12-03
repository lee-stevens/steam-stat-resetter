using System.Globalization;

namespace SteamStatResetter.Steam;

internal enum WorkerExit
{
    Ok = 0,
    Error = 1,
    BadArguments = 2,
    SteamNotFound = 10,
    SteamNotRunning = 11,
    AppIdMismatch = 12,
    StatsUnavailable = 13,
    ResetRejected = 14,
    StoreFailed = 15,
}

internal sealed class WorkerException(WorkerExit code, string message) : Exception(message)
{
    public WorkerExit Code { get; } = code;
}

/// <summary>
/// Headless child process that resets one game. Writes progress lines to stdout and finishes with
/// a single "RESULT ..." line; the exit code is a <see cref="WorkerExit"/>.
/// </summary>
internal static class ResetWorker
{
    public const string ResultPrefix = "RESULT ";

    private static readonly TimeSpan StatsTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StoreTimeout = TimeSpan.FromSeconds(10);

    public static int Run(string[] args, bool inspectOnly)
    {
        if (args.Length == 0 || !uint.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out var appId) || appId == 0)
            return Finish(WorkerExit.BadArguments, "Usage: --reset <appId> [1|0]");
        var achievementsToo = args is not [_, "0", ..];

        try
        {
            using var steam = SteamSession.Open(appId);
            var steamId = steam.GetSteamId();
            Log($"Registered with Steam as app {appId} (user {steamId}).");

            // The step that makes reset reliable: load this user's stats for the game before touching them.
            steam.RequestUserStats(steamId);
            var received = steam.WaitForCallback(SteamSession.UserStatsReceivedId, appId, StatsTimeout, out var statsResult);
            if (received && statsResult != EResult.Ok)
                return Finish(WorkerExit.StatsUnavailable, $"Steam would not load stats ({EResult.Describe(statsResult)}). The game may have no stats.");
            if (!received)
                Log("No stats callback within timeout; trying the reset anyway.");

            var total = steam.GetNumAchievements();
            var unlocked = Enumerable.Range(0, (int)total)
                .Select(i => steam.GetAchievementName((uint)i))
                .Count(name => name is not null && steam.IsAchievementUnlocked(name) == true);
            Log($"Before reset: {unlocked}/{total} achievements unlocked.");

            if (inspectOnly)
                return Finish(WorkerExit.Ok, $"Inspect only: stats {(received ? "loaded" : "not confirmed")}, {unlocked}/{total} achievements unlocked.");

            if (!steam.ResetAllStats(achievementsToo))
                return Finish(WorkerExit.ResetRejected, received
                    ? "Steam rejected ResetAllStats."
                    : "Stats never loaded, so Steam rejected the reset.");

            if (!steam.StoreStats())
                return Finish(WorkerExit.StoreFailed, "Steam rejected StoreStats.");

            if (!steam.WaitForCallback(SteamSession.UserStatsStoredId, appId, StoreTimeout, out var storeResult))
                return Finish(WorkerExit.Ok, $"Reset sent ({unlocked}/{total} were unlocked); Steam did not confirm the store in time.");
            if (storeResult != EResult.Ok)
                return Finish(WorkerExit.StoreFailed, $"Steam refused to store the reset ({EResult.Describe(storeResult)}). Stats may be server-protected.");

            return Finish(WorkerExit.Ok, achievementsToo
                ? $"Reset: {unlocked}/{total} achievements re-locked, stats cleared."
                : "Reset: stats cleared, achievements kept.");
        }
        catch (WorkerException e)
        {
            return Finish(e.Code, e.Message);
        }
        catch (Exception e)
        {
            return Finish(WorkerExit.Error, $"{e.GetType().Name}: {e.Message}");
        }
    }

    private static void Log(string message) => Console.WriteLine(message);

    private static int Finish(WorkerExit code, string message)
    {
        Console.WriteLine(ResultPrefix + message);
        return (int)code;
    }

    private static class EResult
    {
        public const int Ok = 1;

        public static string Describe(int value) => value switch
        {
            2 => "Fail",
            3 => "NoConnection",
            8 => "InvalidParam",
            15 => "AccessDenied",
            16 => "Timeout",
            _ => $"EResult {value}",
        };
    }
}
