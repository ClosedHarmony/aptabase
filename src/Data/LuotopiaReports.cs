using System.Text.Json;

namespace Aptabase.Data;

internal static class LuotopiaReports
{
    // Preserve existing definitions when upgrading or reapplying migration 25.
    internal const string Insert = """
        INSERT INTO product_conversions_by_mode (id, app_id, is_debug, name, event_name)
        SELECT @conversion, @appId, @debug, @name, @goal WHERE NOT EXISTS
        (SELECT 1 FROM product_conversions_by_mode WHERE app_id=@appId AND is_debug=@debug AND event_name=@goal);
        INSERT INTO product_funnels_by_mode (id, app_id, is_debug, name, steps)
        SELECT @funnel, @appId, @debug, @journey, @steps WHERE NOT EXISTS
        (SELECT 1 FROM product_funnels_by_mode WHERE app_id=@appId AND is_debug=@debug AND steps=@steps);
        INSERT INTO product_audiences_by_mode (id, app_id, is_debug, name, description, conditions, window_days)
        SELECT @audience, @appId, @debug, @segment, '', @conditions, 30 WHERE NOT EXISTS
        (SELECT 1 FROM product_audiences_by_mode WHERE app_id=@appId AND is_debug=@debug AND name=@segment);
        """;

    internal static IEnumerable<object> Parameters(string appId)
    {
        foreach (var (debug, name, journey, segment, start, goal) in new[]
        {
            (false, "Review submitted", "Course view to review", "Course viewers", "course_view", "review_submit"),
            (false, "Friend link shared", "Friend link creation to share", "Friend link creators", "friend_link_create", "friend_link_share"),
            (true, "Screen viewed", "Launch to screen", "App launches", "app_open", "screen_view"),
            (true, "App resumed", "Background to foreground", "Background sessions", "app_background", "app_foreground"),
        })
            yield return new {
                appId, debug, name, journey, segment, goal,
                conversion = NanoId.New(), funnel = NanoId.New(), audience = NanoId.New(),
                steps = JsonSerializer.Serialize(new[] { start, goal }),
                conditions = JsonSerializer.Serialize(new { All = new[] { new { Type = "event", Name = start } } })
            };
    }
}
