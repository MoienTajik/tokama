using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Feedback.Components;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Slots;

namespace Tokama.Features.Feedback;

/// <summary>What a reader says about picks. The buttons are on <c>/today</c>; this slice stores the answers and runs the script.</summary>
public sealed class FeedbackFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Services.AddScoped<FeedbackStore>();
        context.AddSlot<TodayFeedbackViewComponent>(PageSlots.TodayFeedback);
    }

    public void MapEndpoints(IEndpointRouteBuilder endpoints) => FeedbackEndpoint.Map(endpoints);
}
