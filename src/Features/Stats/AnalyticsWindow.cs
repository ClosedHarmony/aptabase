namespace Aptabase.Features.Stats;

public static class AnalyticsWindow
{
    public const int MaxDays = 365;
    public const string Invalid = "Provide startDate and endDate in ascending order, at most 365 days apart.";

    // ClickHouse DateTime stores unsigned Unix seconds. Reject dates that would wrap.
    public static bool Valid(DateTime? start, DateTime? end) =>
        start is DateTime from && end is DateTime to && from >= DateTime.UnixEpoch &&
        to <= DateTime.UnixEpoch.AddSeconds(uint.MaxValue) && from < to &&
        to - from <= TimeSpan.FromDays(MaxDays);
}
