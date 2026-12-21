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
