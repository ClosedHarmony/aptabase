// Custom Exception Middleware to catch common exceptions caused by client disconnects
// Some conditions can be removed on .NET 8 because of https://github.com/dotnet/aspnetcore/pull/46330
using System.Net;
using System.Text.Encodings.Web;

public class ExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger _logger;

    public ExceptionMiddleware(RequestDelegate next, ILogger<ExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task Invoke(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (TaskCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            await WriteError(context, StatusCodes.Status408RequestTimeout, "request_cancelled", "The request was cancelled.");
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            await WriteError(context, StatusCodes.Status408RequestTimeout, "request_cancelled", "The request was cancelled.");
        }
        catch (BadHttpRequestException ex) when (context.RequestAborted.IsCancellationRequested || ex.StatusCode == (int)HttpStatusCode.RequestTimeout)
        {
            await WriteError(context, StatusCodes.Status408RequestTimeout, "request_cancelled", "The request was cancelled.");
        }
#pragma warning disable CS0618 // Type or member is obsolete
        catch (Microsoft.AspNetCore.Server.Kestrel.Core.BadHttpRequestException)
        {
            await WriteError(context, StatusCodes.Status408RequestTimeout, "request_cancelled", "The request was cancelled.");
        }
#pragma warning restore CS0618 // Type or member is obsolete
        catch (HttpRequestException ex)
        {
            var status = (int)(ex.StatusCode ?? HttpStatusCode.InternalServerError);
            await WriteError(context, status, "dependency_error", "A required service is unavailable.");

            _logger.LogError(ex, "Dependency error on {Path}", context.Request.Path.Value);
        }
        catch (Microsoft.AspNetCore.Authentication.AuthenticationFailureException)
        {
            await WriteError(context, StatusCodes.Status500InternalServerError, "authentication_error", "Authentication could not be completed.");
        }
        catch (Exception ex)
        {
            await WriteError(context, StatusCodes.Status500InternalServerError, "internal_error", "The server could not complete the request.");

            _logger.LogError(ex, "Unexpected error on {Path}", context.Request.Path.Value);
        }
    }

    private static async Task WriteError(HttpContext context, int status, string code, string message)
    {
        if (context.Response.HasStarted) return;

        context.Response.Clear();
        context.Response.StatusCode = status;
        context.Response.Headers.CacheControl = "no-store";

        var acceptsJson = context.Request.Path.StartsWithSegments("/api") ||
            context.Request.Headers.Accept.Any(value => value.Contains("application/json", StringComparison.OrdinalIgnoreCase));
        if (acceptsJson)
        {
            await context.Response.WriteAsJsonAsync(new { error = code, message, status, traceId = context.TraceIdentifier });
            return;
        }

        if (context.Request.Headers.Accept.Any(value => value.Contains("text/plain", StringComparison.OrdinalIgnoreCase)))
        {
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync(message);
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        var title = HtmlEncoder.Default.Encode(status == 408 ? "Request cancelled" : "Server error");
        var body = HtmlEncoder.Default.Encode(message);
        await context.Response.WriteAsync($"<!doctype html><html><head><meta charset=\"utf-8\"><title>{title}</title></head><body><h1>{title}</h1><p>{body}</p><p>Error {status}</p></body></html>");
    }
}
