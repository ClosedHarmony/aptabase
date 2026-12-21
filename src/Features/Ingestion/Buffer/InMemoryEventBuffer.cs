namespace Aptabase.Features.Ingestion.Buffer;

public interface IEventBuffer
{
    bool Add(ref TrackingEvent @event);
    int AddRange(ref TrackingEvent[] events);
    int AddRange(ref IEnumerable<TrackingEvent> events);
    TrackingEvent[] TakeAll();
}

public class InMemoryEventBuffer : IEventBuffer
{
    public const int Capacity = 10_000;
    private List<TrackingEvent> _buffer = new();
    private object _lock = new object();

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

    public TrackingEvent[] TakeAll()
    {
        lock (_lock)
        {
            var items = _buffer.ToArray();
            _buffer.Clear();
            return items;
        }
    }
}
