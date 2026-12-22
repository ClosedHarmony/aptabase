using Aptabase.Data;
using Aptabase.Features.Ingestion;
using Dapper;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.RateLimiting;
using System.ComponentModel.DataAnnotations;

namespace Aptabase.Features.FeatureFlags;

public class GetFeatureFlagBody
{
    public string? AccountId { get; set; }
    public string? InstallationId { get; set; }
    [StringLength(50)] public string? Environment { get; set; }
}

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class FeatureFlagStateController : Controller
{
    private readonly ILogger _logger;
    private readonly IIngestionCache _cache;
    private readonly IDbContext _db;
    private readonly IRejectionStats _rejections;

    public FeatureFlagStateController(
        IDbContext db,
        IIngestionCache cache,
        IRejectionStats rejections,
        ILogger<FeatureFlagStateController> logger)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _rejections = rejections ?? throw new ArgumentNullException(nameof(rejections));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    // Browsers cannot send a GET body and the CORS policy only allows POST, so the
    // identity travels in a POST body. GET stays for callers that send none.
    [HttpGet("/api/v0/feature-flags/{featureFlagKey}")]
    [HttpPost("/api/v0/feature-flags/{featureFlagKey}")]
    [EnableCors("AllowAny")]
    [EnableRateLimiting("FeatureFlags")]
    public Task<IActionResult> Single(
        string featureFlagKey,
        [FromHeader(Name = "App-Key")] string? appKey,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] GetFeatureFlagBody? body)
        => Resolve(appKey, body, featureFlagKey);

    [HttpGet("/api/v0/feature-flags")]
    [HttpPost("/api/v0/feature-flags")]
    [EnableCors("AllowAny")]
    [EnableRateLimiting("FeatureFlags")]
    public Task<IActionResult> All(
        [FromHeader(Name = "App-Key")] string? appKey,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] GetFeatureFlagBody? body)
        => Resolve(appKey, body, null);

    private async Task<IActionResult> Resolve(string? appKey, GetFeatureFlagBody? body, string? key)
    {
        appKey = appKey?.ToUpper() ?? "";

        var app = await _cache.FindByAppKey(appKey, HttpContext.RequestAborted);

        if (string.IsNullOrEmpty(app.Id))
        {
            return NotFound($"Appplication not found with given app key: {appKey}");
        }

        if (app.IsLocked)
        {
            _rejections.Record("locked", appKey, HttpContext.ResolveClientIpAddress(), Request.Headers.UserAgent);
            return BadRequest($"Owner account is locked.");
        }

        if (new[] { body?.AccountId, body?.InstallationId }.Any(id => !string.IsNullOrEmpty(id) && !EventBody.IsValidIdentity(id!)))
            return BadRequest(new { error = "identity", message = "AccountId and InstallationId must be opaque identifiers." });

        // Snapshots key a signed-in person by account, otherwise by installation, as events do.
        var userId = string.IsNullOrEmpty(body?.AccountId) ? body?.InstallationId ?? "" : body.AccountId;
        var environment = body?.Environment?.Trim() ?? "";
        if (environment.Length > 50 || environment.Any(char.IsWhiteSpace))
            return BadRequest(new { error = "environment", message = "Environment must be a short label without whitespace." });

        // An audience value overrides the default with the same key; the latest edit wins among audiences.
        var flags = await _db.Connection.QueryAsync<FeatureFlag>(@"
            SELECT key, value FROM (
                SELECT DISTINCT ON (f.key) f.key, f.value
                FROM feature_flags f
                WHERE f.app_id = @appId
                   AND (@key::text IS NULL OR f.key = @key)
                   AND (@environment = '' OR f.environment = @environment)
                  AND (f.audience_id IS NULL OR (@userId <> '' AND EXISTS (
                        SELECT 1 FROM product_audience_members m
                        JOIN product_audiences a ON a.id = m.audience_id AND a.app_id = f.app_id AND NOT a.is_debug
                        WHERE m.audience_id = f.audience_id AND m.user_id = @userId AND m.active)))
                ORDER BY f.key, (f.audience_id IS NOT NULL) DESC, f.modified_at DESC, f.id DESC
            ) flags ORDER BY key LIMIT 50",
            new { appId = app.Id, key, userId, environment });

        return Ok(flags.Select(f => new { f.Key, f.Value }));
    }
}
