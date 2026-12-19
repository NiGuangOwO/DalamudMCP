using System;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Plugin.Services;
using DalamudMCP.Mcp;

namespace DalamudMCP;

/// <summary>
/// Marshals work onto the game's framework thread.
///
/// Game memory (object table, player state, addons) is only guaranteed stable
/// while the client's own update loop is running, so every read goes through here.
/// A bounded timeout is essential: if the game is mid-zone or the framework thread
/// is wedged, we must return an error to the agent rather than hanging the HTTP
/// request forever.
/// </summary>
public sealed class GameThread : IGameThread, IDisposable
{
    private readonly IFramework framework;
    private readonly Action<string> log;
    private readonly TimeSpan timeout;

    public GameThread(IFramework framework, Action<string> log, TimeSpan timeout)
    {
        this.framework = framework;
        this.log = log;
        this.timeout = timeout;
    }

    public async Task<T> InvokeAsync<T>(Func<T> func)
    {
        if (framework.IsFrameworkUnloading)
            throw new TargetInvocationCancelledException("The game client is shutting down; no game data is available.");

        var timedOut = 0;
        var work = framework.RunOnFrameworkThread(() =>
        {
            if (Volatile.Read(ref timedOut) != 0)
                throw new TargetInvocationCancelledException("Framework call was cancelled after timing out.");
            return func();
        });
        using var delayCts = new CancellationTokenSource();
        var delay = Task.Delay(timeout, delayCts.Token);
        var completed = await Task.WhenAny(work, delay).ConfigureAwait(false);
        if (!ReferenceEquals(completed, work))
        {
            Interlocked.Exchange(ref timedOut, 1);
            _ = work.ContinueWith(
                t => { var ex = t.Exception?.GetBaseException(); if (ex is not null and not TargetInvocationCancelledException) log($"late framework fault: {ex.GetType().Name}: {ex.Message}"); },
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            throw new TargetInvocationCancelledException(
                $"Timed out after {timeout.TotalSeconds:0.#}s waiting for the game's framework thread. " +
                "The client may be loading, zoned, or busy.");
        }

        delayCts.Cancel();
        return await work.ConfigureAwait(false);
    }

    public void Dispose()
    {
        _ = log;
    }
}
