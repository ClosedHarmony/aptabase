using Aptabase.Features.Authentication;
using Aptabase.Features.GeoIP;
using Aptabase.Features.Ingestion;
using Aptabase.Features.QueryApi;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Aptabase.Features.Stats;

public record RaspBreakdownRow
{
    public string Dimension { get; set; } = "";
    public string Name { get; set; } = "";
    public ulong Sessions { get; set; }
    public ulong Critical { get; set; }
}

public record RaspHealthRow
{
    public ulong ProofAccepted { get; set; }
    public ulong ProofRejected { get; set; }
    public ulong Sessions { get; set; }
    public ulong Reporting { get; set; }
    public ulong Completed { get; set; }
    public ulong Failed { get; set; }
    public ulong Degraded { get; set; }
    public ulong Unsupported { get; set; }
}

public record PeriodicStatsRow
{
    public DateTime Period { get; set; }
    public double Users { get; set; } = 0;
    public int Sessions { get; set; } = 0;
    public int Events { get; set; } = 0;
}

/// <summary>One (threat, reason, severity) combination of `rasp_*` events.</summary>
public record RaspSummaryRow
{
    public string EventName { get; set; } = "";
    public string Reason { get; set; } = "";
    public string Severity { get; set; } = "";
    public int Events { get; set; } = 0;
    public int Sessions { get; set; } = 0;
}

/// <summary>`rasp_*` event counts per period and severity.</summary>
public record RaspTrendRow
{
    public DateTime Period { get; set; }
    public string Severity { get; set; } = "";
    public int Events { get; set; } = 0;
    public int Sessions { get; set; } = 0;
}

/// <summary>A session in which `rasp_*` events were recorded.</summary>
public record RaspSessionRow
{
    public string[] Reasons { get; set; } = Array.Empty<string>();
    public string Id { get; set; } = "";
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    public int ThreatCount { get; set; } = 0;
    public string[] Threats { get; set; } = Array.Empty<string>();
    public int Critical { get; set; } = 0;
    public int Warning { get; set; } = 0;
    public int EventsCount { get; set; } = 0;
    public string AppVersion { get; set; } = "";
    public string CountryCode { get; set; } = "";
    public string OsName { get; set; } = "";
    public string OsVersion { get; set; } = "";
    public string DeviceModel { get; set; } = "";
}

public record KeyMetrics
{
    public KeyMetricsRow Current { get; set; } = new KeyMetricsRow();
    public KeyMetricsRow? Previous { get; set; }

    public KeyMetrics()
    {
    }

    public KeyMetrics(KeyMetricsRow current)
    {
        Current = current;
    }

    public KeyMetrics(KeyMetricsRow current, KeyMetricsRow previous)
    {
        Current = current;
        Previous = previous;
    }
}

public record KeyMetricsRow
{
    public double DailyUsers { get; set; } = 0;
    public int Sessions { get; set; } = 0;
    public int Events { get; set; } = 0;
    public double DurationSeconds { get; set; } = 0;
}

public record TopNItem
{
    public string Name { get; set; } = "";
    public double Value { get; set; }
}

public record EventPropKeys
{
    public string[] StringKeys { get; set; } = Array.Empty<string>();
    public string[] NumericKeys { get; set; } = Array.Empty<string>();
}

public record EventPropsItem
{
    public string StringKey { get; set; } = "";
    public string StringValue { get; set; } = "";
    public string NumericKey { get; set; } = "";
    public int Events { get; set; }
    public decimal Median { get; set; }
    public decimal Min { get; set; }
    public decimal Max { get; set; }
    public decimal Sum { get; set; }
}

public record LiveGeoDataPoint
{
    public string CountryCode { get; set; } = "";
    public string RegionName { get; set; } = "";
    public ulong Users { get; set; }
    public double Latitude { get; set; }
    public double Longitude { get; set; }
}

public record LiveRecentSession
{
    public string Id { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public ulong Duration { get; set; }
    public ulong EventsCount { get; set; }
    public string AppVersion { get; set; } = "";
    public string CountryCode { get; set; } = "";
    public string RegionName { get; set; } = "";
    public string OsName { get; set; } = "";
    public string OsVersion { get; set; } = "";
    public string DeviceModel { get; set; } = "";
}

public record SessionTimeline
{
    public string Id { get; set; } = "";
    public DateTime StartedAt { get; set; }
    public ulong Duration { get; set; }
    public ulong EventsCount { get; set; }
    public string AppVersion { get; set; } = "";
    public string CountryCode { get; set; } = "";
    public string RegionName { get; set; } = "";
    public string OsName { get; set; } = "";
    public string OsVersion { get; set; } = "";
    public string[] EventsName { get; set; } = Array.Empty<string>();
    public DateTime[] EventsTimestamp { get; set; } = Array.Empty<DateTime>();
    public string[] EventsStringProps { get; set; } = Array.Empty<string>();
    public string[] EventsNumericProps { get; set; } = Array.Empty<string>();
}

public enum TopNValue
{
    UniqueSessions,
    TotalEvents
}

public enum GranularityEnum
{
    Hour,
    Day,
    Month
}

public record QueryArgs
{
    public string? Severity { get; set; }
    public string AppId { get; set; } = "";
    public string? SessionId { get; set; } = "";
    public DateTime? DateFrom { get; set; }
    public DateTime? DateTo { get; set; }
    public GranularityEnum? Granularity { get; set; }
    public string? CountryCode { get; set; }
    public string? OsName { get; set; }
    public string? DeviceModel { get; set; }
    public string? EventName { get; set; }
    public string? AppVersion { get; set; }

    public QueryArgs CloneToPreviousInterval()
    {
        if (!DateFrom.HasValue || !DateTo.HasValue)
        {
            return this;
        }

        var previousEnd = DateFrom.Value;
        // Go back 1 second so that when relativeTo is 00:00:00 we start with the previous day
        // Happens when looking for previous period and "period" is "month" or "last-month"
        if (previousEnd.TimeOfDay == TimeSpan.Zero)
            previousEnd = previousEnd.AddSeconds(-1);
        var previousStart =
            DateFrom.Value.Subtract(
                DateTo.Value.Subtract((DateFrom.Value))); //start - (end - start)

        return new QueryArgs
        {
            AppId = AppId,
            SessionId = SessionId,
            DateFrom = previousStart,
            DateTo = previousEnd,
            Granularity = Granularity,
            CountryCode = CountryCode,
            OsName = OsName,
            EventName = EventName,
            AppVersion = AppVersion,
        };
    }
}

public class QueryParams : IAppScopedRequest
{
    [System.ComponentModel.DataAnnotations.RegularExpression("critical|warning|info")]
    public string? Severity { get; set; }
    public string? Period { get; set; }

    public bool ResolveWindow()
    {
        if (Period is not null)
        {
            if (StartDate.HasValue || EndDate.HasValue || !QueryApiValidation.Periods.Contains(Period))
                return false;
            var now = DateTime.UtcNow;
            var preset = QueryApiValidation.ResolvePeriod(Period, now);
            StartDate = preset.From;
            EndDate = preset.To;
            Granularity ??= preset.Granularity;
            // Dashboard metrics include newly ingested events, even between cache ticks.
            if (Period is "24h" or "48h" or "today") EndDate = now;
            if (Period == "24h") StartDate = now.AddHours(-24);
            if (Period == "48h") StartDate = now.AddHours(-48);
        }
        return AnalyticsWindow.Valid(StartDate, EndDate);
    }

    public string BuildMode { get; set; } = "";
    public string AppId { get; set; } = "";
    public string? SessionId { get; set; } = "";
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public GranularityEnum? Granularity { get; set; }
    public string? CountryCode { get; set; }
    public string? OsName { get; set; }
    public string? EventName { get; set; }
    public string? AppVersion { get; set; }
    public string? DeviceModel { get; set; }

    public QueryArgs Parse()
    {
        return new QueryArgs
        {
            AppId = StoredAppId.Resolve(AppId, BuildMode),
            Severity = Severity,
            SessionId = SessionId,
            DateFrom = StartDate,
            DateTo = EndDate,
            Granularity = Granularity,
            CountryCode = CountryCode,
            OsName = OsName,
            DeviceModel = DeviceModel,
            EventName = EventName,
            AppVersion = AppVersion,
        };
    }
}

[ApiController, IsAuthenticated, HasReadAccessToApp]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[EnableRateLimiting("Stats")]
public class StatsController : Controller
{
    private readonly IQueryClient _queryClient;
    private readonly GeoIPClient _geodb;

    public StatsController(IQueryClient queryClient, GeoIPClient geodb)
    {
        _geodb = geodb ?? throw new ArgumentNullException(nameof(geodb));
        _queryClient = queryClient ?? throw new ArgumentNullException(nameof(queryClient));
    }

    [HttpGet("/api/_stats/recommended-events")]
    public IActionResult RecommendedEvents()
    {
        return Ok(RecommendedEventCatalog.All);
    }

    [HttpGet("/api/_stats/top-countries")]
    public async Task<IActionResult> TopCountries([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        return await TopN("country_code", body.Granularity ?? GranularityEnum.Hour, TopNValue.UniqueSessions, body, cancellationToken);
    }

    [HttpGet("/api/_stats/top-osversions")]
    public async Task<IActionResult> TopOSVersions([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        return await TopN("os_version", body.Granularity ?? GranularityEnum.Hour, TopNValue.UniqueSessions, body, cancellationToken);
    }

    [HttpGet("/api/_stats/top-devices")]
    public async Task<IActionResult> TopDevices([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        return await TopN("device_model", body.Granularity ?? GranularityEnum.Hour, TopNValue.UniqueSessions, body, cancellationToken);
    }

    [HttpGet("/api/_stats/top-operatingsystems")]
    public async Task<IActionResult> TopOperatingSystems([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        return await TopN("os_name", body.Granularity ?? GranularityEnum.Hour, TopNValue.UniqueSessions, body, cancellationToken);
    }

    [HttpGet("/api/_stats/top-regions")]
    public async Task<IActionResult> TopRegions([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        return await TopN("region_name", body.Granularity ?? GranularityEnum.Hour, TopNValue.UniqueSessions, body, cancellationToken);
    }

    [HttpGet("/api/_stats/top-cities")]
    public async Task<IActionResult> TopCities([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        return await TopN("city", body.Granularity ?? GranularityEnum.Hour, TopNValue.UniqueSessions, body, cancellationToken);
    }

    [HttpGet("/api/_stats/top-events")]
    public async Task<IActionResult> TopEvents([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        return await TopN("event_name", body.Granularity ?? GranularityEnum.Hour, TopNValue.TotalEvents, body, cancellationToken);
    }

    [HttpGet("/api/_stats/top-appversions")]
    public async Task<IActionResult> TopAppVersions([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        return await TopN("app_version", body.Granularity ?? GranularityEnum.Hour, TopNValue.UniqueSessions, body, cancellationToken);
    }

    [HttpGet("/api/_stats/top-appbuildnumbers")]
    public async Task<IActionResult> TopAppBuildNumbers([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        return await TopN("app_build_number", body.Granularity ?? GranularityEnum.Hour, TopNValue.UniqueSessions, body, cancellationToken);
    }

    [HttpGet("/api/_stats/metrics")]
    public async Task<IActionResult> KeyMetrics([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        if (!body.ResolveWindow()) return BadRequest(AnalyticsWindow.Invalid);
        var currentQuery = body.Parse();
        var current = GetKeyMetrics(currentQuery, cancellationToken);

        var previousQuery = currentQuery.CloneToPreviousInterval();
        if (!AnalyticsWindow.Valid(previousQuery.DateFrom, previousQuery.DateTo)) {
            return Ok(new KeyMetrics(await current));
        }
        
        var previous = await GetKeyMetrics(previousQuery, cancellationToken);
        return Ok(new KeyMetrics(await current, previous));
    }

    [HttpGet("/api/_stats/periodic")]
    public async Task<IActionResult> PeriodicStats([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        if (!body.ResolveWindow()) return BadRequest(AnalyticsWindow.Invalid);
        var query = body.Parse();
        var rows = await _queryClient.NamedQueryAsync<PeriodicStatsRow>("key_metrics_periodic__v2", new {
            date_from = query.DateFrom?.ToString("yyyy-MM-dd HH:mm:ss"),
            date_to = query.DateTo?.ToString("yyyy-MM-dd HH:mm:ss"),
            granularity = (query.Granularity ?? GranularityEnum.Hour).ToString(),
            app_id = query.AppId,
            event_name = query.EventName,
            os_name = query.OsName,
            app_version = query.AppVersion,
            country_code = query.CountryCode,
            device_model = query.DeviceModel,
        }, cancellationToken);

        return Ok(rows);
    }

    [HttpGet("/api/_stats/top-props")]
    public async Task<IActionResult> EventProps([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        if (!body.ResolveWindow()) return BadRequest(AnalyticsWindow.Invalid);
        var query = body.Parse();
        var rows = await _queryClient.NamedQueryAsync<EventPropsItem>("top_props__v2", new {
            date_from = query.DateFrom?.ToString("yyyy-MM-dd HH:mm:ss"),
            date_to = query.DateTo?.ToString("yyyy-MM-dd HH:mm:ss"),
            granularity = (body.Granularity ?? GranularityEnum.Hour).ToString(),
            app_id = query.AppId,
            event_name = query.EventName,
            os_name = query.OsName,
            app_version = query.AppVersion,
            country_code = query.CountryCode,
            device_model = query.DeviceModel,
        }, cancellationToken);

        return Ok(rows);
    }

    /// <summary>
    /// Runtime-protection (`rasp_*`) detections grouped by threat, reason and severity.
    /// The SDK emits one event per finding with flat string props, so the grouping needs no
    /// array joins. Access and rate limiting come from the controller attributes.
    /// </summary>
    [HttpGet("/api/_stats/rasp/summary")]
    public async Task<IActionResult> RaspSummary([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        if (!body.ResolveWindow()) return BadRequest(AnalyticsWindow.Invalid);
        var query = body.Parse();
        var rows = await _queryClient.NamedQueryAsync<RaspSummaryRow>("rasp_summary__v1", RaspArgs(query), cancellationToken);
        return Ok(rows);
    }

    [HttpGet("/api/_stats/rasp/breakdown")]
    public async Task<IActionResult> RaspBreakdown([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        if (!body.ResolveWindow()) return BadRequest(AnalyticsWindow.Invalid);
        var rows = await _queryClient.NamedQueryAsync<RaspBreakdownRow>("rasp_breakdown__v1", RaspArgs(body.Parse()), cancellationToken);
        return Ok(rows);
    }

    [HttpGet("/api/_stats/rasp/health")]
    public async Task<IActionResult> RaspHealth([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        if (!body.ResolveWindow()) return BadRequest(AnalyticsWindow.Invalid);
        var rows = await _queryClient.NamedQueryAsync<RaspHealthRow>("rasp_health__v1", RaspArgs(body.Parse()), cancellationToken);
        return Ok(rows);
    }

    [HttpGet("/api/_stats/rasp/trend")]
    public async Task<IActionResult> RaspTrend([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        if (!body.ResolveWindow()) return BadRequest(AnalyticsWindow.Invalid);
        var query = body.Parse();
        var rows = await _queryClient.NamedQueryAsync<RaspTrendRow>("rasp_trend__v1", RaspArgs(query, body.Granularity ?? GranularityEnum.Hour), cancellationToken);
        return Ok(rows);
    }

    [HttpGet("/api/_stats/rasp/sessions")]
    public async Task<IActionResult> RaspSessions([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        if (!body.ResolveWindow()) return BadRequest(AnalyticsWindow.Invalid);
        var query = body.Parse();
        var rows = await _queryClient.NamedQueryAsync<RaspSessionRow>("rasp_sessions__v1", RaspArgs(query), cancellationToken);
        return Ok(rows);
    }

    private static object RaspArgs(QueryArgs query, GranularityEnum? granularity = null) => new
    {
        severity = query.Severity,
        device_model = query.DeviceModel,
        date_from = query.DateFrom?.ToString("yyyy-MM-dd HH:mm:ss"),
        date_to = query.DateTo?.ToString("yyyy-MM-dd HH:mm:ss"),
        granularity = granularity?.ToString(),
        app_id = query.AppId,
        event_name = query.EventName,
        os_name = query.OsName,
        app_version = query.AppVersion,
        country_code = query.CountryCode,
    };

    [HttpGet("/api/_stats/live-geo")]
    public async Task<IActionResult> LiveGeo([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        var query = body.Parse();

        var rows = await _queryClient.NamedQueryAsync<LiveGeoDataPoint>("live_geo__v1", new {
            app_id = query.AppId,
        }, cancellationToken);

        foreach (var row in rows)
        {
            var (lat, lng) = _geodb.GetLatLng(row.CountryCode, row.RegionName);
            row.Latitude = lat;
            row.Longitude = lng;
        }

        return Ok(rows);
    }

    [HttpGet("/api/_stats/live-sessions")]
    public async Task<IActionResult> LiveSessions([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        var query = body.Parse();

        var rows = await _queryClient.NamedQueryAsync<LiveRecentSession>("live_sessions__v1", new {
            app_id = query.AppId,
        }, cancellationToken);

        return Ok(rows);
    }

    [HttpGet("/api/_stats/live-session-details")]
    public async Task<IActionResult> LiveSessionDetails([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(body.SessionId)) return BadRequest("sessionId is required.");
        var query = body.Parse();

        var row = await _queryClient.NamedQuerySingleAsync<SessionTimeline>("live_session_details__v1", new {
            app_id = query.AppId,
            session_id = query.SessionId,
        }, cancellationToken);

        return Ok(row);
    }

    [HttpGet("/api/_stats/historical-sessions")]
    public async Task<IActionResult> HistoricalSessions([FromQuery] QueryParams body, CancellationToken cancellationToken)
    {
        var hasStartDate = body.StartDate is not null;
        var hasEndDate = body.EndDate is not null;
        var hasSessionId = !string.IsNullOrWhiteSpace(body.SessionId);

        if (hasStartDate && hasEndDate)
        {
            ModelState.AddModelError(nameof(QueryParams.EndDate), "startDate and endDate cannot be combined; pass at most one pagination cursor paired with sessionId.");
            return BadRequest(new ValidationProblemDetails(ModelState) { Status = StatusCodes.Status400BadRequest });
        }

        if ((hasStartDate || hasEndDate) && !hasSessionId)
        {
            ModelState.AddModelError(nameof(QueryParams.SessionId), "sessionId is required when startDate or endDate is provided.");
            return BadRequest(new ValidationProblemDetails(ModelState) { Status = StatusCodes.Status400BadRequest });
        }

        if (!hasStartDate && !hasEndDate && hasSessionId)
        {
            ModelState.AddModelError(nameof(QueryParams.SessionId), "startDate or endDate is required when sessionId is provided.");
            return BadRequest(new ValidationProblemDetails(ModelState) { Status = StatusCodes.Status400BadRequest });
        }

        var query = body.Parse();

        var row = await _queryClient.NamedQueryAsync<LiveRecentSession>("historical_sessions__v1", new
        {
            app_id = query.AppId,
            session_id = hasSessionId ? query.SessionId : null,
            date_from = query.DateFrom?.ToString("yyyy-MM-dd HH:mm:ss"),
            date_to = query.DateTo?.ToString("yyyy-MM-dd HH:mm:ss"),
            event_name = query.EventName,
            os_name = query.OsName,
            app_version = query.AppVersion,
            country_code = query.CountryCode
        }, cancellationToken);

        return Ok(row);
    }

    private async Task<KeyMetricsRow> GetKeyMetrics(QueryArgs args, CancellationToken cancellationToken)
    {
        return await _queryClient.NamedQuerySingleAsync<KeyMetricsRow>("key_metrics__v2", new {
            date_from = args.DateFrom?.ToString("yyyy-MM-dd HH:mm:ss"),
            date_to = args.DateTo?.ToString("yyyy-MM-dd HH:mm:ss"),
            granularity = (args.Granularity ?? GranularityEnum.Hour).ToString(),
            app_id = args.AppId,
            event_name = args.EventName,
            os_name = args.OsName,
            app_version = args.AppVersion,
            country_code = args.CountryCode,
            device_model = args.DeviceModel,
        }, cancellationToken);
    }

    private async Task<IActionResult> TopN(string nameColumn, GranularityEnum granularity, TopNValue valueColumn, QueryParams body, CancellationToken cancellationToken)
    {
        if (!body.ResolveWindow()) return BadRequest(AnalyticsWindow.Invalid);
        var query = body.Parse();
        var rows = await _queryClient.NamedQueryAsync<TopNItem>("top_n__v2", new {
            name_column = nameColumn,
            granularity = granularity.ToString(),
            value_column = valueColumn.ToString(),
            date_from = query.DateFrom?.ToString("yyyy-MM-dd HH:mm:ss"),
            date_to = query.DateTo?.ToString("yyyy-MM-dd HH:mm:ss"),
            app_id = query.AppId,
            event_name = query.EventName,
            os_name = query.OsName,
            app_version = query.AppVersion,
            country_code = query.CountryCode,
            device_model = query.DeviceModel,
        }, cancellationToken);

        return Ok(rows);
    }
}
