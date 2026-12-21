namespace Aptabase.Features.Ingestion;

// One minute of state per process. Reject a new partition when full rather
// than evicting a live counter and resetting its budget.
public sealed class IngestionQuota(TimeProvider clock)
{
    private readonly Dictionary<string, int> _counts = new();
    private readonly Dictionary<string, HashSet<string>> _vocabulary = new();
    private long _minute = -1;

    public bool Admit(string app, string ip, IReadOnlyList<TrackingEvent> events)
    {
        if (events.Count == 0) return true;
        var sessions = events.GroupBy(e => $"s:{app}:{e.SessionId}").ToArray();
        var names = new HashSet<string>();
        foreach (var e in events)
        {
            names.Add("event:" + e.EventName);
            AddKeys(names, e.StringProps, "prop:");
            AddKeys(names, e.NumericProps, "prop:");
            AddKeys(names, e.UserProperties, "user:");
        }
        lock (_counts)
        {
            var minute = clock.GetUtcNow().ToUnixTimeSeconds() / 60;
            if (minute != _minute)
            {
                _counts.Clear();
                _vocabulary.Clear();
                _vocabularySize = 0;
                _minute = minute;
            }
            var appKey = "a:" + app;
            var address = "ip:" + ip;
            if (_counts.GetValueOrDefault(appKey) + events.Count > 6000 ||
                _counts.GetValueOrDefault(address) + events.Count > 1500 ||
                sessions.Any(s => _counts.GetValueOrDefault(s.Key) + s.Count() > 300)) return false;
            var newKeys = sessions.Count(s => !_counts.ContainsKey(s.Key)) +
                (_counts.ContainsKey(appKey) ? 0 : 1) + (_counts.ContainsKey(address) ? 0 : 1);
            if (_counts.Count + newKeys > 100_000) return false;
            var seen = _vocabulary.GetValueOrDefault(app) ?? [];
            names.ExceptWith(seen);
            if (seen.Count + names.Count > 500 || _vocabularySize + names.Count > 100_000) return false;
            _vocabularySize += names.Count;
            seen.UnionWith(names);
            _vocabulary[app] = seen;
            _counts[appKey] = _counts.GetValueOrDefault(appKey) + events.Count;
            _counts[address] = _counts.GetValueOrDefault(address) + events.Count;
            foreach (var s in sessions) _counts[s.Key] = _counts.GetValueOrDefault(s.Key) + s.Count();
            return true;
        }
    }

    private int _vocabularySize;

    private static void AddKeys(HashSet<string> names, string json, string prefix)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        foreach (var property in doc.RootElement.EnumerateObject()) names.Add(prefix + property.Name);
    }
}
