using Microsoft.Extensions.DependencyInjection;
using Tokama.Shared.Hosting;
using Tokama.Shared.Scheduling;
using Tokama.Shared.Web.Components.Nav;

namespace Tokama.Features.Schedules;

/// <summary>
/// The first schedule and the schedule page: a reader's time zone, days and times, and the next time a digest is due. Schedules owns the
/// <c>schedules</c> table; Digests also writes some of its columns (see <c>Schedule</c>).
/// </summary>
public sealed class SchedulesFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.AddNavLink("Schedule", "/settings/schedule", 10, NavArea.Settings, "clock");
        context.Services.AddScoped<ScheduleStore>();
        context.Services.AddScoped<IFirstSchedule, FirstSchedule>();
    }
}
