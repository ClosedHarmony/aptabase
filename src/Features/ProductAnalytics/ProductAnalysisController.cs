using Aptabase.Data;
using Aptabase.Features.Authentication;
using Aptabase.Features.Stats;
using Dapper;
using Microsoft.AspNetCore.Mvc;
using System.Text.Json;

namespace Aptabase.Features.ProductAnalytics;

[ApiController, IsAuthenticated]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class ProductAnalysisController : PartitionedController
{
    private readonly IDbContext _db;
    private readonly IQueryClient _queries;

    public ProductAnalysisController(IDbContext db, IQueryClient queries) { _db = db; _queries = queries; }

    [HttpGet("conversions")]
    public async Task<IActionResult> ListConversions(string appId)
    {
        if (!await CanRead(appId)) return Forbid();
        var rows = await _db.Connection.QueryAsync<DefinitionRow>("SELECT id, app_id, name, event_name, created_at FROM product_conversions_by_mode WHERE app_id = @appId AND is_debug = @DebugMode ORDER BY name", new { appId, DebugMode });
        return Ok(rows);
    }

    [HttpPost("conversions")]
    public async Task<IActionResult> CreateConversion(string appId, CreateConversionRequest request)
    {
        if (!await CanOwn(appId)) return Forbid();
        if (!IsEventName(request.EventName)) return BadRequest("event_name must be a safe event name.");
        var id = NanoId.New();
        await _db.Connection.ExecuteAsync("INSERT INTO product_conversions_by_mode (id, app_id, name, event_name, is_debug) VALUES (@id, @appId, @name, @eventName, @DebugMode)", new { id, appId, DebugMode, name = request.Name.Trim(), eventName = request.EventName });
        return Created($"{Request.Path}/{id}", new { Id = id });
    }

    [HttpGet("conversions/{conversionId}/report")]
    public async Task<IActionResult> ConversionReport(string appId, string conversionId, [FromQuery] ProductAnalysisRequest request, CancellationToken ct)
    {
        if (!await CanRead(appId)) return Forbid();
        var definition = await _db.Connection.QueryFirstOrDefaultAsync<DefinitionRow>("SELECT id, app_id, name, event_name, created_at FROM product_conversions_by_mode WHERE id = @conversionId AND app_id = @appId AND is_debug = @DebugMode", new { conversionId, appId, DebugMode });
        if (definition is null) return NotFound();
        var (query, error) = ProductAnalysisQuery.Parse(request);
        if (query is null) return BadRequest(error);
        var args = await ReportArgs(appId, query, request.AudienceId, "conversion", [definition.EventName], ct);
        if (args is null) return NotFound();
        var rows = await _queries.NamedQueryAsync<AnalysisRow>("product_report__v1", args, ct);
        return Report(request, new { definition.Name, definition.EventName, query.From, query.To, query.Mode, query.GroupBy, Data = rows.Take(100).ToArray() });
    }

    [HttpGet("funnels")]
    public async Task<IActionResult> ListFunnels(string appId)
    {
        if (!await CanRead(appId)) return Forbid();
        var rows = await _db.Connection.QueryAsync<FunnelRow>("SELECT id, app_id, name, steps, created_at FROM product_funnels_by_mode WHERE app_id = @appId AND is_debug = @DebugMode ORDER BY name", new { appId, DebugMode });
        return Ok(rows.Select(ToDefinition));
    }

    [HttpPost("funnels")]
    public async Task<IActionResult> CreateFunnel(string appId, CreateFunnelRequest request)
    {
        if (!await CanOwn(appId)) return Forbid();
        if (request.Steps.Any(x => !IsEventName(x))) return BadRequest("steps must contain safe event names.");
        var id = NanoId.New();
        await _db.Connection.ExecuteAsync("INSERT INTO product_funnels_by_mode (id, app_id, name, steps, is_debug) VALUES (@id, @appId, @name, @steps, @DebugMode)", new { id, appId, DebugMode, name = request.Name.Trim(), steps = JsonSerializer.Serialize(request.Steps) });
        return Created($"{Request.Path}/{id}", new { Id = id });
    }

    [HttpGet("funnels/{funnelId}/report")]
    public async Task<IActionResult> FunnelReport(string appId, string funnelId, [FromQuery] ProductAnalysisRequest request, CancellationToken ct)
    {
        if (!await CanRead(appId)) return Forbid();
        var definition = await _db.Connection.QueryFirstOrDefaultAsync<FunnelRow>("SELECT id, app_id, name, steps, created_at FROM product_funnels_by_mode WHERE id = @funnelId AND app_id = @appId AND is_debug = @DebugMode", new { funnelId, appId, DebugMode });
        if (definition is null) return NotFound();
        var (query, error) = ProductAnalysisQuery.Parse(request);
        if (query is null) return BadRequest(error);
        var steps = JsonSerializer.Deserialize<List<string>>(definition.Steps) ?? [];
        var args = await ReportArgs(appId, query, request.AudienceId, "funnel", steps, ct);
        if (args is null) return NotFound();
        var rows = (await _queries.NamedQueryAsync<AnalysisRow>("product_report__v1", args, ct)).ToArray();
        foreach (var group in rows.GroupBy(x => x.Group))
        {
            ulong previous = 0;
            foreach (var row in group.OrderBy(x => x.Step))
            {
                row.EventName = steps[row.Step - 1];
                row.Total = row.Step == 1 ? row.Users : previous;
                row.Rate = row.Total == 0 ? 0 : (double)row.Users / row.Total;
                row.DropOffRate = row.Total == 0 ? 0 : 1 - row.Rate;
                if (query.Mode == "session") row.Sessions = row.Users;
                previous = row.Users;
            }
        }
        return Report(request, new { definition.Name, Steps = rows.Take(100).ToArray(), query.From, query.To, query.Mode, query.GroupBy });
    }

    [HttpGet("retention")]
    public async Task<IActionResult> Retention(string appId, [FromQuery] ProductAnalysisRequest request, CancellationToken ct)
    {
        if (!await CanRead(appId)) return Forbid();
        var (query, error) = ProductAnalysisQuery.Parse(request);
        if (query is null) return BadRequest(error);
        var args = await ReportArgs(appId, query, request.AudienceId, "retention", [], ct);
        if (args is null) return NotFound();
        var rows = await _queries.NamedQueryAsync<RetentionRow>("product_report__v1", args, ct);
        return Report(request, new { query.From, query.To, query.Mode, query.GroupBy, Data = rows.Take(100).ToArray() });
    }

    [HttpGet("revenue-estimate")]
    public async Task<IActionResult> Revenue(string appId, [FromQuery] ProductAnalysisRequest request, [FromQuery] string currency, CancellationToken ct)
    {
        if (!await CanRead(appId)) return Forbid();
        var (query, error) = ProductAnalysisQuery.Parse(request);
        if (query is null) return BadRequest(error);
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)) return BadRequest("Use a three-letter uppercase currency code.");
        var args = await ReportArgs(appId, query, request.AudienceId, "revenue", [], ct, currency);
        if (args is null) return NotFound();
        var rows = await _queries.NamedQueryAsync<RevenueEstimate>("product_report__v1", args, ct);
        return Report(request, new { query.From, query.To, query.Mode, query.GroupBy, Verified = false, Data = rows.Take(100).ToArray() });
    }

    [HttpGet("ltv")]
    public async Task<IActionResult> LifetimeValue(string appId, [FromQuery] ProductAnalysisRequest request, [FromQuery] string currency, CancellationToken ct)
    {
        if (!await CanRead(appId)) return Forbid();
        var (query, error) = ProductAnalysisQuery.Parse(request);
        if (query is null) return BadRequest(error);
        if (currency.Length != 3 || !currency.All(char.IsAsciiLetterUpper)) return BadRequest("Use a three-letter uppercase currency code.");
        var args = await ReportArgs(appId, query, request.AudienceId, "ltv", [], ct, currency);
        if (args is null) return NotFound();
        var rows = await _queries.NamedQueryAsync<RevenueEstimate>("product_report__v1", args, ct);
        return Report(request, new { query.From, query.To, query.Mode, query.GroupBy, Verified = true, Data = rows.Take(100).ToArray() });
    }

    [HttpGet("experiments/{experimentName}/report")]
    public async Task<IActionResult> ExperimentReport(string appId, string experimentName,
        [FromQuery] string conversionEvent, [FromQuery] ProductAnalysisRequest request, CancellationToken ct)
    {
        if (!await CanRead(appId)) return Forbid();
        if (!IsExperimentName(experimentName) || !IsEventName(conversionEvent))
            return BadRequest("experimentName and conversionEvent must be safe names.");
        var (query, error) = ProductAnalysisQuery.Parse(request);
        if (query is null) return BadRequest(error);
        if (query.GroupBy != "all") return BadRequest("Experiment reports support group_by=all only.");

        var exists = await _db.Connection.ExecuteScalarAsync<bool>(@"
            SELECT EXISTS (
                SELECT 1 FROM feature_flags
                WHERE app_id = @appId AND key = @key AND value = 'enabled' AND is_debug = @DebugMode
            )", new { appId, key = $"ab_{experimentName}", DebugMode });
        if (!exists) return NotFound();

        var args = await ReportArgs(appId, query, request.AudienceId, "experiment",
            [$"ab_{experimentName}_control", $"ab_{experimentName}_test", conversionEvent], ct);
        if (args is null) return NotFound();
        var rows = (await _queries.NamedQueryAsync<ExperimentAnalysisRow>("product_report__v1", args, ct)).ToArray();
        var control = rows.SingleOrDefault(x => x.Group == "control");
        var test = rows.SingleOrDefault(x => x.Group == "test");
        var analysis = ExperimentAnalysis.Create(control, test);
        return Report(request, new
        {
            Experiment = experimentName,
            ConversionEvent = conversionEvent,
            query.From,
            query.To,
            query.Mode,
            query.GroupBy,
            Analysis = analysis,
            Data = rows.Take(2).ToArray(),
        });
    }

    private IActionResult Report(ProductAnalysisRequest request, object result)
    {
        if (!request.Download) return Ok(result);
        return File(JsonSerializer.SerializeToUtf8Bytes(result, JsonSerializerOptions.Web), "application/json", DebugMode ? "product-report-debug.json" : "product-report.json");
    }

    private async Task<object?> ReportArgs(string appId, ProductAnalysisQuery query, string? audienceId, string report, List<string> steps, CancellationToken ct, string? currency = null)
    {
        string[] members = [];
        if (query.GroupBy == "audience")
        {
            var ids = (await _db.Connection.QueryAsync<string?>(new CommandDefinition(@"
                SELECT m.user_id FROM product_audiences_by_mode a LEFT JOIN product_audience_members m
                ON a.id = m.audience_id AND m.active WHERE a.id = @audienceId AND a.app_id = @appId AND a.is_debug = @DebugMode LIMIT 1001",
                new { appId, audienceId, DebugMode }, cancellationToken: ct))).ToArray();
            if (ids.Length is 0 or > 1000) return null;
            members = ids.OfType<string>().ToArray();
        }
        return new { app_id = EventAppId(appId), date_from = query.From, date_to = query.To, mode = query.Mode,
            group_by = query.GroupBy, members, report, currency, steps = steps.ToArray(), step_count = steps.Count,
            group_limit = 100 / Math.Max(1, steps.Count) };
    }

    private async Task<bool> CanRead(string appId) => await _db.HasReadAccessToApp(appId, this.GetCurrentUserIdentity(), HttpContext.RequestAborted);
    private async Task<bool> CanOwn(string appId) { var user = this.GetCurrentUserIdentity(); return await _db.Connection.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM apps WHERE id = @appId AND deleted_at IS NULL AND (@admin OR owner_id = @userId))", new { appId, userId = user.Id, admin = user.Role is "admin" or "superadmin" }); }
    private static bool IsEventName(string value) => value is { Length: > 0 and <= 60 } && value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ':');
    private static bool IsExperimentName(string value) => value is { Length: > 0 and <= 32 } && value.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_') && char.IsLower(value[0]);
    private static ProductDefinition ToDefinition(FunnelRow x) => new() { Id = x.Id, AppId = x.AppId, Name = x.Name, Steps = JsonSerializer.Deserialize<List<string>>(x.Steps) ?? [], CreatedAt = x.CreatedAt };
    private sealed class DefinitionRow { public string Id { get; set; } = ""; public string AppId { get; set; } = ""; public string Name { get; set; } = ""; public string EventName { get; set; } = ""; public DateTime CreatedAt { get; set; } }
    private sealed class FunnelRow { public string Id { get; set; } = ""; public string AppId { get; set; } = ""; public string Name { get; set; } = ""; public string Steps { get; set; } = "[]"; public DateTime CreatedAt { get; set; } }
}

public sealed class RevenueEstimate
{
    public string Group { get; set; } = "";
    public string Currency { get; set; } = "";
    public ulong Identities { get; set; }
    public ulong Buyers { get; set; }
    public decimal GrossMicros { get; set; }
    public decimal RefundMicros { get; set; }
    public decimal NetMicros => GrossMicros - RefundMicros;
    public decimal WindowValuePerIdentityMicros => NetMicros / Identities;
}

public sealed class ExperimentAnalysisRow
{
    public string Group { get; set; } = "";
    public ulong Identities { get; set; }
    public ulong Converted { get; set; }
    public double Rate => Identities == 0 ? 0 : (double)Converted / Identities;
}

public sealed record ExperimentAnalysis(
    bool SufficientSample,
    string? Reason,
    ulong ControlIdentities,
    ulong ControlConverted,
    ulong TestIdentities,
    ulong TestConverted,
    double ControlRate,
    double TestRate,
    double AbsoluteDifference,
    double RelativeDifference,
    double ZScore,
    double PValue,
    bool StatisticallySignificant)
{
    public static ExperimentAnalysis Create(ExperimentAnalysisRow? control, ExperimentAnalysisRow? test)
    {
        var controlCount = control?.Identities ?? 0;
        var testCount = test?.Identities ?? 0;
        var controlConverted = control?.Converted ?? 0;
        var testConverted = test?.Converted ?? 0;
        var controlRate = controlCount == 0 ? 0 : (double)controlConverted / controlCount;
        var testRate = testCount == 0 ? 0 : (double)testConverted / testCount;
        var difference = testRate - controlRate;
        var pooledCount = controlCount + testCount;
        var pooledRate = pooledCount == 0 ? 0 : (double)(controlConverted + testConverted) / pooledCount;
        var standardError = Math.Sqrt(pooledRate * (1 - pooledRate) *
            (1d / Math.Max(1UL, controlCount) + 1d / Math.Max(1UL, testCount)));
        var z = standardError == 0 ? 0 : difference / standardError;
        var p = standardError == 0 ? 1 : 2 * (1 - NormalCdf(Math.Abs(z)));
        var sufficient = controlCount >= 30 && testCount >= 30 && controlConverted + testConverted > 0;
        return new(
            sufficient,
            sufficient ? null : "Each variant needs at least 30 exposed identities and one conversion before significance is reported.",
            controlCount, controlConverted, testCount, testConverted,
            controlRate, testRate, difference,
            controlRate == 0 ? 0 : difference / controlRate,
            z, p, sufficient && p < 0.05);
    }

    private static double NormalCdf(double value) => 0.5 * (1 + Erf(value / Math.Sqrt(2)));
    private static double Erf(double value)
    {
        var sign = Math.Sign(value);
        value = Math.Abs(value);
        var t = 1 / (1 + 0.3275911 * value);
        var polynomial = 1 - (((((1.061405429 * t - 1.453152027) * t) + 1.421413741) * t - 0.284496736) * t + 0.254829592) * t * Math.Exp(-value * value);
        return sign * polynomial;
    }
}

public sealed class AnalysisRow
{
    public int Step { get; set; }
    public string EventName { get; set; } = "";
    public string Group { get; set; } = "";
    public ulong Users { get; set; }
    public ulong Sessions { get; set; }
    public ulong Total { get; set; }
    public double Rate { get; set; }
    public double DropOffRate { get; set; }
}
public sealed class RetentionRow { public string Group { get; set; } = ""; public DateTime CohortDate { get; set; } public ulong CohortUsers { get; set; } public ulong Day1 { get; set; } public ulong Day7 { get; set; } public ulong Day30 { get; set; } }
