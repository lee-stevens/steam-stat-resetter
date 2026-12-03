using System.Diagnostics;
using Microsoft.Win32;

namespace SteamStatResetter.Steam;

/// <summary>Facts about the locally installed and running Steam client.</summary>
internal static class SteamLocal
{
    private const ulong SteamId64Base = 76561197960265728;

    /// <summary>Steam's install folder, or null when no folder containing steamclient64.dll is registered.</summary>
    public static string? FindInstallPath()
    {
        string?[] candidates =
        [
            Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string,
            Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam")?.GetValue("InstallPath") as string,
            Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Valve\Steam")?.GetValue("InstallPath") as string,
        ];

        return candidates
            .OfType<string>()
            .Select(Path.GetFullPath)
            .FirstOrDefault(p => File.Exists(Path.Combine(p, "steamclient64.dll")));
    }

    /// <summary>SteamID64 of the account currently logged in to the Steam client, if any.</summary>
    public static ulong? ActiveSteamId()
    {
        var accountId = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess")?.GetValue("ActiveUser") as int?;
        return accountId is > 0 ? SteamId64Base + (uint)accountId.Value : null;
    }

    public static bool IsRunning()
    {
        var processes = Process.GetProcessesByName("steam");
        foreach (var p in processes) p.Dispose();
        return processes.Length > 0;
    }
}
