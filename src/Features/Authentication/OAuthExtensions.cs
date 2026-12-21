using Aptabase.Features;
using Aptabase.Features.Authentication;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using System.Security.Claims;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Microsoft.AspNetCore.Authentication;

public static class OAuthExtensions
{
    public class GitHubUser
    {
        [JsonPropertyName("id")]
        public long Id { get; set; }
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";
        [JsonPropertyName("login")]
        public string Login { get; set; } = "";
        [JsonPropertyName("email")]
        public string Email { get; set; } = "";
    }
    
    public class GitHubEmail
    {
        [JsonPropertyName("email")]
        public string Email { get; set; } = "";
        [JsonPropertyName("primary")]
        public bool Primary { get; set; }
        [JsonPropertyName("verified")]
        public bool Verified { get; set; }
    }

    public class GoogleUser
    {
        [JsonPropertyName("sub")]
        public string Id { get; set; } = "";
        [JsonPropertyName("name")]
        public string Name { get; set; } = "";
        [JsonPropertyName("email")]
        public string Email { get; set; } = "";
        [JsonPropertyName("email_verified")]
        public bool EmailVerified { get; set; }
    }

    public static AuthenticationBuilder AddGitHub(this AuthenticationBuilder builder, EnvSettings env)
    {
        if (string.IsNullOrWhiteSpace(env.OAuthGitHubClientId))
            return builder;

        return builder.AddOAuth("github", o =>
        {
            o.ClientId = env.OAuthGitHubClientId;
            o.ClientSecret = env.OAuthGitHubClientSecret;
            o.CallbackPath = new PathString("/api/_auth/github/callback");
            o.Scope.Add("read:user");
            o.Scope.Add("user:email");
            o.CorrelationCookie.SameSite = env.IsDevelopment ? SameSiteMode.Unspecified : SameSiteMode.None;
            o.CorrelationCookie.HttpOnly = true;
            o.CorrelationCookie.IsEssential = true;
            o.CorrelationCookie.SecurePolicy = env.IsDevelopment
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            o.AuthorizationEndpoint = "https://github.com/login/oauth/authorize";
            o.TokenEndpoint = "https://github.com/login/oauth/access_token";
            o.UserInformationEndpoint = "https://api.github.com/user";
            o.ClaimActions.MapJsonKey("id", "id");
            o.ClaimActions.MapJsonKey("name", "name");
            o.ClaimActions.MapJsonKey("email", "email");
            o.Events = new OAuthEvents
            {
                OnAccessDenied = context =>
                {
                    context.HandleResponse();
                    context.HttpContext.Response.Redirect($"{env.SelfBaseUrl}/auth");
                    return Task.CompletedTask;
                },
                OnCreatingTicket = async context =>
                {
                    var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<OAuthHandler<OAuthOptions>>>();

                    try
                    {
                        var ghUser = await MakeOAuthRequest<GitHubUser>(context, context.Options.UserInformationEndpoint) ?? throw new Exception("Failed to retrieve GitHub user information.");
                        if (string.IsNullOrWhiteSpace(ghUser.Name))
                            ghUser.Name = ghUser.Login;

                        if (string.IsNullOrWhiteSpace(ghUser.Email))
                            ghUser.Email = await GetGitHubPreferredEmail(context);

                        if (string.IsNullOrWhiteSpace(ghUser.Email))
                            throw new Exception("Could not find a verified email, can't login with GitHub.");

                        var authService = context.HttpContext.RequestServices.GetRequiredService<IAuthService>();
                        var user = await authService.FindOrCreateAccountWithOAuthAsync(ghUser.Name, ghUser.Email, "github", ghUser.Id.ToString(), context.HttpContext.RequestAborted);
                        context.RunClaimActions(JsonSerializer.SerializeToElement(new { id = user.Id, name = user.Name, email = user.Email }));
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Failed to create OAuth ticket for Google user");
                        throw;
                    }
                },
                OnRemoteFailure = context =>
                {
                    var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<OAuthHandler<OAuthOptions>>>();

                    logger.LogError("OAuth Remote Failure: {message}", context.Failure?.Message);
                    context.Response.Redirect($"{env.SelfBaseUrl}/auth?error=oauth_failed");
                    context.HandleResponse();
                    return Task.CompletedTask;
                }
            };
        });
    }

    public static AuthenticationBuilder AddGoogle(this AuthenticationBuilder builder, EnvSettings env)
    {
        if (string.IsNullOrWhiteSpace(env.OAuthGoogleClientId))
            return builder;

        return builder.AddOAuth("google", o =>
        {
            o.ClientId = env.OAuthGoogleClientId;
            o.ClientSecret = env.OAuthGoogleClientSecret;
            o.Scope.Add("openid");
            o.Scope.Add("profile");
            o.Scope.Add("email");
            o.CallbackPath = new PathString("/api/_auth/google/callback");
            o.CorrelationCookie.SameSite = env.IsDevelopment ? SameSiteMode.Unspecified : SameSiteMode.None;
            o.CorrelationCookie.HttpOnly = true;
            o.CorrelationCookie.IsEssential = true;
            o.CorrelationCookie.SecurePolicy = env.IsDevelopment
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            o.AuthorizationEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
            o.TokenEndpoint = "https://oauth2.googleapis.com/token";
            o.UserInformationEndpoint = "https://www.googleapis.com/oauth2/v3/userinfo";
            o.ClaimActions.MapJsonKey("id", "id");
            o.ClaimActions.MapJsonKey("name", "name");
            o.ClaimActions.MapJsonKey("email", "email");
            o.Events = new OAuthEvents
            {
                OnAccessDenied = context =>
                {
                    context.HandleResponse();
                    context.HttpContext.Response.Redirect($"{env.SelfBaseUrl}/auth");
                    return Task.CompletedTask;
                },
                OnCreatingTicket = async context =>
                {
                    var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<OAuthHandler<OAuthOptions>>>();

                    try
                    {
                        var googleUser = await MakeOAuthRequest<GoogleUser>(context, context.Options.UserInformationEndpoint) ?? throw new Exception("Failed to retrieve Google user information.");
                        if (!googleUser.EmailVerified)
                            throw new Exception("Email not verified, can't login with Google.");

                        var authService = context.HttpContext.RequestServices.GetRequiredService<IAuthService>();
                        var user = await authService.FindOrCreateAccountWithOAuthAsync(googleUser.Name, googleUser.Email, "google", googleUser.Id, context.HttpContext.RequestAborted);
                        context.RunClaimActions(JsonSerializer.SerializeToElement(new { id = user.Id, name = user.Name, email = user.Email }));
                    }
                    catch (Exception ex)
                    {
                        logger.LogError(ex, "Failed to create OAuth ticket for Google user");
                        throw;
                    }
                },
                OnRemoteFailure = context =>
                {
                    var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<OAuthHandler<OAuthOptions>>>();

                    logger.LogError("OAuth Remote Failure: {message}", context.Failure?.Message);
                    context.Response.Redirect($"{env.SelfBaseUrl}/auth?error=oauth_failed");
                    context.HandleResponse();
                    return Task.CompletedTask;
                }
            };
        });
    }

    public static AuthenticationBuilder AddOidc(this AuthenticationBuilder builder, EnvSettings env)
    {
        if (string.IsNullOrWhiteSpace(env.OAuthOidcAuthority) || string.IsNullOrWhiteSpace(env.OAuthOidcClientId))
            return builder;

        return builder.AddOpenIdConnect("oidc", o =>
        {
            o.Authority = env.OAuthOidcAuthority;
            // Read the OIDC claim names as issued. The default inbound map
            // renames sub to ClaimTypes.NameIdentifier before TicketReceived.
            o.MapInboundClaims = false;
            o.ClientId = env.OAuthOidcClientId;
            o.ClientSecret = env.OAuthOidcClientSecret;
            o.ResponseType = "code";
            o.CallbackPath = new PathString("/api/_auth/oidc/callback");
            o.SignInScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            o.SaveTokens = false;
            o.GetClaimsFromUserInfoEndpoint = true;
            o.Scope.Clear();
            foreach (var scope in env.OAuthOidcScopes.Count == 0 ? ["openid", "profile", "email"] : env.OAuthOidcScopes)
                o.Scope.Add(scope);
            o.CorrelationCookie.SameSite = env.IsDevelopment ? SameSiteMode.Unspecified : SameSiteMode.None;
            o.CorrelationCookie.HttpOnly = true;
            o.CorrelationCookie.IsEssential = true;
            o.CorrelationCookie.SecurePolicy = env.IsDevelopment
                ? CookieSecurePolicy.SameAsRequest
                : CookieSecurePolicy.Always;
            o.Events = new OpenIdConnectEvents
            {
                OnAccessDenied = context =>
                {
                    context.HandleResponse();
                    context.Response.Redirect($"{env.SelfBaseUrl}/auth");
                    return Task.CompletedTask;
                },
                OnTicketReceived = async context =>
                {
                    var principal = context.Principal;
                    var subject = principal?.FindFirstValue("sub");
                    var email = principal?.FindFirstValue("email");
                    var role = principal?.FindFirstValue("role");
                    if (principal is null || string.IsNullOrWhiteSpace(subject) || string.IsNullOrWhiteSpace(email)
                        || role is not ("admin" or "superadmin"))
                    {
                        var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<OpenIdConnectHandler>>();
                        logger.LogWarning("OIDC sign-in rejected. Subject present {SubjectPresent}, email present {EmailPresent}, authorized role {RoleAllowed}",
                            !string.IsNullOrWhiteSpace(subject), !string.IsNullOrWhiteSpace(email), role is "admin" or "superadmin");
                        context.HandleResponse();
                        context.Response.Redirect($"{env.SelfBaseUrl}/auth?error=oauth_failed");
                        return;
                    }

                    var name = principal.FindFirstValue(ClaimTypes.Name)
                        ?? principal.FindFirstValue("name")
                        ?? email;
                    var authService = context.HttpContext.RequestServices.GetRequiredService<IAuthService>();
                    var user = await authService.FindOrCreateAccountWithOAuthAsync(
                        name, email, "oidc", subject, context.HttpContext.RequestAborted);
                    var identity = new ClaimsIdentity(CookieAuthenticationDefaults.AuthenticationScheme);
                    identity.AddClaim(new Claim("id", user.Id.ToString()));
                    identity.AddClaim(new Claim("name", user.Name));
                    identity.AddClaim(new Claim("email", user.Email));
                    identity.AddClaim(new Claim("aptabase_role", role));
                    context.Principal = new ClaimsPrincipal(identity);
                },
                OnRemoteFailure = context =>
                {
                    var logger = context.HttpContext.RequestServices.GetRequiredService<ILogger<OpenIdConnectHandler>>();
                    logger.LogError(context.Failure, "OIDC remote authentication failed");
                    context.Response.Redirect($"{env.SelfBaseUrl}/auth?error=oauth_failed");
                    context.HandleResponse();
                    return Task.CompletedTask;
                }
            };
        });
    }

    private static async Task<T?> MakeOAuthRequest<T>(OAuthCreatingTicketContext context, string endpoint)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", context.AccessToken);
        using var response = await context.Backchannel.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, context.HttpContext.RequestAborted);

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>();
    }

    private static async Task<string> GetGitHubPreferredEmail(OAuthCreatingTicketContext context)
    {
        var emails = await MakeOAuthRequest<GitHubEmail[]>(context, "https://api.github.com/user/emails");
        return emails?.Where(e => e.Verified).OrderBy(e => e.Primary ? 0 : 1).FirstOrDefault()?.Email ?? "";
    }

}
