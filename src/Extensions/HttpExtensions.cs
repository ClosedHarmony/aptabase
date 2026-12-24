namespace Microsoft.AspNetCore.Http;

using System.Net;

public static class HttpContextExtensions
{
    public static string ResolveClientIpAddress(this HttpContext httpContext)
    {
        // CloudFront supplies this header from the edge connection. Keep
        // forwarded headers out of this path because clients can forge them.
        var cfViewerAddress = httpContext.Request.Headers["CloudFront-Viewer-Address"];
        if (cfViewerAddress.Count > 0)
        {
            var value = (cfViewerAddress[0] ?? string.Empty).Trim();
            if (IPAddress.TryParse(value, out var address))
                return address.ToString();

            // CloudFront normally sends address:port. Handle both IPv4:port and
            // bracketed IPv6:port without accepting malformed values downstream.
            if (value.StartsWith("["))
            {
                var closing = value.IndexOf(']');
                if (closing > 1 && IPAddress.TryParse(value[1..closing], out address))
                    return address.ToString();
            }

            var separator = value.LastIndexOf(':');
            if (separator > 0 && int.TryParse(value[(separator + 1)..], out _) &&
                IPAddress.TryParse(value[..separator], out address))
                return address.ToString();
        }

        return httpContext.Connection.RemoteIpAddress?.ToString() ?? "";
    }

    public static async Task EnsureSuccessWithLog(this HttpResponseMessage response, ILogger logger)
    {
        if (!response.IsSuccessStatusCode)
        {
            var responseBody = await response.Content.ReadAsStringAsync();
            logger.LogError("Request failed with {StatusCode} with body {ResponseBody}", response.StatusCode, responseBody);
            response.EnsureSuccessStatusCode();
        }
    }
}
