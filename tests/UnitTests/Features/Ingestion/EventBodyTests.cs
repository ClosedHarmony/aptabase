using Xunit;
using System.Text.Json;
using Aptabase.Features.Ingestion;
using AwesomeAssertions;

namespace Aptabase.UnitTests.Features.Ingestion;

public class EventBodyTests
{
    [Fact]
    public void Past_dates_should_bot_be_changed()
    {
        var ts = DateTime.UtcNow.AddMinutes(-10);
        var body = new EventBody { Timestamp = ts };

        body.Timestamp.Should().Be(ts);
    }

    [Fact]
    public void Future_dates_should_be_normalized_to_now()
    {
        var body = new EventBody { Timestamp = DateTime.UtcNow.AddDays(5) };

        body.Timestamp.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void SplitProps_should_ignore_nonprimitive_types()
    {
        var body = new EventBody
        {
            Timestamp = DateTime.UtcNow.AddDays(5),
            Props = JsonDocument.Parse(@"{
                ""name"": ""Bob"",
                ""age"": 10,
                ""isAdult"": true,
                ""array"": [1,2,3],
                ""object"": { ""foo"": ""bar"" }
            }")
        };

        var (stringProps, numericProps) = body.SplitProps();
        stringProps.Count.Should().Be(4);
        stringProps["name"]!.GetValue<string>().Should().Be("Bob");
        stringProps["isAdult"]!.GetValue<string>().Should().Be("true");
        stringProps["array"]!.GetValue<string>().Should().Be("[Array]");
        stringProps["object"]!.GetValue<string>().Should().Be("{Object}");

        numericProps.Count.Should().Be(1);
        numericProps["age"]!.GetValue<decimal>().Should().Be(10);
    }

    [Fact]
    public void SplitProps_should_truncate_long_values()
    {
        var body = new EventBody
        {
            Timestamp = DateTime.UtcNow.AddDays(5),
            Props = JsonDocument.Parse(@"{
                ""type"": ""ERROR"",
                ""value"": ""12345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890""
            }")
        };

        var (stringProps, numericProps) = body.SplitProps();
        stringProps.Count.Should().Be(2);
        stringProps["type"]!.GetValue<string>().Should().Be("ERROR");
        stringProps["value"]!.GetValue<string>().Should().Be("123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567890123456789012345678901234567...");
    }

    [Fact]
    public void IsValid_should_reject_sensitive_properties()
    {
        var body = new EventBody
        {
            EventName = "login",
            Timestamp = DateTime.UtcNow,
            SessionId = "session",
            SystemProps = new SystemProperties { SdkVersion = "sdk" },
            Props = JsonDocument.Parse("{\"email\":\"private@example.test\"}"),
        };

        body.IsValid(new LoggerFactory().CreateLogger<EventBody>()).Item1.Should().BeFalse();
    }

    [Fact]
    public void IsValid_should_accept_the_new_event_envelope()
    {
        var body = new EventBody
        {
            EventId = "event-1",
            EventVersion = 1,
            Source = "manual",
            ConsentState = "granted",
            InstallationId = "installation-1",
            AccountId = "account-1",
            EventName = "course_view",
            Timestamp = DateTime.UtcNow,
            SessionId = "session-1",
            SystemProps = new SystemProperties { SdkVersion = "sdk", Platform = "android" },
        };

        body.IsValid(new LoggerFactory().CreateLogger<EventBody>()).Item1.Should().BeTrue();
    }

    [Fact]
    public void IsValid_should_reject_sensitive_user_properties()
    {
        var body = new EventBody
        {
            EventName = "course_view",
            Timestamp = DateTime.UtcNow,
            SessionId = "session",
            SystemProps = new SystemProperties { SdkVersion = "sdk" },
            UserProperties = JsonDocument.Parse("{\"email\":\"private@example.test\"}"),
        };

        body.IsValid(new LoggerFactory().CreateLogger<EventBody>()).Item1.Should().BeFalse();
    }
}
