using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Aptabase.Features.Ingestion;
using Aptabase.Features.Ingestion.Buffer;
using Microsoft.AspNetCore.TestHost;
using Aptabase.IntegrationTests.Clients;
using ClickHouse.Client.ADO;
using Dapper;
using Xunit;

namespace Aptabase.IntegrationTests;

[Collection("Integration Tests")]
public class ServiceIngestionTests(IntegrationTestsFixture fixture)
{
    private sealed class QuotaClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task SessionQuotaRejectsWholeBatchAndAllowsRetryInNextMinute()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        var clock = new QuotaClock();
        await using var factory = new CustomWebApplicationFactory<Program>();
        await using var host = factory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
            services.AddSingleton(new IngestionQuota(clock))));
        using var client = host.CreateClient();
        client.DefaultRequestHeaders.Add("App-Key", app.AppKey);
        const string url = "/api/v0/events";
        var row = new { eventName = "read", eventId = "retry", sessionId = "full",
            timestamp = DateTime.UtcNow, systemProps = new { sdkVersion = "test" } };
        for (var batch = 0; batch < 12; batch++)
        {
            var rows = Enumerable.Range(0, 25).Select(i => row with { eventId = $"row-{batch}-{i}" }).ToArray();
            (await client.PostAsJsonAsync(url, rows)).EnsureSuccessStatusCode();
        }

        var retry = new[] { row with { eventId = "other", sessionId = "other" }, row };
        var rejected = await client.PostAsJsonAsync(url, retry);
        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
        Assert.Equal(TimeSpan.FromMinutes(1), rejected.Headers.RetryAfter?.Delta);
        var writer = host.Services.GetServices<IHostedService>().OfType<EventBackgroundWritter>().Single();
        var db = fixture.GetService<ClickHouseConnection>();
        var query = $"SELECT event_id FROM events WHERE app_id = '{app.Id}'";
        await writer.FlushEvents();
        Assert.Equal(300, (await db.QueryAsync<string>(query)).Count());

        clock.Now = clock.Now.AddMinutes(1);
        (await client.PostAsJsonAsync(url, retry)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync(url, retry)).EnsureSuccessStatusCode();
        await writer.FlushEvents();
        var ids = (await db.QueryAsync<string>(query)).ToList();
        Assert.Equal(302, ids.Count);
        Assert.Single(ids, id => id == "other");
        Assert.Single(ids, id => id == "retry");
    }

    [Fact]
    public async Task PublicAndServiceNamesRespectTheEnvelopeAndBatchContracts()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        var client = new IngestionClient(fixture.CreateClient(), app.AppKey);
        var (id, secret) = await OAuthTestClient.CreateServiceClient(fixture.UserA, app.Id, "events:write");
        var tokens = await new OAuthTestClient(fixture.CreateClient()).ClientCredentials(id, secret);
        using var service = fixture.CreateClient();
        service.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var url = $"/api/v1/apps/{app.Id}/events";
        var legacy = new { eventName = "Button Clicked", sessionId = "s", timestamp = DateTime.UtcNow, systemProps = new { sdkVersion = "test" } };
        var valid = new { eventName = "A.b-0_" + new string('x', 54), eventId = "ok", legacy.sessionId, legacy.timestamp, legacy.systemProps };
        Task<HttpStatusCode> Single(object value) => client.PostRaw("/api/v0/event", JsonSerializer.Serialize(value));
        Assert.Equal(HttpStatusCode.OK, await Single(legacy));
        Assert.Equal(HttpStatusCode.BadRequest, await Single(legacy with { eventName = " Luotopia_reserved" }));
        Assert.Equal(HttpStatusCode.BadRequest, await Single(new { legacy.eventName, legacy.sessionId, legacy.timestamp, legacy.systemProps, eventVersion = 1 }));
        foreach (var name in new[] { legacy.eventName, "1start", "_start", "a/b", "课程", "end\n", valid.eventName + "x" })
        {
            var invalid = valid with { eventName = name, eventId = "bad" };
            Assert.Equal(HttpStatusCode.BadRequest, await Single(invalid));
            Assert.Equal(HttpStatusCode.BadRequest, (await service.PostAsJsonAsync(url, new[] { valid, invalid })).StatusCode);
        }
        var mixed = new[] { valid, valid with { eventName = "bad/name", eventId = "bad" } };
        Assert.Equal(HttpStatusCode.OK, await client.PostRaw("/api/v0/events", JsonSerializer.Serialize(mixed)));
        (await service.PostAsJsonAsync(url, new[] { valid with { eventName = "job_completed" } })).EnsureSuccessStatusCode();
        await fixture.GetHostedService<EventBackgroundWritter>().FlushEvents();
        var names = await fixture.GetService<ClickHouseConnection>().QueryAsync<string>(
            $"SELECT event_name FROM events WHERE app_id = '{app.Id}' ORDER BY event_name");
        Assert.Equal(new[] { valid.eventName, legacy.eventName, "job_completed" }, names);
    }

    [Fact]
    public async Task DeploymentSelectedServiceCanWriteReservedEvents()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        var (id, secret) = await OAuthTestClient.CreateServiceClient(fixture.UserA, app.Id, "events:write");
        var tokens = await new OAuthTestClient(fixture.CreateClient()).ClientCredentials(id, secret);
        await using var factory = new CustomWebApplicationFactory<Program>();
        await using var configured = factory.WithWebHostBuilder(b => b.UseSetting("LUOTOPIA_INGESTION_CLIENT_ID", id));
        using var client = configured.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var payload = new[] { new { eventId = "confirmed", eventName = "luotopia_order_paid", sessionId = "s",
            timestamp = DateTime.UtcNow, systemProps = new { sdkVersion = "test" } } };
        (await client.PostAsJsonAsync($"/api/v1/apps/{app.Id}/events", payload)).EnsureSuccessStatusCode();
        await configured.Services.GetServices<IHostedService>().OfType<EventBackgroundWritter>().Single().FlushEvents();
        var source = await fixture.GetService<ClickHouseConnection>().QuerySingleAsync<string>($"SELECT source FROM events WHERE app_id = '{app.Id}'");
        Assert.Equal("luotopia_backend", source);
    }

    [Fact]
    public async Task OnlyScopedServiceCanWriteItsAppAndPublicIdsDoNotSuppressIt()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        var other = await fixture.UserB.CreateApp(Guid.NewGuid().ToString());
        var oauth = new OAuthTestClient(fixture.CreateClient());
        var (id, secret) = await OAuthTestClient.CreateServiceClient(fixture.UserA, app.Id, "events:write");
        var tokens = await oauth.ClientCredentials(id, secret);
        using var client = fixture.CreateClient();
        var url = $"/api/v1/apps/{app.Id}/events";
        var payload = new[] { new { eventId = "one", eventName = "read", source = "luotopia_backend", sessionId = "s",
            timestamp = DateTime.UtcNow, systemProps = new { sdkVersion = "test" } } };
        var reserved = new[] { payload[0] with { eventName = "luotopia_order_paid", eventId = "two" } };
        var publicClient = new IngestionClient(fixture.CreateClient(), app.AppKey);
        Assert.Equal(HttpStatusCode.OK, await publicClient.PostRaw("/api/v0/events", JsonSerializer.Serialize(payload)));
        Assert.Equal(HttpStatusCode.BadRequest, await publicClient.PostRaw("/api/v0/event", JsonSerializer.Serialize(reserved[0])));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(url, payload)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/v1/apps/{other.Id}/events", payload)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync(url, reserved)).StatusCode);
        (await client.PostAsJsonAsync(url, payload)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync(url, payload)).EnsureSuccessStatusCode();
        await fixture.GetHostedService<EventBackgroundWritter>().FlushEvents();
        var sources = await fixture.GetService<ClickHouseConnection>().QueryAsync<string>($"SELECT source FROM events WHERE app_id = '{app.Id}' ORDER BY source");
        Assert.Equal(new[] { "legacy", "server" }, sources);
    }

    [Fact]
    public async Task ReadOnlyServiceCannotIngest()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        var (id, secret) = await OAuthTestClient.CreateServiceClient(fixture.UserA, app.Id);
        var tokens = await new OAuthTestClient(fixture.CreateClient()).ClientCredentials(id, secret);
        using var client = fixture.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync($"/api/v1/apps/{app.Id}/events", Array.Empty<object>())).StatusCode);
    }
}
