using System.ComponentModel.DataAnnotations;
namespace Aptabase.Features.Audiences;

public sealed class AudienceConditionLeaf
{
    [Required, StringLength(20)]
    public string Type { get; set; } = "";

    [StringLength(60)]
    public string? Name { get; set; }

    [StringLength(40)]
    public string? Key { get; set; }

    [StringLength(180)]
    public string? Value { get; set; }
}

public sealed class AudienceConditions
{
    public List<AudienceConditionLeaf> All { get; set; } = [];
    public List<AudienceConditionLeaf> Any { get; set; } = [];
    public List<AudienceConditionLeaf> None { get; set; } = [];
}

public sealed class CreateAudienceRequest
{
    [Required, StringLength(80, MinimumLength = 1)]
    public string Name { get; set; } = "";

    [StringLength(500)]
    public string Description { get; set; } = "";

    [Range(1, 365)]
    public int WindowDays { get; set; } = 30;

    [Required]
    public AudienceConditions Conditions { get; set; } = new();
}

public sealed class ProductAudience
{
    public string Id { get; set; } = "";
    public string AppId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Description { get; set; } = "";
    public AudienceConditions Conditions { get; set; } = new();
    public int WindowDays { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
}

public class AudienceMember
{
    public string UserId { get; set; } = "";
    public DateTime EnteredAt { get; set; }
    public DateTime LastSeen { get; set; }
    public DateTime? ExitedAt { get; set; }
    public bool Active { get; set; } = true;
    public ulong Events { get; set; }
    public ulong Sessions { get; set; }
}

public static class AudienceConditionValidator
{
    public static (bool Valid, string Error) Validate(AudienceConditions? conditions)
    {
        if (conditions is null)
            return (false, "conditions is required.");

        foreach (var group in new[] { conditions.All, conditions.Any, conditions.None })
        {
            if (group is null || group.Any(x => x is null))
                return (false, "Condition groups and entries cannot be null.");
            if (group.Count > 10)
                return (false, "Each condition group may contain at most 10 conditions.");

            if (group.Count(x => x.Type == "user_property") > 1)
                return (false, "Each condition group may contain at most one user property condition.");

            foreach (var leaf in group)
            {
                if (leaf.Type is "event")
                {
                    if (string.IsNullOrWhiteSpace(leaf.Name) || !IsIdentifier(leaf.Name, 60))
                        return (false, "Event conditions require a safe event name.");
                }
                else if (leaf.Type is "user_property")
                {
                    if (string.IsNullOrWhiteSpace(leaf.Key) || !IsIdentifier(leaf.Key, 40)
                        || leaf.Value is null || leaf.Value.Length > 180)
                        return (false, "User property conditions require a safe key and value.");
                    if (IsSensitiveKey(leaf.Key))
                        return (false, "Sensitive user properties cannot be used in audiences.");
                }
                else
                    return (false, "Condition type must be event or user_property.");
            }
        }

        if (conditions.All.Count == 0 && conditions.Any.Count == 0 && conditions.None.Count == 0)
            return (false, "At least one condition is required.");

        return (true, "");
    }

    private static bool IsIdentifier(string value, int maxLength)
        => value.Length <= maxLength && value.All(c => char.IsLetterOrDigit(c) || c is '-' or '_' or '.' or ':');

    private static bool IsSensitiveKey(string key)
        => key.Contains("password", StringComparison.OrdinalIgnoreCase)
        || key.Contains("token", StringComparison.OrdinalIgnoreCase)
        || key.Contains("cookie", StringComparison.OrdinalIgnoreCase)
        || key.Contains("email", StringComparison.OrdinalIgnoreCase)
        || key.Contains("phone", StringComparison.OrdinalIgnoreCase)
        || key.Contains("student", StringComparison.OrdinalIgnoreCase)
        || key.Contains("username", StringComparison.OrdinalIgnoreCase);
}
