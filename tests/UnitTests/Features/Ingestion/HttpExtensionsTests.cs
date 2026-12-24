using Xunit;
using Microsoft.Extensions.Primitives;

namespace Aptabase.UnitTests.Features.Ingestion;

public class HttpExtensionsTests
{
    [Fact]
    public void ResolveClientIpAddressUsesConnectionAddress()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.Append("Cf-Connecting-Ip", "203.0.113.1");
        context.Request.Headers.Append("X-Real-Ip", "203.0.113.2");
        context.Request.Headers.Append("X-Forwarded-For", "203.0.113.3");
        context.Request.Headers.Append("CloudFront-Viewer-Address", "203.0.113.4:443");
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.5");

        var value = context.ResolveClientIpAddress();

        Assert.Equal("203.0.113.4", value);
    }

    [Fact]
    public void ResolveClientIpAddressReturnsEmptyWithoutConnectionAddress()
    {
        var context = new DefaultHttpContext();
        var value = context.ResolveClientIpAddress();
        Assert.Equal(string.Empty, value);
    }

    [Fact]
    public void ResolveClientIpAddressHandlesBracketedIpv6WithPort()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.Append("CloudFront-Viewer-Address", "[2001:db8::4]:443");

        var value = context.ResolveClientIpAddress();

        Assert.Equal("2001:db8::4", value);
    }

    [Fact]
    public void ResolveClientIpAddressFallsBackWhenForwardedAddressIsMalformed()
    {
        var context = new DefaultHttpContext();
        context.Request.Headers.Append("CloudFront-Viewer-Address", "not-an-ip");
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse("203.0.113.5");

        var value = context.ResolveClientIpAddress();

        Assert.Equal("203.0.113.5", value);
    }
}
