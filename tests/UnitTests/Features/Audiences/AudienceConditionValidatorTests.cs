using Aptabase.Features.Audiences;
using Xunit;

namespace Aptabase.UnitTests.Features.Audiences;

public class AudienceConditionValidatorTests
{
    [Fact]
    public void AcceptsAndOrNotGroups()
    {
        var result = Invoke(new AudienceConditions
        {
            All = [new() { Type = "event", Name = "course_view" }],
            Any = [new() { Type = "event", Name = "schedule_view" }],
            None = [new() { Type = "event", Name = "logout" }],
        });

        Assert.True(result.Valid);
    }

    [Fact]
    public void RejectsSensitivePropertiesAndUnboundedGroups()
    {
        var sensitive = Invoke(new AudienceConditions { All = [new() { Type = "user_property", Key = "email", Value = "x" }] });
        var tooManyProperties = Invoke(new AudienceConditions
        {
            All = [new() { Type = "user_property", Key = "role", Value = "student" }, new() { Type = "user_property", Key = "tier", Value = "free" }],
        });

        Assert.False(sensitive.Valid);
        Assert.False(tooManyProperties.Valid);
    }

    private static (bool Valid, string Error) Invoke(AudienceConditions conditions)
        => AudienceConditionValidator.Validate(conditions);
}
