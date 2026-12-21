using Aptabase.Features.ProductAnalytics;
using Xunit;

namespace Aptabase.UnitTests.Features.ProductAnalytics;

public class ProductAnalysisQueryTests
{
    [Fact]
    public void RequiresAnOrderedBoundedWindowAndKnownMode()
    {
        var invalid = ProductAnalysisQuery.Parse(new ProductAnalysisRequest
        {
            From = DateTime.UtcNow,
            To = DateTime.UtcNow.AddDays(-1),
            Mode = "device",
        });
        var valid = ProductAnalysisQuery.Parse(new ProductAnalysisRequest
        {
            From = DateTime.UtcNow.AddDays(-7),
            To = DateTime.UtcNow,
            Mode = "session",
            GroupBy = "platform",
        });

        Assert.Null(invalid.Query);
        Assert.NotNull(invalid.Error);
        Assert.NotNull(valid.Query);
        Assert.Null(valid.Error);
        Assert.Equal("platform", valid.Query!.GroupBy);
    }

    [Fact]
    public void RejectsWindowsLongerThanOneYear()
    {
        var result = ProductAnalysisQuery.Parse(new ProductAnalysisRequest
        {
            From = DateTime.UtcNow.AddDays(-366),
            To = DateTime.UtcNow,
        });

        Assert.Null(result.Query);
        Assert.Contains("365", result.Error);
    }
}
