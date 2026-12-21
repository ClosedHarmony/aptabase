using Microsoft.Extensions.Caching.Memory;

namespace Aptabase.Features.Ingestion;

public interface IEventDeduplicator
{
    bool TryReserve(string appId, string? eventId);
    void Release(string appId, string? eventId);
}

public sealed class EventDeduplicator : IEventDeduplicator, IDisposable
{
    private readonly MemoryCache _cache = new(new MemoryCacheOptions { SizeLimit = 100_000 });
    private readonly object _lock = new();

    public bool TryReserve(string appId, string? eventId)
    {
        if (string.IsNullOrWhiteSpace(eventId))
            return true;

        lock (_lock)
        {
            var key = $"{appId}:{eventId}";
            if (_cache.TryGetValue(key, out _))
                return false;

            _cache.Set(key, true, new MemoryCacheEntryOptions
            {
                AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(2),
                Size = 1,
            });
            return true;
        }
    }

    public void Release(string appId, string? eventId)
    {
        if (!string.IsNullOrWhiteSpace(eventId))
        {
            lock (_lock)
                _cache.Remove($"{appId}:{eventId}");
        }
    }

    public void Dispose() => _cache.Dispose();
}
