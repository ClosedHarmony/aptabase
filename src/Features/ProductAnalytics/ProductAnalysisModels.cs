using System.ComponentModel.DataAnnotations;

namespace Aptabase.Features.ProductAnalytics;

public sealed class CreateConversionRequest
{
    [Required, StringLength(80, MinimumLength = 1)] public string Name { get; set; } = "";
    [Required, StringLength(60)] public string EventName { get; set; } = "";
}

public sealed class CreateFunnelRequest
{
    [Required, StringLength(80, MinimumLength = 1)] public string Name { get; set; } = "";
    [Required, MinLength(2), MaxLength(10)] public List<string> Steps { get; set; } = [];
}

public sealed class ProductDefinition
{
    public string Id { get; set; } = "";
    public string AppId { get; set; } = "";
    public string Name { get; set; } = "";
    public string EventName { get; set; } = "";
    public List<string> Steps { get; set; } = [];
    public DateTime CreatedAt { get; set; }
}

public sealed class ProductAnalysisRequest
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string Mode { get; set; } = "user";
    public string GroupBy { get; set; } = "all";
}

public sealed class ProductAnalysisQuery
{
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public string Mode { get; init; } = "user";
    public string GroupBy { get; init; } = "all";
    public string GroupColumn => GroupBy switch
    {
        "platform" => "platform",
        "app_version" => "app_version",
        "country" => "country_code",
        _ => "'all'",
    };

    public static (ProductAnalysisQuery? Query, string? Error) Parse(ProductAnalysisRequest request)
    {
        var to = request.To?.ToUniversalTime() ?? DateTime.UtcNow;
        var from = request.From?.ToUniversalTime() ?? to.AddDays(-30);
        if (from >= to) return (null, "from must be before to.");
        if ((to - from).TotalDays > 365) return (null, "The analysis window cannot exceed 365 days.");
        if (request.Mode is not ("user" or "session")) return (null, "mode must be user or session.");
        if (request.GroupBy is not ("all" or "platform" or "app_version" or "country")) return (null, "group_by is not supported.");
        return (new ProductAnalysisQuery { From = from, To = to, Mode = request.Mode, GroupBy = request.GroupBy }, null);
    }
}
