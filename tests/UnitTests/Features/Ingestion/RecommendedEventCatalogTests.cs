using Aptabase.Features.Ingestion;
using Xunit;

namespace Aptabase.UnitTests.Features.Ingestion;

public class RecommendedEventCatalogTests
{
    [Fact]
    public void ContainsTheLuotopiaRecommendedEvents()
    {
        var names = RecommendedEventCatalog.All.Select(x => x.Name).ToHashSet();

        Assert.Contains("course_view", names);
        Assert.Contains("schedule_view", names);
        Assert.Contains("friend_link_share", names);
        Assert.Equal(12, names.Count);
    }

    [Fact]
    public void KeepsCustomEventsOutsideTheRecommendedVocabulary()
    {
        Assert.False(RecommendedEventCatalog.TryGet("custom_event", out _));
        Assert.True(RecommendedEventCatalog.TryGet("search", out var search));
        Assert.Contains("search_term", search.RequiredParameters);
    }
}
