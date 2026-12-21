using Aptabase.Features.Ingestion;
using Aptabase.Features.Ingestion.Buffer;
using AwesomeAssertions;
using Xunit;

namespace Aptabase.UnitTests.Features.Ingestion;

public class InMemoryEventBufferTests
{
    [Fact]
    public void Rejects_events_after_reaching_capacity()
    {
        var buffer = new InMemoryEventBuffer();
        var eventValue = new TrackingEvent { EventName = "test" };
        var fullBatch = Enumerable.Repeat(eventValue, InMemoryEventBuffer.Capacity).ToArray();

        buffer.AddRange(ref fullBatch).Should().Be(InMemoryEventBuffer.Capacity);

        buffer.Add(ref eventValue).Should().BeFalse();
        buffer.Count.Should().Be(InMemoryEventBuffer.Capacity);
    }

    [Fact]
    public void Adds_only_the_available_prefix_of_a_batch()
    {
        var buffer = new InMemoryEventBuffer();
        var eventValue = new TrackingEvent { EventName = "test" };
        var initial = Enumerable.Repeat(eventValue, InMemoryEventBuffer.Capacity - 1).ToArray();
        var batch = new[] { eventValue, eventValue };

        buffer.AddRange(ref initial).Should().Be(InMemoryEventBuffer.Capacity - 1);
        buffer.AddRange(ref batch).Should().Be(1);
        buffer.Count.Should().Be(InMemoryEventBuffer.Capacity);
    }
}
