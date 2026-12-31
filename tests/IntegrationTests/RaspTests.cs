using System.Net;
using Aptabase.Features.Stats;
using ClickHouse.Client.ADO;
using Dapper;
using Xunit;

namespace Aptabase.IntegrationTests;

[Collection("Integration Tests")]
public class RaspTests(IntegrationTestsFixture fixture)
{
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
