using Microsoft.Extensions.DependencyInjection;
using Tokama.Features.Notifications.Components.MailFailing;
using Tokama.Shared.Email;
using Tokama.Shared.Hosting;
using Tokama.Shared.Web.Components.Nav;
using Tokama.Shared.Web.Slots;

namespace Tokama.Features.Notifications;

/// <summary>
/// Email notifications: the choice on <c>/settings/notifications</c> and the worker that sends the emails.
/// Notifications owns the <c>notifications</c>, <c>notification_settings</c> and <c>mail_account</c> tables.
/// </summary>
public sealed class NotificationsFeature : IFeature
{
    public void AddServices(FeatureContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        context.AddNavLink("Email", "/settings/notifications", 30, NavArea.Settings, "mail");
        context.Services.AddScoped<NotificationSettingsStore>();

        context.Services.AddEmail();
        context.Services.AddScoped<MailAccountStore>();
        context.AddSlot<MailFailingViewComponent>(PageSlots.TodayNotice);
        context.Services.AddScoped<NotificationStore>();
        context.Services.AddScoped<NotificationRunner>();
        context.AddWorker<NotificationWorker>();
    }
}
