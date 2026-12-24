using System.Text.Json;

namespace Aptabase.Features.Ingestion.Buffer;

public readonly struct EventRow
{
    // Events from Debug builds are kept for 6 months
    public static readonly TimeSpan DebugTTL = TimeSpan.FromDays(182);
    // Events from Release builds are kept for 5 years
    public static readonly TimeSpan ReleaseTTL = TimeSpan.FromDays(5 * 365);

    public readonly string AppId;
    public readonly string EventId;
    public readonly ushort EventVersion;
    public readonly DateTime ReceivedAt;
    public readonly string Source;
    public readonly string ConsentState;
    public readonly string InstallationId;
    public readonly string AccountId;
    public readonly DateTime Timestamp;
    public readonly string EventName;
    public readonly string UserId;
    public readonly string SessionId;
    public readonly string OSName;
    public readonly string Platform;
    public readonly string OSVersion;
    public readonly string DeviceModel;
    public readonly string Locale;
    public readonly string AppVersion;
    public readonly string AppBuildNumber;
    public readonly string EngineName;
    public readonly string EngineVersion;
    public readonly string SdkVersion;
    public readonly string CountryCode;
    public readonly string RegionName;
    public readonly string City;
    public readonly string StringProps;
    public readonly string NumericProps;
    public readonly string UserProperties;
    public readonly DateTime TTL;

    public EventRow(ref TrackingEvent e, string userId)
    {
        var ttl = e.IsDebug ? DebugTTL : ReleaseTTL;

        AppId = e.IsDebug ? $"{e.AppId}_DEBUG" : e.AppId;
        EventId = e.EventId;
        EventVersion = e.EventVersion;
        ReceivedAt = e.ReceivedAt;
        Source = e.Source;
        ConsentState = e.ConsentState;
        InstallationId = e.InstallationId;
        AccountId = e.AccountId;
        Timestamp = e.Timestamp;
        EventName = e.EventName;
        UserId = userId;
        SessionId = e.SessionId;
        OSName = e.OSName;
        Platform = e.Platform;
        OSVersion = e.OSVersion;
        DeviceModel = e.DeviceModel;
        Locale = e.Locale;
        AppVersion = e.AppVersion;
        AppBuildNumber = e.AppBuildNumber;
        EngineName = e.EngineName;
        EngineVersion = e.EngineVersion;
        SdkVersion = e.SdkVersion;
        CountryCode = e.CountryCode;
        RegionName = e.RegionName;
        City = e.City;
        StringProps = e.StringProps;
        NumericProps = e.NumericProps;
        UserProperties = e.UserProperties;
        TTL = e.Timestamp.Add(ttl);
    }

    public void WriteJson(StringWriter writer)
    {
        writer.Write("{");
        WriteProperty(writer, "appId", AppId);
        WriteProperty(writer, "eventId", EventId);
        WriteProperty(writer, "eventVersion", EventVersion.ToString());
        WriteProperty(writer, "receivedAt", ReceivedAt.ToString("o"));
        WriteProperty(writer, "source", Source);
        WriteProperty(writer, "consentState", ConsentState);
        WriteProperty(writer, "installationId", InstallationId);
        WriteProperty(writer, "accountId", AccountId);
        WriteProperty(writer, "timestamp", Timestamp.ToString("o"));
        WriteProperty(writer, "eventName", EventName);
        WriteProperty(writer, "userId", UserId);
        WriteProperty(writer, "sessionId", SessionId);
        WriteProperty(writer, "osName", OSName);
        WriteProperty(writer, "platform", Platform);
        WriteProperty(writer, "osVersion", OSVersion);
        WriteProperty(writer, "deviceModel", DeviceModel);
        WriteProperty(writer, "locale", Locale);
        WriteProperty(writer, "appVersion", AppVersion);
        WriteProperty(writer, "appBuildNumber", AppBuildNumber);
        WriteProperty(writer, "engineName", EngineName);
        WriteProperty(writer, "engineVersion", EngineVersion);
        WriteProperty(writer, "sdkVersion", SdkVersion);
        WriteProperty(writer, "countryCode", CountryCode);
        WriteProperty(writer, "regionName", RegionName);
        WriteProperty(writer, "city", City);
        WriteProperty(writer, "stringProps", StringProps);
        WriteProperty(writer, "numericProps", NumericProps);
        WriteProperty(writer, "userProperties", UserProperties);
        WriteProperty(writer, "ttl", TTL.ToString("o"), true);
        writer.Write("}");
    }

    private static void WriteProperty(StringWriter writer, string name, string value, bool isLast = false)
    {
        writer.Write($"\"{name}\": \"{JsonEncodedText.Encode(value)}\" {(isLast ? "" : ",")}");
    }
}
