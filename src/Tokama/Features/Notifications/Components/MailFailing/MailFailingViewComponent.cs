using Microsoft.AspNetCore.Mvc;
using Tokama.Shared.Email;

namespace Tokama.Features.Notifications.Components.MailFailing;

/// <summary>One line on Today while the last email couldn't be sent: Tokama cannot email about broken email.</summary>
public sealed class MailFailingViewComponent(MailAccounts accounts) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (await accounts.FindAsync(HttpContext.RequestAborted) is not { } account
            || !MailHealth.IsFailing(account))
        {
            return Content(string.Empty);
        }

        return View("/Features/Notifications/Components/MailFailing/Default.cshtml");
    }
}
