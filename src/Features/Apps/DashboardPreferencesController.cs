using Aptabase.Data;
using Aptabase.Features.Authentication;
using Aptabase.Features.Stats;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;

namespace Aptabase.Features.Apps;

public sealed class DashboardPreferencesRequest
{
    [Required, StringLength(140, MinimumLength = 1)] public string Scope { get; set; } = "";
    [Required, StringLength(100000, MinimumLength = 2)] public string Widgets { get; set; } = "";
    public long? Revision { get; set; }
}

[ApiController, IsAuthenticated]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class DashboardPreferencesController : Controller
{
    private readonly IDbContext _db;

    public DashboardPreferencesController(IDbContext db) => _db = db;

    [HttpGet("/api/_dashboard/preferences")]
    public async Task<IActionResult> Get([FromQuery] string scope, CancellationToken cancellationToken)
    {
        var user = this.GetCurrentUserIdentity();
        if (!IsScopeValid(scope)) return BadRequest("scope must be an app id with an optional :debug suffix.");
        if (!await HasAccess(scope, user, cancellationToken)) return NotFound();
        var row = await _db.Connection.QuerySingleOrDefaultAsync<PreferenceRow>(new CommandDefinition(@"
            SELECT scope, widgets, revision, modified_at AS modifiedAt
            FROM dashboard_preferences WHERE user_id = @userId AND scope = @scope",
            new { userId = user.Id, scope }, cancellationToken: cancellationToken));
        return row is null ? NoContent() : Ok(row);
    }

    [HttpPut("/api/_dashboard/preferences")]
    public async Task<IActionResult> Put([FromBody] DashboardPreferencesRequest request, CancellationToken cancellationToken)
    {
        var user = this.GetCurrentUserIdentity();
        if (!IsScopeValid(request.Scope)) return BadRequest("scope must be an app id with an optional :debug suffix.");
        if (!await HasAccess(request.Scope, user, cancellationToken)) return NotFound();
        try
        {
            using var document = JsonDocument.Parse(request.Widgets);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return BadRequest("widgets must be an array.");
        }
        catch (JsonException) { return BadRequest("widgets must contain valid JSON."); }

        var row = await _db.Connection.QuerySingleOrDefaultAsync<PreferenceRow>(new CommandDefinition(@"
            SELECT scope, widgets, revision, modified_at AS modifiedAt
            FROM dashboard_preferences WHERE user_id = @userId AND scope = @scope",
            new { userId = user.Id, scope = request.Scope }, cancellationToken: cancellationToken));
        if (request.Revision is not null && row is not null && request.Revision != row.Revision)
            return Conflict(new { row.Scope, row.Widgets, row.Revision, row.ModifiedAt });

        var revision = (row?.Revision ?? 0) + 1;
        await _db.Connection.ExecuteAsync(new CommandDefinition(@"
            INSERT INTO dashboard_preferences (user_id, scope, widgets, revision, modified_at)
            VALUES (@userId, @scope, @widgets, @revision, now())
            ON CONFLICT (user_id, scope) DO UPDATE SET widgets = EXCLUDED.widgets,
                revision = EXCLUDED.revision, modified_at = EXCLUDED.modified_at",
            new { userId = user.Id, scope = request.Scope, widgets = request.Widgets, revision }, cancellationToken: cancellationToken));
        return Ok(new { Scope = request.Scope, request.Widgets, Revision = revision, ModifiedAt = DateTime.UtcNow });
    }

    private static bool IsScopeValid(string value) => value is { Length: > 0 and <= 140 } &&
        value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ':');

    private async Task<bool> HasAccess(string scope, UserIdentity user, CancellationToken cancellationToken)
        => await _db.HasReadAccessToApp(scope.Split(':', 2)[0], user, cancellationToken);

    private sealed class PreferenceRow
    {
        public string Scope { get; set; } = "";
        public string Widgets { get; set; } = "[]";
        public long Revision { get; set; }
        public DateTime ModifiedAt { get; set; }
    }
}
