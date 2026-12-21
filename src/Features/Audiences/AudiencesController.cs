using Aptabase.Data;
using Aptabase.Features.Authentication;
using Aptabase.Features.ProductAnalytics;
using Aptabase.Features.Stats;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace Aptabase.Features.Audiences;

[ApiController, IsAuthenticated]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AudiencesController : PartitionedController
{
    private const int MaxMembers = 1000;
    private readonly IDbContext _db;
    private readonly IQueryClient _queryClient;

    public AudiencesController(IDbContext db, IQueryClient queryClient)
    {
        _db = db;
        _queryClient = queryClient;
    }

    [HttpGet("audiences")]
    public async Task<IActionResult> List(string appId, CancellationToken cancellationToken)
    {
        if (!await CanReadApp(appId)) return Forbid();
        var rows = await _db.Connection.QueryAsync<AudienceRow>(
            "SELECT id, app_id, name, description, conditions, window_days, created_at, modified_at AS updated_at FROM product_audiences_by_mode WHERE app_id = @appId AND is_debug = @DebugMode ORDER BY name",
            new { appId, DebugMode });
        return Ok(rows.Select(ToModel));
    }

    [HttpPost("audiences")]
    public async Task<IActionResult> Create(string appId, [FromBody] CreateAudienceRequest request, CancellationToken cancellationToken)
    {
        if (!await CanOwnApp(appId)) return Forbid();
        var validation = AudienceConditionValidator.Validate(request.Conditions);
        if (!validation.Valid) return BadRequest(validation.Error);

        var id = NanoId.New();
        await _db.Connection.ExecuteAsync(
            "INSERT INTO product_audiences_by_mode (id, app_id, name, description, conditions, window_days, is_debug) VALUES (@id, @appId, @name, @description, @conditions, @windowDays, @DebugMode)",
            new { id, appId, DebugMode, name = request.Name.Trim(), description = request.Description.Trim(), conditions = JsonSerializer.Serialize(request.Conditions), windowDays = request.WindowDays });
        return Created($"{Request.Path}/{id}", new { Id = id });
    }

    [HttpGet("audiences/{audienceId}/members")]
    public async Task<IActionResult> Members(string appId, string audienceId, [FromQuery] bool includeExited, CancellationToken cancellationToken)
    {
        if (!await CanReadApp(appId)) return Forbid();
        var row = await GetAudience(appId, audienceId);
        if (row is null) return NotFound();
        var result = (await _db.Connection.QueryAsync<MemberRow>(new CommandDefinition(@"
            SELECT *, count(*) OVER () AS total FROM product_audience_members
            WHERE audience_id = @audienceId AND (@includeExited OR active)
            ORDER BY entered_at, user_id LIMIT @limit", new { audienceId, includeExited, limit = MaxMembers },
            cancellationToken: cancellationToken))).ToArray();
        var count = result.FirstOrDefault()?.Total ?? 0;
        return Ok(new { AudienceId = audienceId, row.WindowDays, Count = count, Truncated = count > result.Length, Members = result });
    }

    [HttpPost("audiences/{audienceId}/refresh")]
    public async Task<IActionResult> Refresh(string appId, string audienceId, CancellationToken cancellationToken)
    {
        if (!await CanOwnApp(appId)) return Forbid();
        await using var connection = _db.Connection;
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var row = await connection.QuerySingleOrDefaultAsync<AudienceRow>(new CommandDefinition(
            "SELECT conditions, window_days FROM product_audiences_by_mode WHERE app_id = @appId AND id = @audienceId AND is_debug = @DebugMode FOR UPDATE",
            new { appId, audienceId, DebugMode }, transaction, cancellationToken: cancellationToken));
        if (row is null) return NotFound();
        if (row.WindowDays is < 1 or > 365) return BadRequest("Audience window must be 1–365 days.");
        var conditions = JsonSerializer.Deserialize<AudienceConditions>(row.Conditions) ?? new();
        var live = (await _queryClient.NamedQueryAsync<AudienceMember>("audience_members__v1", AudienceQueryArgs(EventAppId(appId), row.WindowDays, conditions), cancellationToken)).ToArray();
        if (live.Length > MaxMembers)
            return Conflict(new { AudienceId = audienceId, Refreshed = 0, Truncated = true });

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
                WHERE audience_id = @audienceId AND active = true
                AND user_id <> ALL(@userIds)",
                new { audienceId, userIds = live.Select(x => x.UserId).ToArray(),
                    lastSeen = live.Select(x => DateTime.SpecifyKind(x.LastSeen, DateTimeKind.Unspecified)).ToArray(),
                    events = live.Select(x => checked((long)x.Events)).ToArray(),
                    sessions = live.Select(x => checked((long)x.Sessions)).ToArray() }, transaction, cancellationToken: cancellationToken));
        await transaction.CommitAsync(cancellationToken);
        return Ok(new { AudienceId = audienceId, Refreshed = live.Length, Truncated = false, RefreshedAt = DateTime.UtcNow });
    }

    [HttpDelete("audiences/{audienceId}")]
    public async Task<IActionResult> Delete(string appId, string audienceId)
    {
        if (!await CanOwnApp(appId)) return Forbid();
        await using var cn = _db.Connection;
        await cn.OpenAsync(HttpContext.RequestAborted);
        await using var tx = await cn.BeginTransactionAsync(HttpContext.RequestAborted);
        var deleted = await cn.ExecuteAsync(@"
            SELECT id FROM product_audiences_by_mode WHERE id = @audienceId AND app_id = @appId AND is_debug = @DebugMode FOR UPDATE;
            DELETE FROM product_audience_members WHERE audience_id IN (SELECT id FROM product_audiences_by_mode WHERE id = @audienceId AND app_id = @appId AND is_debug = @DebugMode);
            DELETE FROM product_audiences_by_mode WHERE id = @audienceId AND app_id = @appId AND is_debug = @DebugMode", new { appId, audienceId, DebugMode }, tx);
        await tx.CommitAsync(HttpContext.RequestAborted);
        return deleted == 0 ? NotFound() : NoContent();
    }

    private async Task<bool> CanReadApp(string appId)
    {
        var user = this.GetCurrentUserIdentity();
        return await _db.Connection.ExecuteScalarAsync<bool>(@"
            SELECT EXISTS (SELECT 1 FROM apps a LEFT JOIN app_shares s ON s.app_id = a.id
            WHERE a.id = @appId AND a.deleted_at IS NULL AND
            (@isAdministrator OR a.owner_id = @userId OR s.email = @email))",
            new { appId, userId = user.Id, email = user.Email, isAdministrator = user.Role is "admin" or "superadmin" });
    }

    private async Task<bool> CanOwnApp(string appId)
    {
        var user = this.GetCurrentUserIdentity();
        return await _db.Connection.ExecuteScalarAsync<bool>(@"
            SELECT EXISTS (SELECT 1 FROM apps a WHERE a.id = @appId AND a.deleted_at IS NULL AND
            (@isAdministrator OR a.owner_id = @userId))",
            new { appId, userId = user.Id, isAdministrator = user.Role is "admin" or "superadmin" });
    }

    private Task<AudienceRow?> GetAudience(string appId, string audienceId)
        => _db.Connection.QueryFirstOrDefaultAsync<AudienceRow>("SELECT window_days FROM product_audiences_by_mode WHERE app_id = @appId AND id = @audienceId AND is_debug = @DebugMode", new { appId, audienceId, DebugMode });

    private static ProductAudience ToModel(AudienceRow row) => new()
    {
        Id = row.Id, AppId = row.AppId, Name = row.Name, Description = row.Description,
        Conditions = JsonSerializer.Deserialize<AudienceConditions>(row.Conditions) ?? new(),
        WindowDays = row.WindowDays, CreatedAt = row.CreatedAt, UpdatedAt = row.UpdatedAt,
    };

    private static object AudienceQueryArgs(string appId, int windowDays, AudienceConditions conditions)
        => new
        {
            app_id = appId,
            window_days = windowDays,
            all_event_names = Names(conditions.All, "event"),
            all_event_count = Names(conditions.All, "event").Distinct().Count(),
            any_count = conditions.Any.Count,
            limit = MaxMembers + 1,
            any_event_names = Names(conditions.Any, "event"),
            none_event_names = Names(conditions.None, "event"),
            all_property_key = FirstKey(conditions.All, "user_property"),
            all_property_value = FirstValue(conditions.All, "user_property"),
            any_property_key = FirstKey(conditions.Any, "user_property"),
            any_property_value = FirstValue(conditions.Any, "user_property"),
            none_property_key = FirstKey(conditions.None, "user_property"),
            none_property_value = FirstValue(conditions.None, "user_property"),
        };

    private static string[] Names(IEnumerable<AudienceConditionLeaf> leaves, string type) => leaves.Where(x => x.Type == type).Select(x => x.Name!).ToArray();
    private static string FirstKey(IEnumerable<AudienceConditionLeaf> leaves, string type) => leaves.FirstOrDefault(x => x.Type == type)?.Key ?? "";
    private static string FirstValue(IEnumerable<AudienceConditionLeaf> leaves, string type) => leaves.FirstOrDefault(x => x.Type == type)?.Value ?? "";

    private sealed class MemberRow : AudienceMember
    {
        [System.Text.Json.Serialization.JsonIgnore] public long Total { get; set; }
    }

    private sealed class AudienceRow
    {
        public string Id { get; set; } = ""; public string AppId { get; set; } = ""; public string Name { get; set; } = "";
        public string Description { get; set; } = ""; public string Conditions { get; set; } = "{}"; public int WindowDays { get; set; }
        public DateTime CreatedAt { get; set; } public DateTime UpdatedAt { get; set; }
    }
}
