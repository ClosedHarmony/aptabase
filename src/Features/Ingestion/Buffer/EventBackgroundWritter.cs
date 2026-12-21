using System.Diagnostics.Metrics;
using Aptabase.Features.Privacy;

namespace Aptabase.Features.Ingestion.Buffer;

public class EventBackgroundWritter(IEventBuffer buffer, IUserHasher hasher, IIngestionClient client,
    ILogger<EventBackgroundWritter> logger, IEventDeduplicator deduplicator) : BackgroundService
{
    internal const int BatchSize = 1000;
    private const int MaxAttempts = 5;
    private static readonly Meter Meter = new("Aptabase.Ingestion");
    private static readonly Counter<long> Retries = Meter.CreateCounter<long>("aptabase.ingestion.retries");
    private static readonly Counter<long> Dropped = Meter.CreateCounter<long>("aptabase.ingestion.dropped");
    private static readonly Counter<long> Recovered = Meter.CreateCounter<long>("aptabase.ingestion.recovered");
    private readonly SemaphoreSlim _writer = new(1, 1);
    private TrackingEvent[]? _pending;
    private EventRow[]? _rows;
    private int _failures;

    public int Count() => buffer.Count;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await FlushEvents(stoppingToken);
                var seconds = _failures == 0 ? 10 : 1 << (_failures - 1);
                await Task.Delay(TimeSpan.FromSeconds(seconds), stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        using var drain = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        try
        {
            do
            {
                await FlushEvents(drain.Token);
                if (_failures > 0) await Task.Delay(TimeSpan.FromSeconds(1 << (_failures - 1)), drain.Token);
            } while (Count() > 0);
        }
        catch (OperationCanceledException) when (drain.IsCancellationRequested) { }
        var remaining = Count();
        if (remaining > 0)
        {
            Dropped.Add(remaining, new KeyValuePair<string, object?>("reason", "shutdown"));
            logger.LogError("Shutdown deadline reached with {Count} unconfirmed events", remaining);
        }
    }

    public async Task FlushEvents(CancellationToken ct = default)
    {
        await _writer.WaitAsync(ct);
        try
        {
            // Bound a flush to its initial backlog. Producers may append while the head is in flight.
            var remaining = buffer.Count;
            while (remaining > 0)
            {
                ct.ThrowIfCancellationRequested();
                _pending ??= buffer.Peek(Math.Min(BatchSize, remaining));
                try
                {
                    _rows ??= await Task.WhenAll(_pending.Select(ToEventRow));
                    var written = await client.BulkSendEventAsync(_rows, ct);
                    if (written != _pending.Length)
                        throw new InvalidOperationException($"Only {written} of {_pending.Length} rows acknowledged");
                    if (_failures > 0)
                    {
                        Recovered.Add(_pending.Length);
                        logger.LogInformation("Recovered {Count} events after {Failures} failures", _pending.Length, _failures);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception error)
                {
                    if (++_failures < MaxAttempts)
                    {
                        Retries.Add(1);
                        logger.LogWarning("Write attempt {Attempt} failed ({ErrorType}), retaining {Count} events, queue depth {Depth}",
                            _failures, error.GetType().Name, _pending.Length, buffer.Count);
                        return;
                    }
                    foreach (var e in _pending) deduplicator.Release(e.ReservationPartition, e.EventId);
                    Dropped.Add(_pending.Length, new KeyValuePair<string, object?>("reason", "exhausted"));
                    logger.LogError("Dropping {Count} unconfirmed events after {Attempts} attempts ({ErrorType})",
                        _pending.Length, _failures, error.GetType().Name);
                }
                remaining -= _pending.Length;
                buffer.Complete(_pending.Length);
                _pending = null;
                _rows = null;
                _failures = 0;
            }
        }
        finally { _writer.Release(); }
    }

    private async Task<EventRow> ToEventRow(TrackingEvent e)
    {
        var userId = await hasher.CalculateHash(e.Timestamp, e.AppId, e.SessionId, e.ClientIpAddress, e.UserAgent);
        return new EventRow(ref e, userId);
    }
}
