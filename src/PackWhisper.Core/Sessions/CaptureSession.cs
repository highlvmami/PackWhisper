using PackWhisper.Core.Dissection;
using PackWhisper.Core.Packets;
using PackWhisper.Core.Sources;
using PackWhisper.Core.Tracking;
using PackWhisper.Plugin.Abstractions;

namespace PackWhisper.Core.Sessions;

public enum SessionState { Created, Running, Paused, Completed, Stopped, Failed }

/// <summary>
/// One capture/analysis session: pulls packets from an <see cref="IPacketSource"/>,
/// runs them through the <see cref="DissectionPipeline"/>, stores them in memory and
/// raises <see cref="PacketDecoded"/> for listeners (UI broadcaster; later connection
/// tracking, analyzers, quest engine).
/// </summary>
public sealed class CaptureSession : IAsyncDisposable
{
    private readonly DissectionPipeline _pipeline;
    private readonly CancellationTokenSource _stop = new();
    private readonly object _gate = new();
    private TaskCompletionSource _resumeSignal = CreateSignal(completed: true);
    private Task? _runTask;
    private long _nextNumber = 1;
    private long _droppedWhilePaused;

    /// <param name="tracking">Creates the connection tracker for this session; null = packets only (no NetEvents).</param>
    public CaptureSession(IPacketSource source, DissectionPipeline pipeline, Func<Guid, NetEventEngine>? tracking = null)
    {
        Source = source;
        _pipeline = pipeline;
        Tracker = tracking?.Invoke(Id);
    }

    /// <summary>Connection tracking and event production (B1–B10). Null when tracking is off.</summary>
    public NetEventEngine? Tracker { get; }

    /// <summary>Events of this session, in memory only (H3).</summary>
    public EventStore Events { get; } = new();

    /// <summary>Raised on the capture thread after <see cref="PacketDecoded"/> when the packet produced events.</summary>
    public event Action<CaptureSession, IReadOnlyList<NetEvent>>? EventsProduced;

    public Guid Id { get; } = Guid.NewGuid();
    public IPacketSource Source { get; }
    public PacketStore Packets { get; } = new();
    public SessionState State { get; private set; } = SessionState.Created;
    public DateTimeOffset StartedAt { get; private set; }
    public Exception? Error { get; private set; }

    /// <summary>Live packets discarded because the session was paused.</summary>
    public long DroppedWhilePaused => Interlocked.Read(ref _droppedWhilePaused);

    /// <summary>Raised on the capture thread for every decoded packet. Handlers must be fast.</summary>
    public event Action<CaptureSession, PacketInfo>? PacketDecoded;

    public event Action<CaptureSession, SessionState>? StateChanged;

    /// <summary>Completes when the source ends, the session is stopped or fails.</summary>
    public Task Completion => _runTask ?? Task.CompletedTask;

    public void Start()
    {
        lock (_gate)
        {
            if (State != SessionState.Created) throw new InvalidOperationException("Session already started.");
            StartedAt = DateTimeOffset.UtcNow;
            SetState(SessionState.Running);
            _runTask = Task.Run(RunAsync);
        }
    }

    public void Pause()
    {
        lock (_gate)
        {
            if (State != SessionState.Running) return;
            _resumeSignal = CreateSignal(completed: false);
            SetState(SessionState.Paused);
        }
    }

    public void Resume()
    {
        lock (_gate)
        {
            if (State != SessionState.Paused) return;
            SetState(SessionState.Running);
            _resumeSignal.TrySetResult();
        }
    }

    public async Task StopAsync()
    {
        lock (_gate)
        {
            if (State is SessionState.Completed or SessionState.Stopped or SessionState.Failed) return;
        }

        _stop.Cancel();
        _resumeSignal.TrySetResult();
        try { await Completion.ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }

    private async Task RunAsync()
    {
        try
        {
            await foreach (var raw in Source.ReadAsync(_stop.Token).ConfigureAwait(false))
            {
                if (State == SessionState.Paused)
                {
                    if (Source.IsLive)
                    {
                        // Live traffic keeps flowing; we don't record what we didn't show.
                        Interlocked.Increment(ref _droppedWhilePaused);
                        continue;
                    }

                    // Offline source: just wait. Nothing is lost.
                    await _resumeSignal.Task.WaitAsync(_stop.Token).ConfigureAwait(false);
                }

                var info = _pipeline.Decode(raw, _nextNumber++);
                // Tracking runs before listeners see the packet, so its notes (retransmission ...) are in the row.
                var events = Tracker?.Process(info);
                Packets.Add(info);
                PacketDecoded?.Invoke(this, info);
                if (events is { Count: > 0 })
                {
                    Events.AddRange(events);
                    EventsProduced?.Invoke(this, events);
                }
            }

            Finish(_stop.IsCancellationRequested ? SessionState.Stopped : SessionState.Completed);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
            Finish(SessionState.Stopped);
        }
        catch (Exception ex)
        {
            Error = ex;
            Finish(SessionState.Failed);
        }
    }

    private void Finish(SessionState state)
    {
        lock (_gate) SetState(state);
    }

    private void SetState(SessionState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(this, state);
    }

    private static TaskCompletionSource CreateSignal(bool completed)
    {
        var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (completed) tcs.SetResult();
        return tcs;
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        await Source.DisposeAsync().ConfigureAwait(false);
        _stop.Dispose();
    }
}
