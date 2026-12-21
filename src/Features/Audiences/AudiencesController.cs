using Aptabase.Data;
using Aptabase.Features.Authentication;
using Aptabase.Features.Stats;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace Aptabase.Features.Audiences;

[ApiController, IsAuthenticated]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AudiencesController : Controller
{
    private const int MaxMembers = 1000;
    private readonly IDbContext _db;
    private readonly IQueryClient _queryClient;

    public AudiencesController(IDbContext db, IQueryClient queryClient)
    {
        _db = db;
        _queryClient = queryClient;
    }

    [HttpGet("/api/_apps/{appId}/audiences")]
    public async Task<IActionResult> List(string appId, CancellationToken cancellationToken)
    {
        if (!await CanReadApp(appId)) return Forbid();
        var rows = await _db.Connection.QueryAsync<AudienceRow>(
            "SELECT id, app_id, name, description, conditions, window_days, created_at, updated_at FROM product_audiences WHERE app_id = @appId ORDER BY name",
            new { appId });
        return Ok(rows.Select(ToModel));
    }

    [HttpPost("/api/_apps/{appId}/audiences")]
    public async Task<IActionResult> Create(string appId, [FromBody] CreateAudienceRequest request, CancellationToken cancellationToken)
    {
        if (!await CanOwnApp(appId)) return Forbid();
        var validation = AudienceConditionValidator.Validate(request.Conditions);
        if (!validation.Valid) return BadRequest(validation.Error);

        var id = NanoId.New();
        await _db.Connection.ExecuteAsync(
            "INSERT INTO product_audiences (id, app_id, name, description, conditions, window_days) VALUES (@id, @appId, @name, @description, @conditions, @windowDays)",
            new { id, appId, name = request.Name.Trim(), description = request.Description.Trim(), conditions = JsonSerializer.Serialize(request.Conditions), windowDays = request.WindowDays });
        return Created($"/api/_apps/{appId}/audiences/{id}", new { Id = id });
    }

    [HttpGet("/api/_apps/{appId}/audiences/{audienceId}/members")]
    public async Task<IActionResult> Members(string appId, string audienceId, CancellationToken cancellationToken)
    {
        if (!await CanReadApp(appId)) return Forbid();
        var row = await GetAudience(appId, audienceId);
        if (row is null) return NotFound();
        var conditions = JsonSerializer.Deserialize<AudienceConditions>(row.Conditions) ?? new();
        var args = AudienceQueryArgs(appId, row.WindowDays, conditions);
        var members = (await _queryClient.NamedQueryAsync<AudienceMember>("audience_members__v1", args, cancellationToken))
            .Take(MaxMembers).ToArray();
        return Ok(new { AudienceId = audienceId, WindowDays = row.WindowDays, Count = members.Length, Truncated = members.Length == MaxMembers, Members = members });
    }

    [HttpDelete("/api/_apps/{appId}/audiences/{audienceId}")]
    public async Task<IActionResult> Delete(string appId, string audienceId)
    {
        if (!await CanOwnApp(appId)) return Forbid();
        var deleted = await _db.Connection.ExecuteAsync("DELETE FROM product_audiences WHERE id = @audienceId AND app_id = @appId", new { appId, audienceId });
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
        => _db.Connection.QueryFirstOrDefaultAsync<AudienceRow>("SELECT id, app_id, name, description, conditions, window_days, created_at, updated_at FROM product_audiences WHERE app_id = @appId AND id = @audienceId", new { appId, audienceId });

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
            all_event_count = conditions.All.Count(x => x.Type == "event"),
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

    private sealed class AudienceRow
    {
        public string Id { get; set; } = ""; public string AppId { get; set; } = ""; public string Name { get; set; } = "";
        public string Description { get; set; } = ""; public string Conditions { get; set; } = "{}"; public int WindowDays { get; set; }
        public DateTime CreatedAt { get; set; } public DateTime UpdatedAt { get; set; }
    }
}
