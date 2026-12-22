using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Aptabase.Data;
using Aptabase.IntegrationTests.Clients;
using ClickHouse.Client.ADO;
using Dapper;
using FluentMigrator.Runner;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Aptabase.IntegrationTests;

[Collection("Integration Tests")]
public class FeatureFlagTests(IntegrationTestsFixture fixture)
{
    private static readonly Func<JsonElement, string> Text = element => element.GetString()!;

    private static HttpRequestMessage Request(HttpMethod method, string path, string appKey, object? identity)
    {
        // Each request gets its own address so the per-IP limiter does not hide the flag behavior.
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add("App-Key", appKey);
        request.Headers.Add("CloudFront-Viewer-Address", $"{Random.Shared.Next(1, 255)}.{Random.Shared.Next(0, 255)}.{Random.Shared.Next(0, 255)}.{Random.Shared.Next(1, 255)}");
        if (identity is not null) request.Content = JsonContent.Create(identity);
        return request;
    }

    private static async Task<JsonElement> Flags(HttpClient client, string path, string appKey, object? identity, HttpMethod? method = null)
    {
        using var request = Request(method ?? HttpMethod.Post, path, appKey, identity);
        var response = await client.SendAsync(request);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode} {request.Method} {path}: {await response.Content.ReadAsStringAsync()}");
        Assert.True(response.Headers.CacheControl?.NoStore);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private static Dictionary<string, string> Values(JsonElement flags)
        => flags.EnumerateArray().ToDictionary(f => Text(f.GetProperty("key")), f => Text(f.GetProperty("value")));

    [Fact]
    public async Task AudienceValuesOverrideDefaultsOnlyForMembersAndFollowTheirAudience()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        var foreign = await fixture.UserB.CreateApp(Guid.NewGuid().ToString());
        var anonymous = fixture.CreateClient();
        async Task<JsonElement> Create(string key, string value, string? audience = null, string? appId = null)
        {
            var response = await owner.Post("/api/_flags", new { appId = appId ?? app.Id, key, value, environment = "production", audienceId = audience });
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        Task<JsonElement> Deliver(object? identity, string path = "/api/v0/feature-flags", HttpMethod? method = null)
            => Flags(anonymous, path, app.AppKey, identity, method);

        await Create("theme", "light");
        var foreignAudience = Text((await (await fixture.UserB.Post($"/api/_apps/{foreign.Id}/audiences",
            new { name = "Elsewhere", conditions = new { all = new[] { new { type = "event", name = "purchase" } } } }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id"));
        var rejected = await owner.Post("/api/_flags", new { appId = app.Id, key = "theme", value = "dark", environment = "production", audienceId = foreignAudience });
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        var outsider = await owner.Post("/api/_flags", new { appId = foreign.Id, key = "theme", value = "dark", environment = "production" });
        Assert.Equal(HttpStatusCode.NotFound, outsider.StatusCode);

        var db = fixture.GetService<ClickHouseConnection>();
        await db.ExecuteAsync($@"INSERT INTO events (app_id,timestamp,ttl,account_id,event_name)
            SELECT '{app.Id}',now(),now()+INTERVAL 1 DAY,'member','purchase'");
        var buyers = Text((await (await owner.Post($"/api/_apps/{app.Id}/audiences",
            new { name = "Buyers", conditions = new { all = new[] { new { type = "event", name = "purchase" } } } }))
            .Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id"));
        (await owner.Post($"/api/_apps/{app.Id}/audiences/{buyers}/refresh")).EnsureSuccessStatusCode();
        var dark = await Create("theme", "dark", buyers);
        Assert.Equal(buyers, dark.GetProperty("audienceId").GetString());
        await Create("perk", "gold", buyers);

        Assert.Equal(new Dictionary<string, string> { ["theme"] = "light" }, Values(await Deliver(null, method: HttpMethod.Get)));
        Assert.Equal(new Dictionary<string, string> { ["theme"] = "light" }, Values(await Deliver(new { installationId = "device-1" })));
        Assert.Equal(new Dictionary<string, string> { ["theme"] = "light" }, Values(await Deliver(new { accountId = "stranger" })));
        var member = new Dictionary<string, string> { ["theme"] = "dark", ["perk"] = "gold" };
        Assert.Equal(member, Values(await Deliver(new { accountId = "member" }, method: HttpMethod.Get)));
        Assert.Equal(member, Values(await Deliver(new { accountId = "member", installationId = "device-1" })));
        Assert.Equal(new Dictionary<string, string> { ["theme"] = "dark" },
            Values(await Deliver(new { accountId = "member" }, "/api/v0/feature-flags/theme")));
        Assert.Empty(Values(await Deliver(new { installationId = "device-1" }, "/api/v0/feature-flags/perk")));
        foreach (var identity in new object[] { new { accountId = "someone@example.test" }, new { installationId = "13800138000" }, new { accountId = "has space" } })
            Assert.Equal(HttpStatusCode.BadRequest, (await anonymous.SendAsync(Request(HttpMethod.Post, "/api/v0/feature-flags", app.AppKey, identity))).StatusCode);

        // Updating used to fail on a malformed UPDATE statement, so a flag could never be changed.
        var flagPath = "/api/_flags/" + Text(dark.GetProperty("id"));
        (await owner.Http.PutAsJsonAsync(flagPath, new { key = "theme", value = "navy", environment = "production", audienceId = buyers })).EnsureSuccessStatusCode();
        Assert.Equal("navy", Values(await Deliver(new { accountId = "member" }))["theme"]);
        (await owner.Http.PutAsJsonAsync(flagPath, new { key = "theme", value = "navy", environment = "production" })).EnsureSuccessStatusCode();
        Assert.Equal(new Dictionary<string, string> { ["theme"] = "navy", ["perk"] = "gold" }, Values(await Deliver(new { accountId = "member" })));
        Assert.Equal("navy", Values(await Deliver(new { accountId = "stranger" }))["theme"]);
        (await owner.Http.PutAsJsonAsync(flagPath, new { key = "theme", value = "navy", environment = "production", audienceId = buyers })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.NotFound, (await fixture.UserB.Http.PutAsJsonAsync(flagPath,
            new { key = "theme", value = "red", environment = "production" })).StatusCode);

        (await owner.Http.DeleteAsync($"/api/_apps/{app.Id}/audiences/{buyers}")).EnsureSuccessStatusCode();
        Assert.Equal(new Dictionary<string, string> { ["theme"] = "light" }, Values(await Deliver(new { accountId = "member" })));
        var remaining = await owner.GetJson<JsonElement[]>("/api/_flags/" + app.Id);
        Assert.Equal("light", Assert.Single(remaining).GetProperty("value").GetString());
    }

    [Fact]
    public async Task AudienceColumnRollsBackAndReappliesWithoutLosingValues()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        (await owner.Post("/api/_flags", new { appId = app.Id, key = "banner", value = "on", environment = "production" })).EnsureSuccessStatusCode();
        var connection = fixture.GetService<IDbContext>().Connection;
        async Task<bool> Column() => await connection.ExecuteScalarAsync<bool>(
            "SELECT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'feature_flags' AND column_name = 'audience_id')");
        using var scope = fixture.GetService<IServiceScopeFactory>().CreateScope();
        var runner = scope.ServiceProvider.GetRequiredService<IMigrationRunner>();

        runner.MigrateDown(0023);
        Assert.False(await Column());

        runner.MigrateUp();
        Assert.True(await Column());
        Assert.Equal("on", Values(await Flags(fixture.CreateClient(), "/api/v0/feature-flags", app.AppKey, null)).Single().Value);
    }

    [Fact]
    public async Task RuntimeAndManagementFlagReadsFilterByEnvironment()
    {
        var owner = fixture.UserA;
        var app = await owner.CreateApp(Guid.NewGuid().ToString());
        (await owner.Post("/api/_flags", new { appId = app.Id, key = "theme", value = "prod", environment = "production" })).EnsureSuccessStatusCode();
        (await owner.Post("/api/_flags", new { appId = app.Id, key = "theme", value = "stage", environment = "staging" })).EnsureSuccessStatusCode();

        var client = fixture.CreateClient();
        var production = Values(await Flags(client, "/api/v0/feature-flags", app.AppKey, new { environment = "production" }));
        var staging = Values(await Flags(client, "/api/v0/feature-flags", app.AppKey, new { environment = "staging" }));
        Assert.Equal("prod", production["theme"]);
        Assert.Equal("stage", staging["theme"]);

        var managed = await owner.GetJson<JsonElement[]>($"/api/_flags/{app.Id}?environment=staging");
        var flag = Assert.Single(managed);
        Assert.Equal("staging", flag.GetProperty("environment").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.Get($"/api/_flags/{app.Id}?environment=bad%20label")).StatusCode);
    }
}
