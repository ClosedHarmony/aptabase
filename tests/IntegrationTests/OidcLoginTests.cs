using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace Aptabase.IntegrationTests;

[Collection("Integration Tests")]
public class OidcLoginTests
{
    private const string Issuer = "https://issuer.example.test";

    [Theory]
    [InlineData("admin")]
    [InlineData("superadmin")]
    public async Task AdministratorCanSignInWithLuotopiaClaims(string role)
    {
        using var provider = new Provider(role);
        await using var factory = new CustomWebApplicationFactory<Program>();
        await using var host = provider.Configure(factory);
        using var client = provider.CreateClient(host);
        var callback = await provider.Login(client);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        var me = await client.GetFromJsonAsync<System.Text.Json.JsonElement>("/api/_auth/me");
        Assert.Equal(provider.Email, me.GetProperty("email").GetString());
    }

    [Theory]
    [InlineData("user", true)]
    [InlineData("", true)]
    [InlineData("admin", false)]
    public async Task IncompleteOrUnauthorizedIdentityIsDeniedWithoutServerError(string role, bool includeEmail)
    {
        using var provider = new Provider(role, includeEmail);
        await using var factory = new CustomWebApplicationFactory<Program>();
        await using var host = provider.Configure(factory);
        using var client = provider.CreateClient(host);
        var callback = await provider.Login(client);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        Assert.EndsWith("/auth?error=oauth_failed", callback.Headers.Location?.ToString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/_auth/me")).StatusCode);
    }

    private sealed class Provider(string role, bool includeEmail = true) : HttpMessageHandler
    {
        private readonly string _subject = Guid.NewGuid().ToString();
        public string Email => $"{_subject}@example.test";
        private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "test" };
        private string _nonce = "";

        public WebApplicationFactory<Program> Configure(WebApplicationFactory<Program> factory) =>
            factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
                services.Configure<OpenIdConnectOptions>("oidc", options =>
                {
                    options.BackchannelHttpHandler = this;
                    options.Configuration = new OpenIdConnectConfiguration
                    {
                        Issuer = Issuer, AuthorizationEndpoint = Issuer + "/authorize",
                        TokenEndpoint = Issuer + "/token", UserInfoEndpoint = Issuer + "/userinfo",
                        SigningKeys = { _key }
                    };
                })));

        public HttpClient CreateClient(WebApplicationFactory<Program> host)
        {
            var authority = Environment.GetEnvironmentVariable("OAUTH_OIDC_AUTHORITY");
            var clientId = Environment.GetEnvironmentVariable("OAUTH_OIDC_CLIENT_ID");
            try
            {
                Environment.SetEnvironmentVariable("OAUTH_OIDC_AUTHORITY", Issuer);
                Environment.SetEnvironmentVariable("OAUTH_OIDC_CLIENT_ID", "aptabase");
                return host.CreateClient(new WebApplicationFactoryClientOptions
                {
                    BaseAddress = new Uri("https://localhost:3000"), AllowAutoRedirect = false
                });
            }
            finally
            {
                Environment.SetEnvironmentVariable("OAUTH_OIDC_AUTHORITY", authority);
                Environment.SetEnvironmentVariable("OAUTH_OIDC_CLIENT_ID", clientId);
            }
        }

        public async Task<HttpResponseMessage> Login(HttpClient client)
        {
            var challenge = await client.GetAsync("/api/_auth/oidc");
            Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
            var query = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query);
            _nonce = query["nonce"].ToString();
            return await client.GetAsync(QueryHelpers.AddQueryString("/api/_auth/oidc/callback?code=test", "state", query["state"].ToString()));
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var profile = new Dictionary<string, object> { ["sub"] = _subject, ["email"] = Email, ["name"] = "Test User", ["role"] = role };
            if (!includeEmail) profile.Remove("email");
            if (request.RequestUri!.AbsolutePath == "/userinfo")
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(profile) });
            profile["nonce"] = _nonce;
            var token = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer, Audience = "aptabase", Claims = profile,
                SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256)
            });
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new { id_token = token, access_token = "test", token_type = "Bearer" })
            });
        }
    }
}
