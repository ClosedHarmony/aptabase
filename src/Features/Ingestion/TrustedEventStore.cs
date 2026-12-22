using System.Text.Json;
using Aptabase.Data;
using Dapper;

namespace Aptabase.Features.Ingestion;

public interface ITrustedEventStore
{
    Task<bool> RememberAsync(string appId, string source, EventBody body, CancellationToken cancellationToken);
    Task<IReadOnlyList<EventBody>> LoadAsync(string appId, string source, IReadOnlyCollection<string> eventIds, CancellationToken cancellationToken);
}

public sealed class TrustedEventStore(IDbContext db) : ITrustedEventStore
{
    private readonly IDbContext _db = db ?? throw new ArgumentNullException(nameof(db));

    public async Task<bool> RememberAsync(string appId, string source, EventBody body, CancellationToken cancellationToken)
    {
        var json = JsonSerializer.Serialize(body);
        using var connection = _db.Connection;
        var inserted = await connection.QuerySingleOrDefaultAsync<int?>(new CommandDefinition("""
            INSERT INTO trusted_event_replays(app_id, source, event_id, payload)
            VALUES (@appId, @source, @eventId, CAST(@payload AS jsonb))
            ON CONFLICT (app_id, source, event_id) DO NOTHING
            RETURNING 1
            """, new { appId, source, eventId = body.EventId, payload = json }, cancellationToken: cancellationToken));
        return inserted == 1;
    }

    public async Task<IReadOnlyList<EventBody>> LoadAsync(string appId, string source, IReadOnlyCollection<string> eventIds, CancellationToken cancellationToken)
    {
        if (eventIds.Count == 0) return [];
        using var connection = _db.Connection;
        var rows = await connection.QueryAsync<string>(new CommandDefinition("""
            UPDATE trusted_event_replays
            SET last_replayed_at = NOW(), replay_count = replay_count + 1
            WHERE app_id = @appId AND source = @source AND event_id = ANY(@eventIds)
            RETURNING payload::text
            """, new { appId, source, eventIds = eventIds.ToArray() }, cancellationToken: cancellationToken));
        return rows.Select(payload => JsonSerializer.Deserialize<EventBody>(payload))
            .Where(x => x is not null).Cast<EventBody>().ToList();
    }
}
