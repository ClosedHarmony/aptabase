using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Aptabase.Features.Ingestion.Buffer;
using Aptabase.IntegrationTests.Clients;
using ClickHouse.Client.ADO;
using Dapper;
using Xunit;

namespace Aptabase.IntegrationTests;

[Collection("Integration Tests")]
public class ServiceIngestionTests(IntegrationTestsFixture fixture)
{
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
