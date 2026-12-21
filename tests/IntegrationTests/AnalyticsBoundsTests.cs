using System.Net;
using System.Text.Json;
using Aptabase.Features.Stats;
using Aptabase.Features.Billing;
using Aptabase.IntegrationTests.Clients;
using ClickHouse.Client.ADO;
using Dapper;
using Xunit;

namespace Aptabase.IntegrationTests;

[Collection("Integration Tests")]
public class AnalyticsBoundsTests(IntegrationTestsFixture fixture)
{
    [Fact]
    public async Task RangeEndpointsRejectMissingReversedAndOversizedDates()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        var scope = $"?buildMode=release&appId={app.Id}";
        var errors = $"/api/v0/apps/{app.Id}/errors";
        foreach (var endpoint in new[] { "/api/_stats/metrics", "/api/_stats/periodic", "/api/_stats/top-events",
            "/api/_stats/top-props", errors, errors + "/types", "/api/_export/download" })
        {
            var url = endpoint + scope + "&appName=test&format=csv";
            foreach (var invalid in new[] { "", "&startDate=2025-01-01", "&endDate=2025-02-01",
                "&startDate=2025-01-01&endDate=2025-01-01", "&startDate=2025-02-01&endDate=2025-01-01",
                "&startDate=2025-01-01&endDate=2026-01-01T00:00:01Z", "&startDate=2200-01-01&endDate=2200-01-02" })
                Assert.Equal(HttpStatusCode.BadRequest, (await owner.Get(url + invalid)).StatusCode);
            using var allowed = await owner.Get(url + "&startDate=2025-01-01&endDate=2026-01-01");
            Assert.True(allowed.IsSuccessStatusCode, $"{endpoint} {allowed.StatusCode}");
        }
        var page = errors + scope + "&startDate=2025-01-01&endDate=2025-01-02";
        foreach (var invalid in new[] { "limit=0", "limit=101", "offset=-1", "offset=10001" })
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.Get(page + "&" + invalid)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await owner.Get(page + "&limit=100&offset=10000")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Get("/api/_stats/metrics" + scope + "&period=all")).StatusCode);
    }

    [Fact]
    public async Task OAuthSessionCursorCannotExpandTheRequestedTimeRange()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        var oauth = new OAuthTestClient(fixture.CreateClient());
        var (clientId, secret) = await OAuthTestClient.CreateServiceClient(fixture.UserA, app.Id, "stats:read sessions:read");
        var token = (await oauth.ClientCredentials(clientId, secret)).AccessToken;
        await fixture.GetService<ClickHouseConnection>().ExecuteAsync($"""
            INSERT INTO events (app_id,timestamp,ttl,session_id,event_name)
            SELECT '{app.Id}',toDateTime('2025-02-01')+delta,now()+INTERVAL 1 DAY,'same','read'
            FROM (SELECT arrayJoin([-1,0,1,86401]) AS delta)
            """);
        var url = $"/api/v1/apps/{app.Id}/sessions?from=2025-02-01&to=2025-02-02";
        var result = await oauth.GetJson(url, token);
        Assert.Equal(2, Assert.Single(result.GetProperty("data").EnumerateArray()).GetProperty("events_count").GetInt32());
        var outside = Uri.EscapeDataString("2025-02-03 00:00:00|same");
        Assert.Equal(HttpStatusCode.BadRequest, (await oauth.Get(url + "&cursor=" + outside, token)).StatusCode);
    }

    [Fact]
    public async Task MonthlyUsageIsBoundedAndBillingCombinesDebugAndRelease()
    {
        var app = await fixture.UserA.CreateApp(Guid.NewGuid().ToString());
        await fixture.GetService<ClickHouseConnection>().ExecuteAsync($"""
            INSERT INTO events (app_id,timestamp,ttl,event_name)
            SELECT '{app.Id}',subtractMonths(toStartOfMonth(now()),number),now()+INTERVAL 1 DAY,'read' FROM numbers(61)
            UNION ALL SELECT '{app.Id}_DEBUG',now(),now()+INTERVAL 1 DAY,'debug'
            """);
        var rows = await fixture.UserA.GetJson<JsonElement>($"/api/_export/usage?appId={app.Id}&buildMode=release");
        Assert.Equal(60, rows.GetArrayLength());
        var queries = fixture.GetService<IQueryClient>();
        var args = new { app_ids = new[] { app.Id, app.Id + "_DEBUG" } };
        var usage = await queries.NamedQuerySingleAsync<BillingUsage>("get_billing_usage__v1", args, default);
        Assert.Equal(2, usage.Count);
        var history = (await queries.NamedQueryAsync<BillingHistoricUsage>("billing_historical_usage__v1", args, default)).ToArray();
        Assert.Equal(7, history.Length);
        Assert.Equal(8, history.Sum(row => row.Events));
        var apps = await queries.NamedQueryAsync<BillingUsageByApp>("billing_usage_per_app__v1", new { period = DateTime.UtcNow.ToString("yyyy-MM-01") }, default);
        Assert.Equal(2, Assert.Single(apps, row => row.AppId == app.Id).Count);
    }

    [Fact]
    public async Task ListsAndSessionArraysAreBoundedBeforeDelivery()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        var db = fixture.GetService<ClickHouseConnection>();
        await db.ExecuteAsync($$"""
            INSERT INTO events (app_id,timestamp,ttl,session_id,event_name,string_props,numeric_props)
            SELECT '{{app.Id}}',now()-60,now()+INTERVAL 1 DAY,'recent',toString(number),
                   concat('{"value":"',toString(number),'"}'),'{}' FROM numbers(1001)
            """);
        await db.ExecuteAsync($"""
            INSERT INTO events (app_id,timestamp,ttl,session_id,event_name)
            SELECT '{app.Id}',now()+delta,now()+INTERVAL 1 DAY,toString(delta),'outside'
            FROM (SELECT arrayJoin([-31622400,-7200,7200]) AS delta)
            """);
        var scope = $"?buildMode=release&appId={app.Id}";
        Task<JsonElement> Stats(string path, string extra = "") => owner.GetJson<JsonElement>("/api/_stats/" + path + scope + extra);
        Assert.Equal(100, (await Stats("top-events", "&period=24h")).GetArrayLength());
        Assert.Equal(1000, (await Stats("top-props", "&period=24h")).GetArrayLength());
        Assert.Single((await Stats("live-geo")).EnumerateArray());
        Assert.Equal("recent", Assert.Single((await Stats("live-sessions")).EnumerateArray()).GetProperty("id").GetString());
        Assert.Equal(2, (await Stats("historical-sessions")).GetArrayLength());
        var timeline = await owner.GetJson<SessionTimeline>("/api/_stats/live-session-details" + scope + "&sessionId=recent");
        Assert.Equal(1001UL, timeline.EventsCount);
        Assert.Equal(1000, timeline.EventsName.Length);
        Assert.Equal(1000, timeline.EventsTimestamp.Length);
        Assert.Equal(1000, timeline.EventsStringProps.Length);
        Assert.Equal(1000, timeline.EventsNumericProps.Length);
        Assert.Empty((await Stats("live-session-details", "&sessionId=-31622400")).GetProperty("eventsName").EnumerateArray());
    }

    [Fact]
    public async Task LargeExportsRejectBothFormatsBeforeSendingPartialFiles()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        var db = fixture.GetService<ClickHouseConnection>();
        await db.ExecuteAsync($"""
            INSERT INTO events (app_id,timestamp,ttl,session_id,event_name)
            SELECT '{app.Id}',toDateTime('2025-02-01'),now()+INTERVAL 1 DAY,toString(number),'export' FROM numbers(1000001)
            """);
        foreach (var format in new[] { "csv", "parquet" })
        {
            var url = $"/api/_export/download?appId={app.Id}&buildMode=release&appName=test&format={format}&startDate=2025-02-01&endDate=2025-02-02";
            using var response = await owner.Get(url);
            Assert.Equal(413, (int)response.StatusCode);
            Assert.Null(response.Content.Headers.ContentDisposition);
        }
    }
}
