using System;
using System.Threading;

namespace DalamudMCP.Events;

/// <summary>
/// Aggregates the event subsystem so it can be handed to tools as one object and
/// disposed with the plugin. The collector is created lazily on server start and
/// torn down on stop, so a stopped listener records nothing.
/// </summary>
public sealed class EventHub : IDisposable
{
    private volatile EventCollector? collector;
    private CancellationTokenSource stopCts = new();

    public EventBuffer Buffer { get; } = new();

    public EventCollector? Collector => collector;

    public CancellationToken StopToken => stopCts.Token;

    public void Start(GameServices svc, EventCollectionConfig config)
    {
        Stop();
        var old = stopCts;
        stopCts = new CancellationTokenSource();
        try { old.Dispose(); } catch { }
        collector = new EventCollector(svc, Buffer, config);
    }

    public void Stop()
    {
        try { stopCts.Cancel(); } catch { }
        collector?.Dispose();
        collector = null;
    }

    public void Dispose()
    {
        Stop();
        try { stopCts.Dispose(); } catch { }
    }
}
