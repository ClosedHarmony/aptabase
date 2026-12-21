using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Aptabase.Features.Ingestion;

public class SystemProperties
{
    public bool IsDebug { get; set; }

    [StringLength(30)]
    public string? OSName { get; set; }

    [StringLength(30)]
    public string? Platform { get; set; }

    [StringLength(100)]
    public string? OSVersion { get; set; }

    [StringLength(10)]
    public string? Locale { get; set; }

    [StringLength(50)]
    public string? AppVersion { get; set; }

    [StringLength(20)]
    public string? AppBuildNumber { get; set; }

    [StringLength(30)]
    public string? EngineName { get; set; }

    [StringLength(30)]
    public string? EngineVersion { get; set; }

    [Required, StringLength(40)]
    public string SdkVersion { get; set; } = "";

    [StringLength(100)]
    public string? DeviceModel { get; set; }

    [StringLength(128)]
    public string? InstallationId { get; set; }
}

public class EventBody
{
    [StringLength(128)]
    public string? EventId { get; set; }

    [Range(0, ushort.MaxValue)]
    public int EventVersion { get; set; }

    [StringLength(32)]
    public string? Source { get; set; }

    [StringLength(32)]
    public string? ConsentState { get; set; }

    [StringLength(128)]
    public string? InstallationId { get; set; }

    [StringLength(128)]
    public string? AccountId { get; set; }

    [Required, StringLength(60)]
    public string EventName { get; set; } = "";

    private DateTime _ts;
    public DateTime Timestamp
    {
        get => _ts;
        set => _ts = value > DateTime.UtcNow ? DateTime.UtcNow : value;
    }

    [Required]
    public string SessionId { get; set; } = "";

    public SystemProperties SystemProps { get; set; } = new();
    public JsonDocument? Props { get; set; }

    public JsonDocument? UserProperties { get; set; }

    public (JsonObject, JsonObject) SplitProps()
    {
        var stringValues = new JsonObject();
        var numericValues = new JsonObject();

        if (Props != null && Props.RootElement.ValueKind != JsonValueKind.Null)
        {
            // Sort by key to ensure consistent order might be useful in future!
            foreach (var property in Props.RootElement.EnumerateObject().OrderBy(x => x.Name))
            {
                if (property.Value.ValueKind == JsonValueKind.Number)
                    numericValues.Add(property.Name, property.Value.GetDecimal());
                else if (property.Value.ValueKind == JsonValueKind.String)
                {
                    var propertyValue = property.Value.GetString() ?? "";
                    stringValues.Add(property.Name, propertyValue.Truncate(180, "..."));
                }
                else if (property.Value.ValueKind == JsonValueKind.True)
                    stringValues.Add(property.Name, "true");
                else if (property.Value.ValueKind == JsonValueKind.False)
                    stringValues.Add(property.Name, "false");
                else if (property.Value.ValueKind == JsonValueKind.Array)
                    stringValues.Add(property.Name, "[Array]");
                else if (property.Value.ValueKind == JsonValueKind.Object)
                    stringValues.Add(property.Name, "{Object}");
                else if (property.Value.ValueKind == JsonValueKind.Null)
                    stringValues.Add(property.Name, "");
                else if (property.Value.ValueKind == JsonValueKind.Undefined)
                    stringValues.Add(property.Name, "");
            }
        }

        return (stringValues, numericValues);
    }

    public (bool, string) IsValid(ILogger logger)
    {
        var (valid, msg) = ValidateSessionId(logger);
        if (!valid)
            return (false, msg);

        if (Timestamp > DateTime.UtcNow.AddMinutes(10))
            return (false, "Future events are not allowed.");

        if (Timestamp < DateTime.UtcNow.AddDays(-1))
        {
            logger.LogWarning("Event timestamp {EventTimestamp} is too old.", Timestamp);
            return (false, "Event is too old.");
        }

        var locale = LocaleFormatter.FormatLocale(SystemProps.Locale);
        if (locale is null)
            logger.LogWarning("Invalid locale {Locale} received from {OS} using {SdkVersion}", locale, SystemProps.OSName, SystemProps.SdkVersion);

        SystemProps.Locale = locale;

        (valid, msg) = ValidateProps();
        if (!valid)
            return (false, msg);

        (valid, msg) = ValidateUserProperties();
        if (!valid)
            return (false, msg);

        return (true, string.Empty);
    }

    private (bool, string) ValidateSessionId(ILogger logger)
    {
        if (ulong.TryParse(SessionId, out var numericSessionId))
            return ValidateNumericSessionId(numericSessionId, logger);
        
        if (SessionId.Length > 36)
            return (false, $"SessionId must be less than or equal to 36 characters, was: {SessionId}");

        return (true, string.Empty);
    }

    private (bool, string) ValidateNumericSessionId(ulong id, ILogger logger)
    {
        var secondsSinceEpoch = id / 100_000_000;
        var sessionStartedAt = DateTimeOffset.FromUnixTimeSeconds((long)secondsSinceEpoch).UtcDateTime;

        if (sessionStartedAt > DateTime.UtcNow.AddMinutes(10))
        {
            logger.LogWarning("Session {SessionId} timestamp {StartedAt} is in future, received from {SdkVersion}.", id, sessionStartedAt, SystemProps.SdkVersion);
            return (false, "Future sessions are not allowed.");
        }

        if (sessionStartedAt < DateTime.UtcNow.AddDays(-7))
        {
            logger.LogWarning("Session {SessionId} timestamp {StartedAt} is too old, received from {SdkVersion}.", id, sessionStartedAt, SystemProps.SdkVersion);
            return (false, "Session is too old.");
        }

        return (true, string.Empty);
    }

    private (bool, string) ValidateProps()
    {
        if (Props is not null && Props.RootElement.ValueKind != JsonValueKind.Null)
        {
            if (Props.RootElement.ValueKind == JsonValueKind.String)
            {
                var valueAsString = Props.RootElement.GetString() ?? "";
                if (TryParseDocument(valueAsString, out var doc) && doc is not null)
                    Props = doc;
                else 
                    return (false, "Props must be an object or valid stringified JSON.");
            }

            if (Props.RootElement.ValueKind != JsonValueKind.Object)
                return (false, "Props must be an object or valid stringified JSON.");

            if (Props.RootElement.GetRawText().Length > 64 * 1024)
                return (false, "Props must be less than or equal to 65536 bytes.");

            if (Props.RootElement.EnumerateObject().Count() > 50)
                return (false, "Props must contain no more than 50 properties.");

            foreach (var prop in Props.RootElement.EnumerateObject())
            {
                if (string.IsNullOrWhiteSpace(prop.Name))
                    return (false, "Property key must not be empty.");

                if (prop.Name.Length > 40)
                    return (false, "Property keys must be at most 40 characters.");

                if (IsSensitiveKey(prop.Name) || ContainsPrivateData(prop.Value))
                    return (false, "Property contains restricted data.");
            }
        }

        if (!string.IsNullOrEmpty(EventId) && !IsSafeIdentifier(EventId, 128))
            return (false, "EventId is not valid.");
        if (!string.IsNullOrEmpty(InstallationId) && !IsSafeIdentifier(InstallationId, 128))
            return (false, "InstallationId is not valid.");
        if (!string.IsNullOrEmpty(AccountId) && !IsValidIdentity(AccountId))
            return (false, "AccountId is not valid.");
        // Only the original v0 payload may use display labels such as "Button Clicked".
        // Service requests always require an event ID, even without a version.
        var legacy = EventVersion == 0 && string.IsNullOrEmpty(EventId)
            && string.IsNullOrEmpty(Source) && string.IsNullOrEmpty(ConsentState)
            && string.IsNullOrEmpty(AccountId) && string.IsNullOrEmpty(InstallationId)
            && UserProperties is null;
        if (!legacy && (string.IsNullOrEmpty(EventName) || !EventNamePattern.IsMatch(EventName)))
            return (false, "Event names must start with an ASCII letter and contain only ASCII letters, digits, underscores, dots or hyphens.");
        if (string.IsNullOrWhiteSpace(EventName)
            || EventName.Length > 60
            || EventName.Any(char.IsControl)
            || !IsSafeIdentifier(Source ?? "", 32)
            || !IsSafeIdentifier(ConsentState ?? "", 32))
            return (false, "Event metadata contains an invalid identifier.");

        return (true, string.Empty);
    }

    private static readonly Regex EventNamePattern = new(@"\A[A-Za-z][A-Za-z0-9_.-]{0,59}\z");

    private static bool IsSafeIdentifier(string value, int maxLength)
        => value.Length <= maxLength && value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ':');

    // An identity accepted on events and flag requests is opaque and never looks private.
    internal static bool IsValidIdentity(string value)
        => IsSafeIdentifier(value, 128) && !PrivateValue.IsMatch(value);

    private static readonly Regex PrivateValue = new(
        @"@|(?:^|[^a-z0-9-])(?:(?:\+?86[ -]?)?1[3-9][0-9][ -]?[0-9]{4}[ -]?[0-9]{4}|20[0-9]{9,11}|\+[1-9][0-9]{7,14})(?:$|[^a-z0-9])|\bbearer\s+|\beyJ[\w-]+\.[\w-]+\.[\w-]+|(?:token|cookie|sessionid|password|authorization|学号|用户名)\s*[:=：]",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    private static bool ContainsPrivateData(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => PrivateValue.IsMatch(value.GetString()!),
        JsonValueKind.Number => !value.TryGetDecimal(out var number) || PrivateValue.IsMatch(number.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)),
        JsonValueKind.Array => value.EnumerateArray().Any(ContainsPrivateData),
        JsonValueKind.Object => value.EnumerateObject().Any(p => IsSensitiveKey(p.Name) || ContainsPrivateData(p.Value)),
        _ => false
    };

    private static bool IsSensitiveKey(string key) => PrivateValue.IsMatch(key) ||
        key.Contains("apikey", StringComparison.OrdinalIgnoreCase) || key.Contains("user-name", StringComparison.OrdinalIgnoreCase) ||
        key.Contains("password", StringComparison.OrdinalIgnoreCase)
        || key.Contains("passwd", StringComparison.OrdinalIgnoreCase)
        || key.Contains("secret", StringComparison.OrdinalIgnoreCase)
        || key.Contains("token", StringComparison.OrdinalIgnoreCase)
        || key.Contains("cookie", StringComparison.OrdinalIgnoreCase)
        || key.Contains("authorization", StringComparison.OrdinalIgnoreCase)
        || key.Contains("api_key", StringComparison.OrdinalIgnoreCase)
        || key.Contains("api-key", StringComparison.OrdinalIgnoreCase)
        || key.Contains("email", StringComparison.OrdinalIgnoreCase)
        || key.Contains("phone", StringComparison.OrdinalIgnoreCase)
        || key.Contains("student", StringComparison.OrdinalIgnoreCase)
        || key.Contains("user_name", StringComparison.OrdinalIgnoreCase)
        || key.Contains("username", StringComparison.OrdinalIgnoreCase);

    private (bool, string) ValidateUserProperties()
    {
        if (UserProperties is null || UserProperties.RootElement.ValueKind == JsonValueKind.Null)
            return (true, string.Empty);
        if (UserProperties.RootElement.ValueKind != JsonValueKind.Object)
            return (false, "UserProperties must be an object.");
        if (UserProperties.RootElement.GetRawText().Length > 16 * 1024)
            return (false, "UserProperties must be less than or equal to 16384 bytes.");
        if (UserProperties.RootElement.EnumerateObject().Count() > 25)
            return (false, "UserProperties must contain no more than 25 properties.");
        foreach (var property in UserProperties.RootElement.EnumerateObject())
        {
            if (!IsSafeIdentifier(property.Name, 40) || IsSensitiveKey(property.Name) || ContainsPrivateData(property.Value))
                return (false, "User property contains restricted data.");
            if (property.Value.ValueKind is not (JsonValueKind.String or JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False))
                return (false, $"User property '{property.Name}' must be a primitive value.");
            if (property.Value.ValueKind == JsonValueKind.String && property.Value.GetString()?.Length > 100)
                return (false, $"User property '{property.Name}' is too long.");
        }
        return (true, string.Empty);
    }

    private static bool TryParseDocument(string json, out JsonDocument? doc)
    {
        try
        {
            doc = JsonDocument.Parse(json);
            return true;
        }
        catch
        {
            doc = null;
            return false;
        }
    }
}
