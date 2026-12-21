using Aptabase.Features.Ingestion;
using Aptabase.Features.Ingestion.Buffer;
using Aptabase.Features.Privacy;
using ClickHouse.Client.ADO;
using Dapper;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Aptabase.IntegrationTests;

[Collection("Integration Tests")]
public class EventRecoveryTests(IntegrationTestsFixture fixture)
{
    [Fact]
    public async Task ExhaustionReleasesOnlyTheFailedBlockForResubmission()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        await using var connection = new ClickHouseConnection(Environment.GetEnvironmentVariable("CLICKHOUSE_URL") + $";Database=missing_{Guid.NewGuid():N}");
        var queue = new InMemoryEventBuffer();
        using var dedup = new EventDeduplicator();
        using var writer = new EventBackgroundWritter(queue, fixture.GetService<IUserHasher>(),
            new ClickHouseIngestionClient(connection, NullLogger<ClickHouseIngestionClient>.Instance),
            NullLogger<EventBackgroundWritter>.Instance, dedup);
        var first = new TrackingEvent { AppId = app.Id, EventId = "first", SessionId = "s", Timestamp = DateTime.UtcNow,
            ClientIpAddress = "127.0.0.1", UserAgent = "test" };
        var next = first with { EventId = "next" };
        Assert.True(dedup.TryReserve(app.Id, first.EventId));
        Assert.True(queue.Add(ref first));
        await writer.FlushEvents();
        Assert.True(dedup.TryReserve(app.Id, next.EventId));
        Assert.True(queue.Add(ref next));
        await writer.FlushEvents();
        await writer.FlushEvents();
        await writer.FlushEvents();
        Assert.Equal(2, writer.Count());
        Assert.False(dedup.TryReserve(app.Id, first.EventId));
        await writer.FlushEvents();
        Assert.Equal(1, writer.Count());
        Assert.True(dedup.TryReserve(app.Id, first.EventId));
        Assert.False(dedup.TryReserve(app.Id, next.EventId));
    }

    [Fact]
    public async Task FailedClickHouseWriteSurvivesSaturationAndReplay()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        var admin = fixture.GetService<ClickHouseConnection>();
        var database = "recovery_" + Guid.NewGuid().ToString("N");
        await admin.ExecuteAsync($"CREATE DATABASE {database}");
        await using var cleanup = new TemporaryDatabase(admin, database);
        await using var connection = new ClickHouseConnection(Environment.GetEnvironmentVariable("CLICKHOUSE_URL") + $";Database={database}");
        var client = new ClickHouseIngestionClient(connection, NullLogger<ClickHouseIngestionClient>.Instance);
        var queue = new InMemoryEventBuffer();
        var hasher = fixture.GetService<IUserHasher>();
        using var writer = new EventBackgroundWritter(queue, hasher, client, NullLogger<EventBackgroundWritter>.Instance, fixture.GetService<IEventDeduplicator>());
        var now = DateTime.UtcNow;
        var events = Enumerable.Range(0, InMemoryEventBuffer.Capacity).Select(i => new TrackingEvent
        {
            AppId = app.Id, EventId = $"event_{i}", EventName = "read", SessionId = "s", Timestamp = now,
            ReceivedAt = now, ClientIpAddress = "127.0.0.1", UserAgent = "test", Source = "manual", ConsentState = "granted",
            InstallationId = "install", AccountId = "", OSName = "test", OSVersion = "", Platform = "test", DeviceModel = "",
            Locale = "en", AppVersion = "1", AppBuildNumber = "1", EngineName = "", EngineVersion = "", SdkVersion = "test",
            CountryCode = "", RegionName = "", StringProps = "{}", NumericProps = "{}", UserProperties = "{}"
        }).ToArray();
        Assert.Equal(events.Length, queue.AddRange(ref events));
        await writer.FlushEvents();
        Assert.False(queue.Add(ref events[0]));
        Assert.Equal(events.Length, writer.Count());
        Assert.Equal(events.Length, writer.Count());

        await admin.ExecuteAsync($"CREATE TABLE {database}.events AS default.events");
        var userId = await hasher.CalculateHash(now, app.Id, "s", "127.0.0.1", "test");
        // The first block reached the database, but its acknowledgement was lost.
        var block = events.Take(1000).Select(e => new EventRow(ref e, userId)).ToArray();
        await client.BulkSendEventAsync(block);
        await Task.WhenAll(writer.FlushEvents(), writer.FlushEvents());
        Assert.Equal(0, writer.Count());
        var stored = await admin.QueryAsync<string>($"SELECT event_id FROM {database}.events ORDER BY event_id");
        Assert.Equal(events.Select(e => e.EventId).Order(StringComparer.Ordinal), stored);
    }

    private sealed class TemporaryDatabase(ClickHouseConnection connection, string database) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await connection.ExecuteAsync($"DROP DATABASE {database} SYNC");
    }
}
