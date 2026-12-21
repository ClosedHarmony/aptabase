using Aptabase.Features.Ingestion;
using AwesomeAssertions;
using Xunit;

namespace Aptabase.UnitTests.Features.Ingestion;

public class EventDeduplicatorTests
{
    [Fact]
    public void Reserves_an_event_once_per_app()
    {
        using var deduplicator = new EventDeduplicator();

        deduplicator.TryReserve("app-1", "event-1").Should().BeTrue();
        deduplicator.TryReserve("app-1", "event-1").Should().BeFalse();
        deduplicator.TryReserve("app-2", "event-1").Should().BeTrue();
    }

    [Fact]
    public void Releases_a_reservation_when_the_buffer_rejects_it()
    {
        using var deduplicator = new EventDeduplicator();

        deduplicator.TryReserve("app-1", "event-1").Should().BeTrue();
        deduplicator.Release("app-1", "event-1");
        deduplicator.TryReserve("app-1", "event-1").Should().BeTrue();
    }
}
