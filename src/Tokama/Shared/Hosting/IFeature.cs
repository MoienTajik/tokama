using Microsoft.AspNetCore.Routing;

namespace Tokama.Shared.Hosting;

/// <summary>
/// The one contract of a feature slice. A slice <c>Tokama.Features.&lt;Name&gt;</c> has exactly one
/// <c>&lt;Name&gt;Feature</c>; <c>Program</c> lists the features the app runs.
/// </summary>
public interface IFeature
{
    void AddServices(FeatureContext context);

    void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
    }
}
