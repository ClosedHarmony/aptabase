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
    private sealed class LiveFactAttribute : FactAttribute
    {
        public LiveFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("RASP_LIVE_DIR") is null)
                Skip = "Requires the live Flutter SDK and an isolated server";
        }
    }

    [LiveFact]
    public async Task NativeFindingOverHttp()
    {
        var directory = Environment.GetEnvironmentVariable("RASP_LIVE_DIR")!;
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        Assert.StartsWith("A-DEV-", app.AppKey);
        var ready = Path.Combine(directory, "app.key");
        await File.WriteAllTextAsync(ready + ".tmp", app.AppKey);
        File.Move(ready + ".tmp", ready);
        var scope = $"?appId={app.Id}&period=24h&buildMode=debug";
        var sessions = "/api/_stats/rasp/sessions" + scope + "&eventName=rasp_appIntegrity";
        var health = "/api/_stats/rasp/health" + scope;
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        while (true)
        {
            await Task.Delay(1500, deadline.Token);
            var matches = await fixture.UserA.GetJson<RaspSessionRow[]>(sessions);
            if (matches.Length == 0) continue;
            var row = Assert.Single(await fixture.UserA.GetJson<RaspHealthRow[]>(health));
            if (row.Completed == 0) continue;
            var session = Assert.Single(matches);
            Assert.Contains(session.Reasons, reason => reason.EndsWith(" / binary_hash_mismatch"));
            Assert.Equal(1UL, row.Sessions);
            Assert.Equal(1UL, row.Failed);
            Assert.Equal(1UL, row.Completed);
            Assert.Equal(0UL, row.ProofAccepted);
            Assert.Equal(HttpStatusCode.Forbidden, (await fixture.UserB.Get(sessions)).StatusCode);
            Assert.Empty(await fixture.UserA.GetJson<RaspSessionRow[]>(sessions.Replace("buildMode=debug", "buildMode=release")));
            var timings = await MeasureHealthEndpoint();
            var output = Path.Combine(directory, "result.json");
            await File.WriteAllTextAsync(output + ".tmp", JsonSerializer.Serialize(new {
                session.OsName, session.Reasons, row.Sessions, row.Failed, row.Completed, row.ProofAccepted, timings
            }));
            File.Move(output + ".tmp", output);
            return;
        }
    }

    private async Task<object> MeasureHealthEndpoint()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        await fixture.GetService<ClickHouseConnection>().ExecuteAsync($$"""
            INSERT INTO events (app_id,timestamp,ttl,session_id,event_name,string_props)
            SELECT '{{app.Id}}', now()-60, now()+INTERVAL 1 DAY, toString(intDiv(number,10)),
                   if(number%10=0,'security_engine_health','app_open'),
                   multiIf(number%10!=0,'{}',number%100=0,'{"state":"failed"}','{"state":"noFindings"}')
            FROM numbers(1000000)
            """);
        var url = $"/api/_stats/rasp/health?appId={app.Id}&buildMode=release&period=24h";
        var samples = new List<double>();
        for (var i = 0; i <= 20; i++)
        {
            var start = System.Diagnostics.Stopwatch.GetTimestamp();
            var row = Assert.Single(await fixture.UserA.GetJson<RaspHealthRow[]>(url));
            var elapsed = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            Assert.Equal(100000UL, row.Sessions);
            Assert.Equal(90000UL, row.Completed);
            Assert.Equal(10000UL, row.Failed);
            if (i > 0) samples.Add(elapsed);
        }
        samples.Sort();
        return new { rows = 1000000, requests = samples.Count, medianMs = (samples[9] + samples[10]) / 2, p95Ms = samples[18] };
    }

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
