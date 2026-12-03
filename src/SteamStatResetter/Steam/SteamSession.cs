using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace SteamStatResetter.Steam;

/// <summary>
/// A connection to the running Steam client through steamclient64.dll, registered as a single game.
/// This is the same approach SAM uses: set SteamAppId, load steamclient, then call the C++ interfaces through their vtables.
/// One session per process: Steam ties the process to the App ID it first connects with.
/// </summary>
internal sealed unsafe partial class SteamSession : IDisposable
{
    public const int UserStatsReceivedId = 1101; // k_iSteamUserStatsCallbacks + 1
    public const int UserStatsStoredId = 1102;   // k_iSteamUserStatsCallbacks + 2

    private const uint LoadWithAlteredSearchPath = 0x8;

    // Interface versions SAM 7 uses. Steam keeps serving old versions, so these stay stable.
    private const string ClientVersion = "SteamClient018";
    private const string UserVersion = "SteamUser012";
    private const string UtilsVersion = "SteamUtils005";
    private const string UserStatsVersion = "STEAMUSERSTATS_INTERFACE_VERSION013";

    private static class ClientSlot
    {
        public const int CreateSteamPipe = 0, BReleaseSteamPipe = 1, ConnectToGlobalUser = 2, ReleaseUser = 4,
            GetISteamUser = 5, GetISteamUtils = 9, GetISteamUserStats = 13;
    }

    private static class UserSlot { public const int BLoggedOn = 1, GetSteamID = 2; }

    private static class UtilsSlot { public const int GetAppID = 9; }

    // MSVC places overloads in reverse order, but each GetStat/SetStat pair occupies two slots either way.
    private static class UserStatsSlot
    {
        public const int GetAchievement = 5, StoreStats = 9, GetNumAchievements = 13, GetAchievementName = 14,
            RequestUserStats = 15, ResetAllStats = 20;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CallbackMsg
    {
        public int User;
        public int Id;
        public byte* Param;
        public int ParamSize;
    }

    private readonly nint _client;
    private readonly int _pipe;
    private int _user;
    private nint _steamUser, _utils, _userStats;
    private readonly delegate* unmanaged<int, CallbackMsg*, int*, byte> _getCallback;
    private readonly delegate* unmanaged<int, byte> _freeLastCallback;

    private SteamSession(nint module, nint client, int pipe)
    {
        _client = client;
        _pipe = pipe;
        _getCallback = (delegate* unmanaged<int, CallbackMsg*, int*, byte>)Export(module, "Steam_BGetCallback");
        _freeLastCallback = (delegate* unmanaged<int, byte>)Export(module, "Steam_FreeLastCallback");
    }

    public static SteamSession Open(uint appId)
    {
        var steamPath = SteamLocal.FindInstallPath()
            ?? throw new WorkerException(WorkerExit.SteamNotFound, "Could not find a Steam install containing steamclient64.dll.");

        // Steam reads this when the process connects and registers it as that game ("Game process added").
        Environment.SetEnvironmentVariable("SteamAppId", appId.ToString(CultureInfo.InvariantCulture));
        Environment.SetEnvironmentVariable("PATH", $"{steamPath};{Path.Combine(steamPath, "bin")};{Environment.GetEnvironmentVariable("PATH")}");
        SetDllDirectoryW(steamPath);

        var module = LoadLibraryExW(Path.Combine(steamPath, "steamclient64.dll"), 0, LoadWithAlteredSearchPath);
        if (module == 0)
            throw new WorkerException(WorkerExit.SteamNotFound, $"Failed to load steamclient64.dll (Win32 error {Marshal.GetLastPInvokeError()}).");

        var createInterface = (delegate* unmanaged<byte*, int*, nint>)Export(module, "CreateInterface");
        nint client;
        fixed (byte* name = Ascii(ClientVersion)) client = createInterface(name, null);
        if (client == 0)
            throw new WorkerException(WorkerExit.SteamNotRunning, $"steamclient64.dll does not provide {ClientVersion}.");

        var pipe = Call<int>(client, ClientSlot.CreateSteamPipe);
        if (pipe == 0)
            throw new WorkerException(WorkerExit.SteamNotRunning, "Could not open a pipe to Steam. Is Steam running?");

        var session = new SteamSession(module, client, pipe);
        try
        {
            session.Connect(appId);
            return session;
        }
        catch
        {
            session.Dispose();
            throw;
        }
    }

    private void Connect(uint appId)
    {
        _user = ((delegate* unmanaged<nint, int, int>)Slot(_client, ClientSlot.ConnectToGlobalUser))(_client, _pipe);
        if (_user == 0)
            throw new WorkerException(WorkerExit.SteamNotRunning, "Could not connect to the Steam user. Is Steam logged in?");

        _steamUser = GetInterface(ClientSlot.GetISteamUser, UserVersion, withUser: true);
        _utils = GetInterface(ClientSlot.GetISteamUtils, UtilsVersion, withUser: false);
        _userStats = GetInterface(ClientSlot.GetISteamUserStats, UserStatsVersion, withUser: true);

        if (Call<byte>(_steamUser, UserSlot.BLoggedOn) == 0)
            throw new WorkerException(WorkerExit.SteamNotRunning, "Steam is not logged on (offline mode cannot sync stats).");

        var boundAppId = Call<uint>(_utils, UtilsSlot.GetAppID);
        if (boundAppId != appId)
            throw new WorkerException(WorkerExit.AppIdMismatch, $"Steam bound this process to app {boundAppId}, expected {appId}.");
    }

    public ulong GetSteamId()
    {
        // Member functions returning a class use a hidden return pointer under MSVC.
        ulong id;
        ((delegate* unmanaged<nint, ulong*, ulong*>)Slot(_steamUser, UserSlot.GetSteamID))(_steamUser, &id);
        return id;
    }

    public ulong RequestUserStats(ulong steamId) =>
        ((delegate* unmanaged<nint, ulong, ulong>)Slot(_userStats, UserStatsSlot.RequestUserStats))(_userStats, steamId);

    public uint GetNumAchievements() => Call<uint>(_userStats, UserStatsSlot.GetNumAchievements);

    public string? GetAchievementName(uint index) =>
        Marshal.PtrToStringUTF8((nint)((delegate* unmanaged<nint, uint, byte*>)Slot(_userStats, UserStatsSlot.GetAchievementName))(_userStats, index));

    public bool? IsAchievementUnlocked(string name)
    {
        byte achieved;
        fixed (byte* n = Utf8(name))
        {
            var ok = ((delegate* unmanaged<nint, byte*, byte*, byte>)Slot(_userStats, UserStatsSlot.GetAchievement))(_userStats, n, &achieved);
            return ok != 0 ? achieved != 0 : null;
        }
    }

    public bool ResetAllStats(bool achievementsToo) =>
        ((delegate* unmanaged<nint, byte, byte>)Slot(_userStats, UserStatsSlot.ResetAllStats))(_userStats, achievementsToo ? (byte)1 : (byte)0) != 0;

    public bool StoreStats() => Call<byte>(_userStats, UserStatsSlot.StoreStats) != 0;

    /// <summary>
    /// Pumps Steam callbacks until one with <paramref name="callbackId"/> arrives for <paramref name="appId"/>.
    /// Both UserStatsReceived_t and UserStatsStored_t start with { uint64 m_nGameID; EResult m_eResult; }.
    /// </summary>
    public bool WaitForCallback(int callbackId, uint appId, TimeSpan timeout, out int result)
    {
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < timeout)
        {
            CallbackMsg msg;
            int call;
            while (_getCallback(_pipe, &msg, &call) != 0)
            {
                try
                {
                    if (msg.Id == callbackId && msg.ParamSize >= 12 && (uint)(*(ulong*)msg.Param & 0xFFFFFF) == appId)
                    {
                        result = *(int*)(msg.Param + 8);
                        return true;
                    }
                }
                finally
                {
                    _freeLastCallback(_pipe);
                }
            }
            Thread.Sleep(50);
        }

        result = 0;
        return false;
    }

    public void Dispose()
    {
        if (_user != 0)
        {
            ((delegate* unmanaged<nint, int, int, void>)Slot(_client, ClientSlot.ReleaseUser))(_client, _pipe, _user);
            _user = 0;
        }
        ((delegate* unmanaged<nint, int, byte>)Slot(_client, ClientSlot.BReleaseSteamPipe))(_client, _pipe);
    }

    private nint GetInterface(int slot, string version, bool withUser)
    {
        nint iface;
        fixed (byte* v = Ascii(version))
        {
            iface = withUser
                ? ((delegate* unmanaged<nint, int, int, byte*, nint>)Slot(_client, slot))(_client, _user, _pipe, v)
                : ((delegate* unmanaged<nint, int, byte*, nint>)Slot(_client, slot))(_client, _pipe, v);
        }
        return iface != 0 ? iface : throw new WorkerException(WorkerExit.SteamNotRunning, $"Steam did not provide interface {version}.");
    }

    private static T Call<T>(nint iface, int slot) where T : unmanaged =>
        ((delegate* unmanaged<nint, T>)Slot(iface, slot))(iface);

    private static void* Slot(nint iface, int index) => (*(void***)iface)[index];

    private static void* Export(nint module, string name) =>
        (void*)(NativeLibrary.TryGetExport(module, name, out var address)
            ? address
            : throw new WorkerException(WorkerExit.SteamNotFound, $"steamclient64.dll has no export {name}."));

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s + '\0');

    private static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + '\0');

    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetDllDirectoryW(string path);

    [LibraryImport("kernel32", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint LoadLibraryExW(string path, nint file, uint flags);
}
