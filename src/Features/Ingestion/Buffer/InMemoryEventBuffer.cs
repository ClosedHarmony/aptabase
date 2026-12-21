namespace Aptabase.Features.Ingestion.Buffer;

public interface IEventBuffer
{
    bool Add(ref TrackingEvent @event);
    int AddRange(ref TrackingEvent[] events);
    int AddRange(ref IEnumerable<TrackingEvent> events);
    int Count { get; }
    TrackingEvent[] Peek(int limit);
    void Complete(int count);
}

public class InMemoryEventBuffer : IEventBuffer
{
    public const int Capacity = 10_000;
    private readonly List<TrackingEvent> _buffer = new();
    private readonly object _lock = new();

    public int Count { get { lock (_lock) return _buffer.Count; } }

    public bool Add(ref TrackingEvent @event)
    {
        lock (_lock)
        {
            if (_buffer.Count >= Capacity)
                return false;
            _buffer.Add(@event);
            return true;
        }
    }

    public int AddRange(ref TrackingEvent[] events)
    {
        lock (_lock)
        {
            var count = Math.Min(events.Length, Capacity - _buffer.Count);
            if (count > 0)
                _buffer.AddRange(events[..count]);
            return count;
        }
    }

    public int AddRange(ref IEnumerable<TrackingEvent> events)
    {
        lock (_lock)
        {
            var count = 0;
            foreach (var @event in events)
            {
                if (_buffer.Count >= Capacity)
                    break;
                _buffer.Add(@event);
                count++;
            }
            return count;
        }
    }

    public TrackingEvent[] Peek(int limit)
    {
        lock (_lock)
            return _buffer.Take(limit).ToArray();
    }

    public void Complete(int count)
    {
        lock (_lock)
            _buffer.RemoveRange(0, count);
    }
}
