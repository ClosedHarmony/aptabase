using Aptabase.Features.Stats;
using Microsoft.AspNetCore.Mvc;

namespace Aptabase.Features.ProductAnalytics;

// Authorization always uses the original app ID. Only the event store uses a suffix.
[Route("api/_apps/{appId}")]
[Route("api/_apps/{appId}/{partition:regex(^debug$)}")]
public abstract class PartitionedController : Controller
{
    protected bool DebugMode => RouteData.Values.ContainsKey("partition");
    protected string EventAppId(string appId) => StoredAppId.Resolve(appId, DebugMode ? "debug" : "release");
}
