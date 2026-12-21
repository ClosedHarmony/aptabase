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
    public bool Download { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string Mode { get; set; } = "user";
    [Microsoft.AspNetCore.Mvc.FromQuery(Name = "group_by")]
    public string GroupBy { get; set; } = "all";
    [Microsoft.AspNetCore.Mvc.FromQuery(Name = "audience_id")]
    public string? AudienceId { get; set; }
}

public sealed class ProductAnalysisQuery
{
    public DateTime From { get; init; }
    public DateTime To { get; init; }
    public string Mode { get; init; } = "user";
    public string GroupBy { get; init; } = "all";

    public static (ProductAnalysisQuery? Query, string? Error) Parse(ProductAnalysisRequest request)
    {
        if (request.From is null || request.To is null) return (null, "from and to are required.");
        var to = request.To.Value.ToUniversalTime();
        var from = request.From.Value.ToUniversalTime();
        if (from.Year < 1970 || to > DateTime.UtcNow.Date.AddDays(1)) return (null, "Unsupported date range.");
        if (from >= to) return (null, "from must be before to.");
        if ((to - from).TotalDays > 365) return (null, "The analysis window cannot exceed 365 days.");
        if (request.Mode is not ("user" or "session")) return (null, "mode must be user or session.");
        if (request.GroupBy is not ("all" or "platform" or "app_version" or "country" or "channel" or "audience")) return (null, "group_by is not supported.");
        if ((request.GroupBy == "audience") != !string.IsNullOrWhiteSpace(request.AudienceId)) return (null, "Supply audience_id only for audience grouping.");
        return (new ProductAnalysisQuery { From = from, To = to, Mode = request.Mode, GroupBy = request.GroupBy }, null);
    }
}
