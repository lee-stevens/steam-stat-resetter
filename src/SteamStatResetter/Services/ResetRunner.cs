using System.Diagnostics;
using System.Globalization;
using SteamStatResetter.Steam;

namespace SteamStatResetter.Services;

public sealed record ResetOutcome(bool Succeeded, string Message);

/// <summary>Runs one reset in a child copy of this exe, since Steam binds a process to one App ID.</summary>
public static class ResetRunner
{
    private static readonly TimeSpan WorkerTimeout = TimeSpan.FromSeconds(45);

    public static async Task<ResetOutcome> RunAsync(uint appId, bool achievementsToo, Action<string> log)
    {
        var start = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList = { "--reset", appId.ToString(CultureInfo.InvariantCulture), achievementsToo ? "1" : "0" },
        };

        using var worker = Process.Start(start) ?? throw new InvalidOperationException("Could not start the reset worker.");
        string? result = null;
        worker.OutputDataReceived += (_, e) =>
        {
            if (e.Data is null) return;
            if (e.Data.StartsWith(ResetWorker.ResultPrefix, StringComparison.Ordinal))
                result = e.Data[ResetWorker.ResultPrefix.Length..];
            else
                log(e.Data);
        };
        worker.ErrorDataReceived += (_, e) => { if (e.Data is not null) log(e.Data); };
        worker.BeginOutputReadLine();
        worker.BeginErrorReadLine();

        using var timeout = new CancellationTokenSource(WorkerTimeout);
        try
        {
            await worker.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            worker.Kill(entireProcessTree: true);
            return new ResetOutcome(false, $"Timed out after {WorkerTimeout.TotalSeconds:0}s; worker killed.");
        }

        var exit = (WorkerExit)worker.ExitCode;
        return new ResetOutcome(exit == WorkerExit.Ok, result ?? $"Worker exited with {exit}.");
    }
}
