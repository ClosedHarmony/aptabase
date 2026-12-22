using Aptabase.Data;
using Aptabase.Features.Apps;
using Aptabase.Features.Authentication;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using System.ComponentModel.DataAnnotations;

namespace Aptabase.Features.FeatureFlags;

public class CreateFeatureFlagRequestBody : UpdateFeatureFlagRequestBody
{
    public string AppId { get; set; } = "";
}

public class UpdateFeatureFlagRequestBody
{
    [Required]
    [StringLength(255, MinimumLength = 2)]
    public string Key { get; set; } = "";

    [Required]
    [StringLength(4000, MinimumLength = 1)]
    public string Value { get; set; } = "";

    [Required]
    [StringLength(50, MinimumLength = 2)]
    public string Environment { get; set; } = "";

    // Empty applies to every caller. A set value applies only to active members of that audience.
    [StringLength(128)]
    public string? AudienceId { get; set; }
}

[ApiController, IsAuthenticated]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class FeatureFlagsController : Controller
{
    private readonly IDbContext _db;
    private readonly IAppQueries _appQueries;

    public FeatureFlagsController(IDbContext db, IAppQueries appQueries)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _appQueries = appQueries ?? throw new ArgumentNullException(nameof(appQueries));
    }

    [HttpGet("/api/_flags/{appId}")]
    public async Task<IActionResult> List(string appId, [FromQuery] string? environment)
    {
        var user = this.GetCurrentUserIdentity();

        var app = await _appQueries.GetOwnedAppAsync(appId, user.Id);

        if (app == null)
        {
            return NotFound();
        }
        if (environment is { Length: > 50 } || environment?.Any(char.IsWhiteSpace) == true)
            return BadRequest("environment must be a short label without whitespace.");

        var flags = await _db.Connection.QueryAsync<FeatureFlag>(@"
            SELECT f.id, f.app_id, f.key, f.value, f.environment, f.conditions, f.audience_id
             FROM feature_flags f
             WHERE f.app_id = @appId
               AND (@environment IS NULL OR @environment = '' OR f.environment = @environment)
             LIMIT 50",
            new
            {
                appId,
                environment = environment?.Trim(),
            });

        return Ok(flags);
    }

    [HttpPost("/api/_flags")]
    public async Task<IActionResult> Create([FromBody] CreateFeatureFlagRequestBody body)
    {
        var user = this.GetCurrentUserIdentity();

        var app = await _appQueries.GetOwnedAppAsync(body.AppId, user.Id);

        if (app == null)
        {
            return NotFound();
        }

        var audienceId = Target(body.AudienceId);
        if (!await AudienceInApp(body.AppId, audienceId)) return UnknownAudience();

        var flag = new FeatureFlag
        {
            Id = NanoId.New(),
            AppId = body.AppId,
            Key = body.Key,
            Value = body.Value,
            Environment = body.Environment,
            AudienceId = audienceId,
        };

        await _db.Connection.ExecuteAsync(@"
            INSERT INTO feature_flags (id, app_id, key, value, environment, conditions, audience_id, created_at, modified_at)
            VALUES (@id, @appId, @key, @value, @environment, '{}', @audienceId, now(), now())",
            new
            {
                id = flag.Id,
                appId = flag.AppId,
                key = flag.Key,
                value = flag.Value,
                environment = flag.Environment,
                audienceId = flag.AudienceId,
            });

        return Ok(flag);
    }

    [HttpPut("/api/_flags/{flagId}")]
    public async Task<IActionResult> Update(string flagId, [FromBody] UpdateFeatureFlagRequestBody body)
    {
        var user = this.GetCurrentUserIdentity();

        var flag = await GetOwnedFeatureFlagAsync(flagId, user.Id);

        if (flag == null)
        {
            return NotFound();
        }

        var audienceId = Target(body.AudienceId);
        if (!await AudienceInApp(flag.AppId!, audienceId)) return UnknownAudience();

        flag.Key = body.Key;
        flag.Value = body.Value;
        flag.Environment = body.Environment;
        flag.AudienceId = audienceId;

        await _db.Connection.ExecuteAsync(
            "UPDATE feature_flags SET key = @Key, value = @Value, environment = @Environment, audience_id = @AudienceId, modified_at = now() WHERE id = @Id",
            flag);

        return Ok(flag);
    }

    [HttpDelete("/api/_flags/{flagId}")]
    public async Task<IActionResult> Delete(string flagId)
    {
        var user = this.GetCurrentUserIdentity();

        var flag = await GetOwnedFeatureFlagAsync(flagId, user.Id);

        if (flag == null)
        {
            return NotFound();
        }

        await _db.Connection.ExecuteAsync(
            "DELETE FROM feature_flags WHERE id = @flagId",
            new
            {
                flagId,
            });

        return NoContent();
    }

    private static string? Target(string? audienceId)
        => string.IsNullOrWhiteSpace(audienceId) ? null : audienceId.Trim();

    private async Task<bool> AudienceInApp(string appId, string? audienceId)
        => audienceId == null || await _db.Connection.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM product_audiences WHERE id = @audienceId AND app_id = @appId AND NOT is_debug)",
            new { audienceId, appId });

    private BadRequestObjectResult UnknownAudience()
        => BadRequest(new { error = "audienceId", message = "The audience must belong to this app." });

    private Task<FeatureFlag?> GetOwnedFeatureFlagAsync(string flagId, string userId)
    {
        return _db.Connection.QueryFirstOrDefaultAsync<FeatureFlag>(@"
            SELECT f.id, f.app_id, f.key, f.value, f.environment, f.conditions, f.audience_id
            FROM feature_flags f
            JOIN apps a
            ON f.app_id = a.id
            INNER JOIN users u
            ON u.id = a.owner_id
            WHERE f.id = @flagId
            AND a.owner_id = @userId
            AND a.deleted_at IS NULL",
            new
            {
                flagId,
                userId,
            });
    }
}
