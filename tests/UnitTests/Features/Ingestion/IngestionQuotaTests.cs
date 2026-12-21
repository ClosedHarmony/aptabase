using Aptabase.Features.Ingestion;
using Xunit;

namespace Aptabase.UnitTests.Features.Ingestion;

public class IngestionQuotaTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static readonly TrackingEvent Event = new() { EventName = "open", SessionId = "s", StringProps = "{}", NumericProps = "{}", UserProperties = "{}" };

    [Fact]
    public void SessionBudgetSpansAddressesAndResetsNextMinute()
    {
        var clock = new Clock();
        var quota = new IngestionQuota(clock);
        Assert.True(quota.Admit("app", "address", Enumerable.Repeat(Event, 300).ToArray()));
        Assert.False(quota.Admit("app", "other", [Event]));
        Assert.True(quota.Admit("another", "other", [Event]));
        clock.Now = clock.Now.AddMinutes(1);
        Assert.True(quota.Admit("app", "other", [Event]));
    }

    [Fact]
    public void AppAndAddressShareBudgetsAcrossSessions()
    {
        var quota = new IngestionQuota(new Clock());
        var batch = Enumerable.Range(0, 1500).Select(i => Event with { SessionId = i.ToString() }).ToArray();
        Assert.True(quota.Admit("app", "a", batch));
        Assert.False(quota.Admit("other", "a", [Event]));
        Assert.True(quota.Admit("app", "b", batch));
        Assert.True(quota.Admit("app", "c", batch));
        Assert.True(quota.Admit("app", "d", batch));
        Assert.False(quota.Admit("app", "e", [Event]));
        Assert.True(quota.Admit("other", "e", [Event]));
    }

    [Fact]
    public void NewKeysConsumeVocabularyButRepeatedKeysRemainAvailable()
    {
        var quota = new IngestionQuota(new Clock());
        var batch = Enumerable.Range(0, 499).Select(i => Event with { SessionId = i.ToString(), StringProps = $"{{\"key{i}\":1}}" }).ToArray();
        Assert.True(quota.Admit("app", "a", batch));
        Assert.False(quota.Admit("app", "a", [Event with { EventName = "another" }]));
        Assert.True(quota.Admit("app", "a", [Event]));
    }
}
