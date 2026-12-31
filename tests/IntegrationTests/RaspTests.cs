using System.Net;
using Aptabase.Features.Stats;
using ClickHouse.Client.ADO;
using Aptabase.Features.Ingestion.Buffer;
using Aptabase.IntegrationTests.Clients;
using System.Net.Http.Headers;
using System.Text.Json;
using Dapper;
using Xunit;

namespace Aptabase.IntegrationTests;

[Collection("Integration Tests")]
public class RaspTests(IntegrationTestsFixture fixture)
{
    [Fact]
    public async Task FlutterBatchSurvivesPublicIngestionAndIsScopedToDebug()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        var client = new IngestionClient(fixture.CreateClient(), app.AppKey);
        var file = Environment.GetEnvironmentVariable("RASP_BATCH_FILE");
        var batch = await File.ReadAllTextAsync(file ?? Path.Combine(AppContext.BaseDirectory, "rasp-batch.json"));
        var events = JsonSerializer.Deserialize<JsonElement[]>(batch)!;
        var now = DateTime.UtcNow.AddMinutes(-1);
        var rows = events.Select(e => {
            var fields = e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
            fields["timestamp"] = JsonSerializer.SerializeToElement(now);
            return fields;
        }).ToArray();
        Assert.Equal(HttpStatusCode.OK, await client.PostRaw("/api/v0/events", JsonSerializer.Serialize(rows)));
        await fixture.GetHostedService<EventBackgroundWritter>().FlushEvents();
        var scope = $"?appId={app.Id}&period=24h&buildMode=debug";
        var sessions = "/api/_stats/rasp/sessions" + scope + "&eventName=rasp_appIntegrity";
        var session = Assert.Single(await fixture.UserA.GetJson<RaspSessionRow[]>(sessions));
        Assert.Contains(session.Reasons, reason => reason.EndsWith(" / binary_hash_mismatch"));
        Assert.Empty(await fixture.UserA.GetJson<RaspSessionRow[]>(sessions.Replace("buildMode=debug", "buildMode=release")));
        var row = Assert.Single(await fixture.UserA.GetJson<RaspHealthRow[]>("/api/_stats/rasp/health" + scope));
        Assert.Equal(1UL, row.Completed);
        Assert.Equal(0UL, row.ProofAccepted);
    }

    [Fact]
    public async Task OnlyAppScopedServiceReportsCountAsProofOutcomes()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        var health = $"/api/_stats/rasp/health?appId={app.Id}&buildMode=release&period=24h";
        var payload = new[] { new { eventName = "security_device_proof", eventId = "proof-1",
            sessionId = "operation-session", timestamp = DateTime.UtcNow.AddMinutes(-1), source = "server",
            systemProps = new { sdkVersion = "verifier" }, props = new { outcome = "accepted", source = "verified" } } };
        var writer = fixture.GetHostedService<EventBackgroundWritter>();
        var client = new IngestionClient(fixture.CreateClient(), app.AppKey);
        Assert.Equal(HttpStatusCode.OK, await client.PostRaw("/api/v0/events", JsonSerializer.Serialize(payload)));
        await writer.FlushEvents();
        Assert.Equal(0UL, Assert.Single(await fixture.UserA.GetJson<RaspHealthRow[]>(health)).ProofAccepted);

        var (id, secret) = await OAuthTestClient.CreateServiceClient(fixture.UserA, app.Id, "events:write");
        var tokens = await new OAuthTestClient(fixture.CreateClient()).ClientCredentials(id, secret);
        using var service = fixture.CreateClient();
        service.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.AccessToken);
        var url = $"/api/v1/apps/{app.Id}/events";
        (await service.PostAsJsonAsync(url, payload)).EnsureSuccessStatusCode();
        (await service.PostAsJsonAsync(url, new[] { payload[0] with { eventId = "proof-2",
            props = new { outcome = "rejected", source = "verified" } } })).EnsureSuccessStatusCode();
        await writer.FlushEvents();
        var row = Assert.Single(await fixture.UserA.GetJson<RaspHealthRow[]>(health));
        Assert.Equal(1UL, row.ProofAccepted);
        Assert.Equal(1UL, row.ProofRejected);
        Assert.Equal(0UL, row.Completed);
        Assert.Equal(0UL, row.Reporting);
    }

    [Fact]
    public async Task CountsDistinctReportingSessionsAndKeepsClientClaimsOutOfVerifiedEvidence()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        await fixture.GetService<ClickHouseConnection>().ExecuteAsync($$"""
            INSERT INTO events (app_id,timestamp,ttl,session_id,event_name,string_props,os_name,device_model,app_version)
            SELECT '{{app.Id}}',now()-60,now()+INTERVAL 1 DAY,item.1,item.2,item.3,'Windows','Desktop','1.0'
            FROM (SELECT arrayJoin([
              ('a','security_engine_health','{"state":"scanning"}'),
              ('a','security_engine_health','{"state":"findings"}'),
              ('a','rasp_debug','{"severity":"critical","reason":"debugger","source":"verified"}'),
              ('b','security_engine_health','{"state":"failed"}'),
              ('c','app_open','{}')]) AS item)
            """);
        var scope = $"?appId={app.Id}&buildMode=release&period=24h";
        var health = "/api/_stats/rasp/health" + scope;
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.UserB.Get(health)).StatusCode);
        var row = Assert.Single(await fixture.UserA.GetJson<RaspHealthRow[]>(health));
        Assert.Equal(3UL, row.Sessions);
        Assert.Equal(2UL, row.Reporting);
        Assert.Equal(1UL, row.Completed);
        Assert.Equal(1UL, row.Failed);
        Assert.Equal(0UL, Assert.Single(await fixture.UserA.GetJson<RaspHealthRow[]>(health + "&osName=Android")).Sessions);
        var session = Assert.Single(await fixture.UserA.GetJson<RaspSessionRow[]>("/api/_stats/rasp/sessions" + scope));
        Assert.Equal("rasp_debug / critical / debugger", Assert.Single(session.Reasons));
        Assert.Equal(1, session.EventsCount);
        var breakdown = "/api/_stats/rasp/breakdown" + scope;
        var rows = await fixture.UserA.GetJson<RaspBreakdownRow[]>(breakdown);
        Assert.Equal(3, rows.Length);
        Assert.All(rows, r => Assert.Equal(1UL, r.Critical));
        Assert.Empty(await fixture.UserA.GetJson<RaspBreakdownRow[]>(breakdown + "&deviceModel=Phone"));
        foreach (var route in new[] { "summary", "trend", "sessions", "breakdown" })
        {
            var url = $"/api/_stats/rasp/{route}{scope}&severity=";
            Assert.NotEmpty(await fixture.UserA.GetJson<System.Text.Json.JsonElement[]>(url + "critical"));
            Assert.Empty(await fixture.UserA.GetJson<System.Text.Json.JsonElement[]>(url + "warning"));
            Assert.Equal(HttpStatusCode.BadRequest, (await fixture.UserA.Get(url + "unknown")).StatusCode);
        }
        Assert.Equal(3UL, Assert.Single(await fixture.UserA.GetJson<RaspHealthRow[]>(health + "&severity=warning")).Sessions);
    }
}
