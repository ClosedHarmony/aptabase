using Aptabase.Data;
using Aptabase.Features.ProductAnalytics;
using Aptabase.Features.Stats;
using Dapper;
using System.Text.Json;

namespace Aptabase.Features.Audiences;

/// Refreshes audience snapshots without requiring a dashboard request. The
/// snapshot is deliberately bounded so one large audience cannot monopolize a
/// scheduled run or replace a usable previous snapshot with partial data.
public sealed class AudienceRefreshCronJob : BackgroundService
{
    private const int MaxMembers = 1000;
    private readonly IDbContext _db;
    private readonly IQueryClient _queryClient;
    private readonly ILogger<AudienceRefreshCronJob> _logger;

    public AudienceRefreshCronJob(IDbContext db, IQueryClient queryClient, ILogger<AudienceRefreshCronJob> logger)
    {
        _db = db;
        _queryClient = queryClient;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                var refreshed = await RefreshAll(stoppingToken);
                _logger.LogInformation("Automatically refreshed {Count} audience snapshots.", refreshed);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Automatic audience refresh failed.");
            }
        }
    }

    private async Task<int> RefreshAll(CancellationToken cancellationToken)
    {
        var rows = await _db.Connection.QueryAsync<AudienceWork>(new CommandDefinition(@"
            SELECT id, app_id, conditions, window_days, is_debug
            FROM product_audiences_by_mode
            ORDER BY modified_at, id", cancellationToken: cancellationToken));
        var count = 0;
        foreach (var row in rows)
            if (await Refresh(row, cancellationToken)) count++;
        return count;
    }

    private async Task<bool> Refresh(AudienceWork row, CancellationToken cancellationToken)
    {
        if (row.WindowDays is < 1 or > 365) return false;
        var conditions = JsonSerializer.Deserialize<AudienceConditions>(row.Conditions) ?? new();
        var live = (await _queryClient.NamedQueryAsync<AudienceMember>("audience_members__v1", QueryArgs(
            StoredAppId.Resolve(row.AppId, row.IsDebug ? "debug" : "release"), row.WindowDays, conditions), cancellationToken)).ToArray();
        if (live.Length > MaxMembers)
        {
            _logger.LogWarning("Skipped automatic refresh for audience {AudienceId} because it has more than {MaxMembers} members.", row.Id, MaxMembers);
            return false;
        }

        await using var connection = _db.Connection;
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await connection.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO product_audience_members (audience_id, user_id, entered_at, last_seen, exited_at, active, events, sessions)
            SELECT @audienceId, uid, statement_timestamp() AT TIME ZONE 'UTC', seen, NULL, true, ev, sess
            FROM unnest(@userIds, @lastSeen, @events, @sessions) AS m(uid, seen, ev, sess)
            ON CONFLICT (audience_id, user_id) DO UPDATE SET
                entered_at = CASE WHEN product_audience_members.active THEN product_audience_members.entered_at ELSE EXCLUDED.entered_at END,
                last_seen = EXCLUDED.last_seen, exited_at = NULL, active = true,
                events = EXCLUDED.events, sessions = EXCLUDED.sessions, updated_at = statement_timestamp() AT TIME ZONE 'UTC';
            UPDATE product_audience_members
            SET active = false, exited_at = statement_timestamp() AT TIME ZONE 'UTC', updated_at = statement_timestamp() AT TIME ZONE 'UTC'
            WHERE audience_id = @audienceId AND active = true AND user_id <> ALL(@userIds)",
            new
            {
                audienceId = row.Id,
                userIds = live.Select(x => x.UserId).ToArray(),
                lastSeen = live.Select(x => DateTime.SpecifyKind(x.LastSeen, DateTimeKind.Unspecified)).ToArray(),
                events = live.Select(x => checked((long)x.Events)).ToArray(),
                sessions = live.Select(x => checked((long)x.Sessions)).ToArray(),
            }, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    private static object QueryArgs(string appId, int windowDays, AudienceConditions conditions) => new
    {
        app_id = appId,
        window_days = windowDays,
        all_event_names = Names(conditions.All, "event"),
        all_event_count = Names(conditions.All, "event").Distinct().Count(),
        any_count = conditions.Any.Count,
        limit = MaxMembers + 1,
        any_event_names = Names(conditions.Any, "event"),
        none_event_names = Names(conditions.None, "event"),
        all_property_key = First(conditions.All, "user_property").Key,
        all_property_value = First(conditions.All, "user_property").Value,
        any_property_key = First(conditions.Any, "user_property").Key,
        any_property_value = First(conditions.Any, "user_property").Value,
        none_property_key = First(conditions.None, "user_property").Key,
        none_property_value = First(conditions.None, "user_property").Value,
    };

    private static string[] Names(IEnumerable<AudienceConditionLeaf> leaves, string type) => leaves.Where(x => x.Type == type).Select(x => x.Name!).ToArray();
    private static AudienceConditionLeaf First(IEnumerable<AudienceConditionLeaf> leaves, string type) => leaves.FirstOrDefault(x => x.Type == type) ?? new();

    private sealed class AudienceWork
    {
        public string Id { get; set; } = "";
        public string AppId { get; set; } = "";
        public string Conditions { get; set; } = "{}";
        public int WindowDays { get; set; }
        public bool IsDebug { get; set; }
    }
}
