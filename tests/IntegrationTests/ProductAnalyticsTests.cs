using System.Net;
using System.Text.Json;
using ClickHouse.Client.ADO;
using Dapper;
using FluentMigrator.Runner;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Aptabase.IntegrationTests;

[Collection("Integration Tests")]
public class ProductAnalyticsTests(IntegrationTestsFixture fixture)
{
    [Fact]
    public async Task LuotopiaSeparatesReportsAndAudienceSnapshotsByBuildMode()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp("Luotopia");
        var prod = $"/api/_apps/{app.Id}";
        var dev = prod + "/debug";
        var range = $"?from={DateTime.UtcNow.AddDays(-2):yyyy-MM-dd}&to={DateTime.UtcNow.AddDays(1):yyyy-MM-dd}";
        await fixture.GetService<ClickHouseConnection>().ExecuteAsync($"""
            INSERT INTO events (app_id,timestamp,ttl,installation_id,event_name)
            SELECT concat('{app.Id}',item.1),toStartOfDay(now())-120+item.2,now()+INTERVAL 1 DAY,item.3,item.4
            FROM (SELECT arrayJoin([('',0,'a','course_view'),('',1,'a','review_submit'),
                ('',2,'a','app_open'),('_DEBUG',0,'b','app_open'),('_DEBUG',1,'b','screen_view'),
                ('_DEBUG',0,'c','app_open'),('_DEBUG',2,'c','review_submit')]) AS item)
            """);
        Assert.Equal(HttpStatusCode.Forbidden, (await fixture.UserB.Get(dev + "/retention" + range)).StatusCode);
        var audienceIds = new Dictionary<string, string>();
        foreach (var (path, other, size, goal, start, segment) in new[] {
            (prod, dev, 1, "review_submit", "course_view", "Course viewers"),
            (dev, prod, 2, "screen_view", "app_open", "App launches") })
        {
            var retention = await owner.GetJson<JsonElement>(path + "/retention" + range);
            Assert.Equal(size, retention.GetProperty("data")[0].GetProperty("cohortUsers").GetInt32());
            async Task<string> Find(string kind, Func<JsonElement, bool> matches)
            {
                var defs = await owner.GetJson<JsonElement[]>($"{path}/{kind}");
                Assert.Equal(2, defs.Length);
                return Assert.Single(defs, matches.Invoke).GetProperty("id").GetString()!;
            }
            var conversion = await Find("conversions", x => x.GetProperty("eventName").GetString() == goal);
            var funnel = await Find("funnels", x => x.GetProperty("steps")[0].GetString() == start);
            var audience = await Find("audiences", x => x.GetProperty("name").GetString() == segment);
            var conversionUrl = $"/conversions/{conversion}/report{range}";
            var funnelUrl = $"/funnels/{funnel}/report{range}";
            var audienceUrl = $"/audiences/{audience}";
            audienceIds[path] = audience;
            var data = (await owner.GetJson<JsonElement>(path + conversionUrl)).GetProperty("data")[0];
            Assert.Equal(1d / size, data.GetProperty("rate").GetDouble());
            var steps = (await owner.GetJson<JsonElement>(path + funnelUrl)).GetProperty("steps");
            Assert.Equal(size, steps[0].GetProperty("users").GetInt32());
            Assert.Equal(1, steps[1].GetProperty("users").GetInt32());
            (await owner.Post(path + audienceUrl + "/refresh")).EnsureSuccessStatusCode();
            var snapshot = await owner.GetJson<JsonElement>(path + audienceUrl + "/members");
            Assert.Equal(size, snapshot.GetProperty("count").GetInt32());
            Assert.Equal(HttpStatusCode.NotFound, (await owner.Post(other + audienceUrl + "/refresh")).StatusCode);
            var grouped = $"/retention{range}&group_by=audience&audience_id={audience}";
            Assert.Equal("member", (await owner.GetJson<JsonElement>(path + grouped)).GetProperty("data")[0].GetProperty("group").GetString());
            foreach (var url in new[] { conversionUrl, funnelUrl, audienceUrl + "/members", grouped })
                Assert.Equal(HttpStatusCode.NotFound, (await owner.Get(other + url)).StatusCode);
            if (path == dev)
                Assert.Equal(HttpStatusCode.BadRequest, (await owner.Post("/api/_flags", new {
                    appId = app.Id, key = "theme", value = "test", environment = "production", audienceId = audience })).StatusCode);
        }

        using var scope = fixture.GetService<IServiceScopeFactory>().CreateScope();
        // A rolled-back image uses the original names without a mode predicate.
        await using var db = scope.ServiceProvider.GetRequiredService<Aptabase.Data.IDbContext>().Connection;
        var appId = app.Id;
        foreach (var kind in new[] { "conversions", "funnels", "audiences" })
        {
            var legacy = await db.QueryAsync<string>($"SELECT id FROM product_{kind} WHERE app_id=@appId", new { appId });
            var current = await owner.GetJson<JsonElement[]>($"{prod}/{kind}");
            Assert.Equal(current.Select(x => x.GetProperty("id").GetString()).Order(), legacy.Order());
        }
        var debugId = audienceIds[dev];
        var debugMembers = $"/audiences/{debugId}/members";
        Assert.Equal(0, await db.ExecuteAsync("DELETE FROM product_audiences WHERE app_id=@appId AND id=@debugId", new { appId, debugId }));
        Assert.Equal(2, (await owner.GetJson<JsonElement>(dev + debugMembers)).GetProperty("count").GetInt32());
        var runner = scope.ServiceProvider.GetRequiredService<IMigrationRunner>();
        runner.MigrateDown(24);
        runner.MigrateUp();
        Assert.Equal(1, (await owner.GetJson<JsonElement>($"{prod}/audiences/{audienceIds[prod]}/members")).GetProperty("count").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Get(dev + debugMembers)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.Get(prod + debugMembers)).StatusCode);
        foreach (var path in new[] { prod, dev })
            foreach (var kind in new[] { "conversions", "funnels", "audiences" })
                Assert.Equal(2, (await owner.GetJson<JsonElement[]>($"{path}/{kind}")).Length);
    }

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
    public async Task LifetimeValueIncludesOnlyTrustedServiceRevenue()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        var db = fixture.GetService<ClickHouseConnection>();
        await db.ExecuteAsync($$"""
            INSERT INTO events (app_id,timestamp,ttl,installation_id,event_name,source,string_props,numeric_props)
            SELECT '{{app.Id}}',toDateTime('2026-01-01') + item.1,now()+INTERVAL 1 DAY,item.2,item.3,item.4,item.5,item.6
            FROM (SELECT arrayJoin([
                (0,'trusted','purchase','server','{"currency":"CNY"}','{"value_micros":5000000}'),
                (1,'public','purchase','manual','{"currency":"CNY"}','{"value_micros":9000000}'),
                (2,'trusted','refund','luotopia_backend','{"currency":"CNY"}','{"value_micros":1000000}')
            ]) AS item)
            """);

        var report = await owner.GetJson<JsonElement>($"/api/_apps/{app.Id}/ltv?currency=CNY&from=2026-01-01&to=2026-02-01");
        Assert.True(report.GetProperty("verified").GetBoolean());
        var row = Assert.Single(report.GetProperty("data").EnumerateArray());
        Assert.Equal(4000000m, row.GetProperty("netMicros").GetDecimal());
        Assert.Equal(4000000m, row.GetProperty("windowValuePerIdentityMicros").GetDecimal());
    }

    [Fact]
    public async Task ExperimentReportCalculatesVariantRatesAndMarksSmallSamples()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        (await owner.Post("/api/_flags", new { appId = app.Id, key = "ab_layout", value = "enabled", environment = "development" })).EnsureSuccessStatusCode();
        var db = fixture.GetService<ClickHouseConnection>();
        await db.ExecuteAsync($$"""
            INSERT INTO events (app_id,timestamp,ttl,installation_id,event_name,session_id)
            SELECT '{{app.Id}}',toDateTime('2026-01-01') + item.1,now()+INTERVAL 1 DAY,item.2,item.3,item.4
            FROM (SELECT arrayJoin([
                (0,'c1','ab_layout_control','s1'), (1,'c1','purchase','s1'),
                (2,'c2','ab_layout_control','s2'),
                (3,'t1','ab_layout_test','s3'), (4,'t1','purchase','s3'),
                (5,'t2','ab_layout_test','s4'), (6,'t2','purchase','s4'),
                (7,'t3','ab_layout_test','s5')
            ]) AS item)
            """);

        var report = await owner.GetJson<JsonElement>($"/api/_apps/{app.Id}/experiments/layout/report?conversionEvent=purchase&from=2026-01-01&to=2026-02-01");
        var analysis = report.GetProperty("analysis");
        Assert.Equal(2, analysis.GetProperty("controlIdentities").GetInt32());
        Assert.Equal(1, analysis.GetProperty("controlConverted").GetInt32());
        Assert.Equal(3, analysis.GetProperty("testIdentities").GetInt32());
        Assert.Equal(2, analysis.GetProperty("testConverted").GetInt32());
        Assert.Equal(0.5, analysis.GetProperty("controlRate").GetDouble());
        Assert.Equal(2d / 3, analysis.GetProperty("testRate").GetDouble(), 5);
        Assert.False(analysis.GetProperty("sufficientSample").GetBoolean());
        Assert.False(analysis.GetProperty("statisticallySignificant").GetBoolean());
    }

    [Fact]
    public async Task DashboardPreferencesPersistPerUserAndRejectForeignApps()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        var scope = $"{app.Id}:debug";
        var empty = await owner.Get($"/api/_dashboard/preferences?scope={scope}");
        Assert.Equal(HttpStatusCode.NoContent, empty.StatusCode);

        var saved = await owner.Http.PutAsJsonAsync("/api/_dashboard/preferences", new
        {
            scope,
            widgets = "[{\"id\":\"main-chart\",\"isDefined\":true}]",
        });
        saved.EnsureSuccessStatusCode();
        var revision = (await saved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetInt64();

        var loaded = await owner.GetJson<JsonElement>($"/api/_dashboard/preferences?scope={scope}");
        Assert.Equal(revision, loaded.GetProperty("revision").GetInt64());
        Assert.Contains("main-chart", loaded.GetProperty("widgets").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.UserB.Get($"/api/_dashboard/preferences?scope={scope}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Http.PutAsJsonAsync("/api/_dashboard/preferences", new { scope, widgets = "{}" })).StatusCode);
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
