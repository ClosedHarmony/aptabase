using Aptabase.Data;
using Aptabase.Features.Authentication;
using Aptabase.Features.Stats;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace Aptabase.Features.ProductAnalytics;

[ApiController, IsAuthenticated]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProductAnalysisController : Controller
{
    private readonly IDbContext _db;
    private readonly IQueryClient _queries;

    public ProductAnalysisController(IDbContext db, IQueryClient queries) { _db = db; _queries = queries; }

    [HttpGet("/api/_apps/{appId}/conversions")]
    public async Task<IActionResult> ListConversions(string appId)
    {
        if (!await CanRead(appId)) return Forbid();
        var rows = await _db.Connection.QueryAsync<DefinitionRow>("SELECT id, app_id, name, event_name, created_at FROM product_conversions WHERE app_id = @appId ORDER BY name", new { appId });
        return Ok(rows);
    }

    [HttpPost("/api/_apps/{appId}/conversions")]
    public async Task<IActionResult> CreateConversion(string appId, CreateConversionRequest request)
    {
        if (!await CanOwn(appId)) return Forbid();
        if (!IsEventName(request.EventName)) return BadRequest("event_name must be a safe event name.");
        var id = NanoId.New();
        await _db.Connection.ExecuteAsync("INSERT INTO product_conversions (id, app_id, name, event_name) VALUES (@id, @appId, @name, @eventName)", new { id, appId, name = request.Name.Trim(), eventName = request.EventName });
        return Created($"/api/_apps/{appId}/conversions/{id}", new { Id = id });
    }

    [HttpGet("/api/_apps/{appId}/conversions/{conversionId}/report")]
    public async Task<IActionResult> ConversionReport(string appId, string conversionId, ProductAnalysisRequest request, CancellationToken ct)
    {
        if (!await CanRead(appId)) return Forbid();
        var definition = await _db.Connection.QueryFirstOrDefaultAsync<DefinitionRow>("SELECT id, app_id, name, event_name, created_at FROM product_conversions WHERE id = @conversionId AND app_id = @appId", new { conversionId, appId });
        if (definition is null) return NotFound();
        var (query, error) = ProductAnalysisQuery.Parse(request);
        if (query is null) return BadRequest(error);
        var rows = await _queries.NamedQueryAsync<AnalysisRow>("conversion_report__v1", new { app_id = appId, event_name = definition.EventName, date_from = query.From, date_to = query.To, mode_column = query.Mode == "session" ? "session_id" : "UserId", group_column = query.GroupColumn }, ct);
        return Ok(new { definition.Name, definition.EventName, query.From, query.To, query.Mode, query.GroupBy, Data = rows.Take(100).ToArray() });
    }

    [HttpGet("/api/_apps/{appId}/funnels")]
    public async Task<IActionResult> ListFunnels(string appId)
    {
        if (!await CanRead(appId)) return Forbid();
        var rows = await _db.Connection.QueryAsync<FunnelRow>("SELECT id, app_id, name, steps, created_at FROM product_funnels WHERE app_id = @appId ORDER BY name", new { appId });
        return Ok(rows.Select(ToDefinition));
    }

    [HttpPost("/api/_apps/{appId}/funnels")]
    public async Task<IActionResult> CreateFunnel(string appId, CreateFunnelRequest request)
    {
        if (!await CanOwn(appId)) return Forbid();
        if (request.Steps.Any(x => !IsEventName(x))) return BadRequest("steps must contain safe event names.");
        var id = NanoId.New();
        await _db.Connection.ExecuteAsync("INSERT INTO product_funnels (id, app_id, name, steps) VALUES (@id, @appId, @name, @steps)", new { id, appId, name = request.Name.Trim(), steps = JsonSerializer.Serialize(request.Steps) });
        return Created($"/api/_apps/{appId}/funnels/{id}", new { Id = id });
    }

    [HttpGet("/api/_apps/{appId}/funnels/{funnelId}/report")]
    public async Task<IActionResult> FunnelReport(string appId, string funnelId, ProductAnalysisRequest request, CancellationToken ct)
    {
        if (!await CanRead(appId)) return Forbid();
        var definition = await _db.Connection.QueryFirstOrDefaultAsync<FunnelRow>("SELECT id, app_id, name, steps, created_at FROM product_funnels WHERE id = @funnelId AND app_id = @appId", new { funnelId, appId });
        if (definition is null) return NotFound();
        var (query, error) = ProductAnalysisQuery.Parse(request);
        if (query is null) return BadRequest(error);
        var steps = JsonSerializer.Deserialize<List<string>>(definition.Steps) ?? [];
        var rows = new List<AnalysisRow>();
        foreach (var (eventName, index) in steps.Select((x, i) => (x, i)))
        {
            var result = await _queries.NamedQueryAsync<AnalysisRow>("funnel_step__v1", new { app_id = appId, event_name = eventName, date_from = query.From, date_to = query.To, mode_column = query.Mode == "session" ? "session_id" : "UserId", group_column = query.GroupColumn, step_index = index + 1 }, ct);
            rows.AddRange(result);
        }
        var firstByGroup = rows.Where(x => x.Step == 1).ToDictionary(x => x.Group, x => x.Users);
        foreach (var row in rows)
            row.Rate = row.Users / (double)Math.Max(firstByGroup.TryGetValue(row.Group, out var first) ? first : 1, 1);
        return Ok(new { definition.Name, Steps = rows.Take(100).ToArray(), query.From, query.To, query.Mode, query.GroupBy });
    }

    [HttpGet("/api/_apps/{appId}/retention")]
    public async Task<IActionResult> Retention(string appId, ProductAnalysisRequest request, CancellationToken ct)
    {
        if (!await CanRead(appId)) return Forbid();
        var (query, error) = ProductAnalysisQuery.Parse(request);
        if (query is null) return BadRequest(error);
        var rows = await _queries.NamedQueryAsync<RetentionRow>("retention_report__v1", new { app_id = appId, date_from = query.From, date_to = query.To, group_column = query.GroupColumn }, ct);
        return Ok(new { query.From, query.To, query.GroupBy, Data = rows.Take(100).ToArray() });
    }

    private async Task<bool> CanRead(string appId) => await _db.HasReadAccessToApp(appId, this.GetCurrentUserIdentity(), HttpContext.RequestAborted);
    private async Task<bool> CanOwn(string appId) { var user = this.GetCurrentUserIdentity(); return await _db.Connection.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM apps WHERE id = @appId AND deleted_at IS NULL AND (@admin OR owner_id = @userId))", new { appId, userId = user.Id, admin = user.Role is "admin" or "superadmin" }); }
    private static bool IsEventName(string value) => value.Length is > 0 and <= 60 && value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ':');
    private static ProductDefinition ToDefinition(FunnelRow x) => new() { Id = x.Id, AppId = x.AppId, Name = x.Name, Steps = JsonSerializer.Deserialize<List<string>>(x.Steps) ?? [], CreatedAt = x.CreatedAt };
    private sealed class DefinitionRow { public string Id { get; set; } = ""; public string AppId { get; set; } = ""; public string Name { get; set; } = ""; public string EventName { get; set; } = ""; public DateTime CreatedAt { get; set; } }
    private sealed class FunnelRow { public string Id { get; set; } = ""; public string AppId { get; set; } = ""; public string Name { get; set; } = ""; public string Steps { get; set; } = "[]"; public DateTime CreatedAt { get; set; } }
}

public sealed class AnalysisRow { public int Step { get; set; } public string Group { get; set; } = ""; public ulong Users { get; set; } public ulong Sessions { get; set; } public double Rate { get; set; } }
public sealed class RetentionRow { public string Group { get; set; } = ""; public DateTime CohortDate { get; set; } public ulong CohortUsers { get; set; } public ulong Day1 { get; set; } public ulong Day7 { get; set; } public ulong Day30 { get; set; } }
