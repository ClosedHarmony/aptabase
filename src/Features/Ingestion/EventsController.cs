using Aptabase.Features.GeoIP;
using Aptabase.Features.Ingestion.Buffer;
using Aptabase.Features.OAuth;
using Aptabase.Features.QueryApi;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Aptabase.Features.Ingestion;

[ApiController]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public class EventsController : Controller
{
    private readonly ILogger _logger;
    private readonly IEventBuffer _buffer;
    private readonly GeoIPClient _geoIP;
    private readonly IEventDeduplicator _deduplicator;
    private readonly IngestionQuota _quota;
    private readonly ITrustedEventStore _trustedEventStore;

    public EventsController(IEventBuffer buffer,
                            IngestionQuota quota,
                            GeoIPClient geoIP,
                            IEventDeduplicator deduplicator,
                            ITrustedEventStore trustedEventStore,
                            ILogger<EventsController> logger)
    {
        _buffer = buffer ?? throw new ArgumentNullException(nameof(buffer));
        _quota = quota;
        _geoIP = geoIP ?? throw new ArgumentNullException(nameof(geoIP));
        _deduplicator = deduplicator ?? throw new ArgumentNullException(nameof(deduplicator));
        _trustedEventStore = trustedEventStore ?? throw new ArgumentNullException(nameof(trustedEventStore));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    [HttpPost("/api/v0/event")]
    [EnableCors("AllowAny")]
    [EnableRateLimiting("EventIngestion")]
    [RequestSizeLimit(1024 * 1024)]
    [ResolveAppKey]
    public IActionResult Single(
        [FromHeader(Name = "App-Key")] string? appKey,
        [FromHeader(Name = "User-Agent")] string? userAgent,
        [FromBody] EventBody body
    )
    {
        appKey = appKey?.ToUpper() ?? "";

        var (valid, validationMessage) = body.IsValid(_logger);
        if (!valid)
        {
            _logger.LogWarning($"Dropping event from {appKey} because: {validationMessage}.");
            return BadRequest(validationMessage);
        }

        var app = ResolveAppKeyAttribute.GetApp(HttpContext);
        if (Reserved(body.EventName)) return BadRequest("Reserved event name.");

        // We never expect the Web SDK to send the OS name, so it's safe to assume that if it's missing the event is coming from a browser
        var isWeb = string.IsNullOrEmpty(body.SystemProps.OSName);

        // For web events, we need to parse the user agent to get the OS name and version
        if (isWeb && !string.IsNullOrEmpty(userAgent))
        {
            var (osName, osVersion) = UserAgentParser.ParseOperatingSystem(userAgent);
            body.SystemProps.OSName = osName;
            body.SystemProps.OSVersion = osVersion;

            var (engineName, engineVersion) = UserAgentParser.ParseBrowser(userAgent);
            body.SystemProps.EngineName = engineName;
            body.SystemProps.EngineVersion = engineVersion;
        }

        // We can't rely on User-Agent header sent by the SDK for non-web events, so we fabricate one
        // This can be removed when this issue is implemented: https://github.com/aptabase/aptabase/issues/23
        if (!isWeb)
            userAgent = $"{body.SystemProps.OSName}/{body.SystemProps.OSVersion} {body.SystemProps.EngineName}/{body.SystemProps.EngineVersion} {body.SystemProps.Locale}";

        var clientIp = HttpContext.ResolveClientIpAddress();
        var location = _geoIP.GetClientLocation(HttpContext);
        var trackingEvent = NewTrackingEvent(app.Id, location.CountryCode, location.RegionName, location.City, clientIp, userAgent ?? "", body);
        return Admit(app.Id, clientIp, [trackingEvent]);
    }

    [HttpOptions("/api/v0/event")]
    [EnableCors("AllowAny")]
    public IActionResult OptionsSingle()
    {
        return Ok();
    }

    [HttpPost("/api/v0/events")]
    [EnableCors("AllowAny")]
    [EnableRateLimiting("EventIngestion")]
    [RequestSizeLimit(1024 * 1024)]
    [ResolveAppKey]
    public IActionResult Multiple(
        [FromHeader(Name = "App-Key")] string? appKey,
        [FromHeader(Name = "User-Agent")] string? userAgent,
        [FromBody] EventBody[] events
    )
    {
        appKey = appKey?.ToUpper() ?? "";

        if (events.Length > 25)
            return BadRequest($"Too many events ({events.Length}) in a single request. Maximum is 25.");

        var validEvents = events.Where(e => { 
            var (valid, validationMessage) = e.IsValid(_logger);
            if (!valid)
                _logger.LogWarning("Dropping event from {AppKey}. {ValidationMessage}", appKey, validationMessage);
            return valid;
        }).ToArray();

        if (!validEvents.Any())
            return Ok(new { });

        var app = ResolveAppKeyAttribute.GetApp(HttpContext);
        if (validEvents.Any(e => Reserved(e.EventName))) return BadRequest("Reserved event name.");

        var clientIp = HttpContext.ResolveClientIpAddress();
        var location = _geoIP.GetClientLocation(HttpContext);
        var trackingEvents = validEvents.Select(e => NewTrackingEvent(app.Id, location.CountryCode, location.RegionName, location.City, clientIp, userAgent ?? "", e)).ToArray();

        return Admit(app.Id, clientIp, trackingEvents);
    }

    private static bool Reserved(string name) => name.TrimStart().StartsWith("luotopia_", StringComparison.OrdinalIgnoreCase);

    [HttpPost("/api/v1/apps/{appId}/events")]
    [RequestSizeLimit(1024 * 1024)]
    public async Task<IActionResult> ServiceEvents(string appId, [FromBody] EventBody[] events,
        [FromServices] IQueryApiAccess access, [FromServices] IConfiguration config, CancellationToken ct)
    {
        var grant = HttpContext.GetApiPrincipal().Grant;
        if (!grant.IsService || !grant.HasScope(OAuthScopes.EventsWrite) || grant.AppIds is not [var target] || target != appId ||
            (await access.GetReadableApp(grant.SubjectId, appId, ct))?.HasOwnership != true)
            return StatusCode(403);
        var backend = grant.Id == config["LUOTOPIA_INGESTION_CLIENT_ID"];
        if (events.Length is < 1 or > 25) return BadRequest();
        if (events.Any(e => e is null || string.IsNullOrWhiteSpace(e.EventId) || !e.IsValid(_logger).Item1 || e.SystemProps.IsDebug))
            return BadRequest();
        if (!backend && events.Any(e => Reserved(e.EventName))) return StatusCode(403);
        var ip = HttpContext.ResolveClientIpAddress();
        var source = backend ? "luotopia_backend" : "server";
        var remembered = new List<EventBody>(events.Length);
        foreach (var eventBody in events)
            if (await _trustedEventStore.RememberAsync(appId, source, eventBody, ct)) remembered.Add(eventBody);
        var rows = remembered.Select(e => NewTrackingEvent(appId, "", "", "", ip, "service", e) with { Source = source }).ToArray();
        return Admit(appId, ip, rows);
    }

    [HttpPost("/api/v1/apps/{appId}/events/replay")]
    [RequestSizeLimit(64 * 1024)]
    public async Task<IActionResult> ReplayEvents(string appId, [FromBody] string[] eventIds,
        [FromServices] IQueryApiAccess access, CancellationToken ct)
    {
        var grant = HttpContext.GetApiPrincipal().Grant;
        if (!grant.IsService || !grant.HasScope(OAuthScopes.EventsWrite) || grant.AppIds is not [var target] || target != appId ||
            (await access.GetReadableApp(grant.SubjectId, appId, ct))?.HasOwnership != true)
            return StatusCode(403);
        if (eventIds.Length is < 1 or > 25 || eventIds.Any(string.IsNullOrWhiteSpace)) return BadRequest();
        var source = grant.Id == HttpContext.RequestServices.GetRequiredService<IConfiguration>()["LUOTOPIA_INGESTION_CLIENT_ID"]
            ? "luotopia_backend" : "server";
        var stored = await _trustedEventStore.LoadAsync(appId, source, eventIds, ct);
        var ip = HttpContext.ResolveClientIpAddress();
        var rows = stored.Select(e => NewTrackingEvent(appId, "", "", "", ip, "service", e) with { Source = source }).ToArray();
        return Admit(appId, ip, rows);
    }

    private IActionResult Admit(string appId, string ip, TrackingEvent[] rows)
    {
        var acceptedRows = rows.Where(e => _deduplicator.TryReserve(e.ReservationPartition, e.EventId)).ToArray();
        if (!_quota.Admit(appId, ip, acceptedRows))
        {
            foreach (var row in acceptedRows) _deduplicator.Release(row.ReservationPartition, row.EventId);
            Response.Headers.RetryAfter = "60";
            return StatusCode(429);
        }
        var accepted = _buffer.AddRange(ref acceptedRows);
        if (accepted != acceptedRows.Length)
        {
            foreach (var rejected in acceptedRows.Skip(accepted))
                _deduplicator.Release(rejected.ReservationPartition, rejected.EventId);
            return StatusCode(StatusCodes.Status503ServiceUnavailable, "Event buffer is full.");
        }

        return Ok(new { });
    }


    [HttpOptions("/api/v0/events")]
    [EnableCors("AllowAny")]
    public IActionResult OptionsMultiple()
    {
        return Ok();
    }

    private static TrackingEvent NewTrackingEvent(string appId, string countryCode, string regionName, string city, string clientIp, string userAgent, EventBody body)
    {
        var (stringProps, numericProps) = body.SplitProps();
        return new TrackingEvent
        {
            ClientIpAddress = clientIp,
            UserAgent = userAgent,

            AppId = appId,
            EventId = string.IsNullOrWhiteSpace(body.EventId) ? Guid.NewGuid().ToString("N") : body.EventId,
            EventVersion = (ushort)body.EventVersion,
            ReceivedAt = DateTime.UtcNow,
            Source = body.Source is "automatic" or "manual" ? body.Source : "legacy",
            ConsentState = string.IsNullOrEmpty(body.ConsentState) ? "unknown" : body.ConsentState,
            InstallationId = body.InstallationId ?? body.SystemProps.InstallationId ?? "",
            AccountId = body.AccountId ?? "",
            EventName = body.EventName,
            Timestamp = body.Timestamp.ToUniversalTime(),
            SessionId = body.SessionId?.ToString() ?? "",
            OSName = body.SystemProps.OSName ?? "",
            Platform = body.SystemProps.Platform ?? body.SystemProps.OSName ?? "",
            OSVersion = body.SystemProps.OSVersion ?? "",
            DeviceModel = body.SystemProps.DeviceModel ?? "",
            Locale = body.SystemProps.Locale ?? "",
            AppVersion = body.SystemProps.AppVersion ?? "",
            EngineName = body.SystemProps.EngineName ?? "",
            EngineVersion = body.SystemProps.EngineVersion ?? "",
            AppBuildNumber = body.SystemProps.AppBuildNumber ?? "",
            SdkVersion = body.SystemProps.SdkVersion ?? "",
            CountryCode = countryCode,
            RegionName = regionName,
            City = city,
            StringProps = stringProps.ToJsonString(),
            NumericProps = numericProps.ToJsonString(),
            UserProperties = body.UserProperties?.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                ? body.UserProperties.RootElement.GetRawText() : "{}",
            IsDebug = body.SystemProps.IsDebug,
        };
    }
}
