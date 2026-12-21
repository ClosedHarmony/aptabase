using System.Net;
using System.Text.Json;
using ClickHouse.Client.ADO;
using Dapper;
using Xunit;

namespace Aptabase.IntegrationTests;

[Collection("Integration Tests")]
public class ProductAnalyticsTests(IntegrationTestsFixture fixture)
{
    [Fact]
    public async Task DownloadAttributesRefundsToFirstChannelAndSeparatesCurrencies()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        var db = fixture.GetService<ClickHouseConnection>();
        await db.ExecuteAsync($$"""
            INSERT INTO events (app_id,timestamp,ttl,installation_id,event_name,string_props,numeric_props)
            SELECT '{{app.Id}}',toDateTime('2026-01-01') + item.1,now()+INTERVAL 1 DAY,item.2,item.3,item.4,item.5
            FROM (SELECT arrayJoin([(0,'a','open','{"channel":"campus"}','{}'),
                (1,'a','purchase','{"currency":"CNY","channel":"other"}','{"value_micros":5000000}'),
                (2,'a','refund','{"currency":"CNY"}','{"value_micros":1000000}'),
                (3,'b','purchase','{"currency":"USD","channel":"campus"}','{"value_micros":10000000}')]) AS item)
            """);
        var url = $"/api/_apps/{app.Id}/revenue-estimate?currency=CNY&group_by=channel&from=2026-01-01&to=2026-02-01&download=true";
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.UserB.Get(url)).StatusCode);
        var result = await owner.Get(url);
        result.EnsureSuccessStatusCode();
        Assert.Equal("attachment", result.Content.Headers.ContentDisposition?.DispositionType);
        var report = await result.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(report.GetProperty("verified").GetBoolean());
        var row = Assert.Single(report.GetProperty("data").EnumerateArray());
        Assert.Equal("campus", row.GetProperty("group").GetString());
        Assert.Equal(4000000m, row.GetProperty("netMicros").GetDecimal());
        Assert.Equal(2000000m, row.GetProperty("windowValuePerIdentityMicros").GetDecimal());
    }

    [Fact]
    public async Task ReportsRespectOrderIdentityCohortsAndExclusiveEnd()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        var path = $"/api/_apps/{app.Id}";
        var db = fixture.GetService<ClickHouseConnection>();
        await db.ExecuteAsync($@"INSERT INTO events (app_id,timestamp,ttl,account_id,session_id,event_name,string_props)
            SELECT '{app.Id}',toDateTime('2026-01-01') + item.1,now()+INTERVAL 1 DAY,item.2,item.3,item.4,'{{""channel"":""campus""}}'
            FROM (SELECT arrayJoin([(0,'a','1','open'),(1,'a','2','read'),(2,'a','2','share'),
                (0,'b','3','read'),(1,'b','3','open'),(2,'b','3','share'),(0,'c','4','open'),
                (86400,'a','5','visit'),(86401,'a','5','visit'),(604800,'b','6','visit'),
                (2592000,'a','7','visit'),(2678400,'c','4','share')]) AS item)");
        const string range = "?from=2026-01-01&to=2026-02-01";
        var conversion = await owner.Post(path + "/conversions", new { name = "Shares", eventName = "share" });
        var cid = (await conversion.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        var report = await owner.GetJson<JsonElement>($"{path}/conversions/{cid}/report{range}&group_by=channel");
        var data = report.GetProperty("data")[0];
        Assert.Equal("campus", data.GetProperty("group").GetString());
        Assert.Equal(2d / 3, data.GetProperty("rate").GetDouble(), 6);
        var funnel = await owner.Post(path + "/funnels", new { name = "Flow", steps = new[] { "open", "read", "share" } });
        var fid = (await funnel.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        var url = $"{path}/funnels/{fid}/report{range}";
        var steps = (await owner.GetJson<JsonElement>(url)).GetProperty("steps");
        Assert.Equal(3, steps[0].GetProperty("users").GetInt32());
        Assert.Equal(1, steps[1].GetProperty("users").GetInt32());
        Assert.Equal(2d / 3, steps[1].GetProperty("dropOffRate").GetDouble(), 6);
        Assert.Equal(1, steps[2].GetProperty("rate").GetDouble());
        var sessions = (await owner.GetJson<JsonElement>(url + "&mode=session")).GetProperty("steps");
        Assert.Equal(0, sessions[1].GetProperty("sessions").GetInt32());
        var retention = (await owner.GetJson<JsonElement>(path + "/retention" + range)).GetProperty("data")[0];
        Assert.Equal(3, retention.GetProperty("cohortUsers").GetInt32());
        Assert.Equal(1, retention.GetProperty("day1").GetInt32());
        Assert.Equal(1, retention.GetProperty("day7").GetInt32());
        Assert.Equal(1, retention.GetProperty("day30").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Get(path + "/retention")).StatusCode);
    }

    [Fact]
    public async Task AudienceRefreshCombinesAlternativesAndReconcilesExactlyOneThousandMembers()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        var path = $"/api/_apps/{app.Id}/audiences";
        var created = await owner.Post(path, new
        {
            name = "Engaged",
            conditions = new
            {
                all = new[] { new { type = "event", name = "open" }, new { type = "event", name = "read" } },
                any = new object[] { new { type = "event", name = "share" }, new { type = "user_property", key = "tier", value = "pro" } },
                none = new[] { new { type = "event", name = "leave" } }
            }
        });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
        var url = $"{path}/{id}";
        Assert.Single(await owner.GetJson<JsonElement[]>(path));
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.UserB.Post(url + "/refresh")).StatusCode);
        var db = fixture.GetService<ClickHouseConnection>();
        await db.ExecuteAsync($@"INSERT INTO events (app_id,timestamp,ttl,account_id,event_name,user_properties)
            SELECT '{app.Id}',now(),now()+INTERVAL 1 DAY,toString(number),arrayJoin(['open','read','share']),'{{}}' FROM numbers(1000)");
        (await owner.Post(url + "/refresh")).EnsureSuccessStatusCode();
        var initial = await owner.GetJson<JsonElement>(url + "/members");
        Assert.Equal(1000, initial.GetProperty("count").GetInt32());
        Assert.False(initial.GetProperty("truncated").GetBoolean());
        await db.ExecuteAsync($@"INSERT INTO events (app_id,timestamp,ttl,account_id,event_name,user_properties)
            SELECT '{app.Id}',now(),now()+INTERVAL 1 DAY,'0','leave','{{}}'
            UNION ALL SELECT '{app.Id}',now(),now()+INTERVAL 1 DAY,'extra',arrayJoin(['open','read']),'{{""tier"":""pro""}}'");
        (await owner.Post(url + "/refresh")).EnsureSuccessStatusCode();
        var current = await owner.GetJson<JsonElement>(url + "/members");
        Assert.Equal(1000, current.GetProperty("count").GetInt32());
        Assert.Contains(current.GetProperty("members").EnumerateArray(), m => m.GetProperty("userId").GetString() == "extra");
        var history = await owner.GetJson<JsonElement>(url + "/members?includeExited=true");
        Assert.True(history.GetProperty("truncated").GetBoolean());
        Assert.Equal(1001, history.GetProperty("count").GetInt32());
        Assert.Contains(history.GetProperty("members").EnumerateArray(), m => m.GetProperty("userId").GetString() == "0" && !m.GetProperty("active").GetBoolean() && m.GetProperty("exitedAt").ValueKind == JsonValueKind.String);
        await db.ExecuteAsync($@"INSERT INTO events (app_id,timestamp,ttl,account_id,event_name)
            SELECT '{app.Id}',now(),now()+INTERVAL 1 DAY,'overflow',arrayJoin(['open','read','share'])");
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Post(url + "/refresh")).StatusCode);
        Assert.Equal(current.GetRawText(), (await owner.GetJson<JsonElement>(url + "/members")).GetRawText());
        Assert.Equal(HttpStatusCode.NoContent, (await owner.Http.DeleteAsync(url)).StatusCode);
    }
}
