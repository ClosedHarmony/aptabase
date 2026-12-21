namespace Aptabase.Features.Ingestion;

public sealed record RecommendedEventDefinition(
    string Name,
    string[] RequiredParameters,
    string[] OptionalParameters,
    int Version = 1);

/// <summary>
/// The stable event vocabulary shared by SDK documentation and product
/// analytics queries. Unknown event names remain valid custom events.
/// </summary>
public static class RecommendedEventCatalog
{
    private static readonly IReadOnlyDictionary<string, RecommendedEventDefinition> Definitions =
        new Dictionary<string, RecommendedEventDefinition>(StringComparer.Ordinal)
        {
            ["sign_up"] = Definition("sign_up", ["method"]),
            ["login"] = Definition("login", ["method"]),
            ["search"] = Definition("search", ["search_term"]),
            ["share"] = Definition("share", ["content_type", "item_id"], ["method"]),
            ["content_view"] = Definition("content_view", ["content_type", "content_id"], ["content_name"]),
            ["item_select"] = Definition("item_select", ["item_type", "item_id"], ["item_name"]),
            ["notification_open"] = Definition("notification_open", ["notification_id"], ["notification_type"]),
            ["course_view"] = Definition("course_view", ["course_id"], ["course_name"]),
            ["schedule_view"] = Definition("schedule_view", ["schedule_id"], ["schedule_type"]),
            ["review_submit"] = Definition("review_submit", ["content_id", "rating"]),
            ["friend_link_create"] = Definition("friend_link_create", ["link_type"]),
            ["friend_link_share"] = Definition("friend_link_share", ["link_type", "method"]),
        };

    public static IReadOnlyCollection<RecommendedEventDefinition> All => Definitions.Values.ToArray();

    public static bool TryGet(string eventName, out RecommendedEventDefinition definition)
        => Definitions.TryGetValue(eventName, out definition!);

    private static RecommendedEventDefinition Definition(
        string name,
        string[] required,
        string[]? optional = null)
        => new(name, required, optional ?? [], 1);
}
