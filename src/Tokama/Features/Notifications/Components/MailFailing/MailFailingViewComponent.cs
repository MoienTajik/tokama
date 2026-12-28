using Microsoft.AspNetCore.Mvc;
using Tokama.Shared.Auth;
using Tokama.Shared.Email;

namespace Tokama.Features.Notifications.Components.MailFailing;

/// <summary>One line on Today while the last email couldn't be sent: Tokama cannot email about broken email.</summary>
public sealed class MailFailingViewComponent(ICurrentUser user, MailAccounts accounts) : ViewComponent
{
    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!user.IsAuthenticated || await accounts.FindAsync(HttpContext.RequestAborted) is not { } account
            || !MailHealth.IsFailing(account))
        {
            return Content(string.Empty);
        }

        return View("/Features/Notifications/Components/MailFailing/Default.cshtml");
    }
}
