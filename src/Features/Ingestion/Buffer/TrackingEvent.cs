using System.Text.Json;

namespace Aptabase.Features.Ingestion;

public readonly struct TrackingEvent
{
    public string ReservationPartition => Source is "server" or "luotopia_backend" ? $"{Source}/{AppId}" : AppId;
    public readonly string ClientIpAddress { get; init; }
    public readonly string UserAgent { get; init; }

    public readonly string AppId { get; init; }
    public readonly string EventId { get; init; }
    public readonly ushort EventVersion { get; init; }
    public readonly DateTime ReceivedAt { get; init; }
    public readonly string Source { get; init; }
    public readonly string ConsentState { get; init; }
    public readonly string InstallationId { get; init; }
    public readonly string AccountId { get; init; }
    public readonly DateTime Timestamp { get; init; }
    public readonly string EventName { get; init; }
    public readonly string SessionId { get; init; }
    public readonly string OSName { get; init; }
    public readonly string Platform { get; init; }
    public readonly string OSVersion { get; init; }
    public readonly string DeviceModel { get; init; }
    public readonly string Locale { get; init; }
    public readonly string AppVersion { get; init; }
    public readonly string AppBuildNumber { get; init; }
    public readonly string EngineName { get; init; }
    public readonly string EngineVersion { get; init; }
    public readonly string SdkVersion { get; init; }
    public readonly string CountryCode { get; init; }
    public readonly string RegionName { get; init; }
    public readonly string City { get; init; }
    public readonly string StringProps { get; init; }
    public readonly string NumericProps { get; init; }
    public readonly string UserProperties { get; init; }
    public readonly bool IsDebug { get; init; }
}
