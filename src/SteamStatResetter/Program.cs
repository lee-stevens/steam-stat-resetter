using SteamStatResetter.Steam;

namespace SteamStatResetter;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // Steam binds a process to a single App ID, so each reset runs in a child copy of this exe:
        //   SteamStatResetter.exe --reset <appId> [1|0]
        //   SteamStatResetter.exe --inspect <appId>    (read-only: load stats and count achievements)
        switch (args)
        {
            case ["--reset", ..]:
                return ResetWorker.Run(args[1..], inspectOnly: false);
            case ["--inspect", ..]:
                return ResetWorker.Run(args[1..], inspectOnly: true);
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}
