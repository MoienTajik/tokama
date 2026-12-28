using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Auth;
using Tokama.Shared.Data;
using Tokama.Shared.Web;

namespace Tokama.Features.Auth.Account;

/// <summary>
/// The account page: a new password, which ends every other session, and signing out. A wrong current password costs a
/// try, as on sign-in, so that a stolen session cannot guess it without limit.
/// </summary>
[RequestSizeLimit(Password.MaximumBodyBytes)]
public sealed class IndexModel(
    TokamaDbContext db,
    IPasswordHasher<Shared.Data.Entities.Account> hasher,
    SignInTries tries,
    KnownBrowserCookie knownBrowser,
    ICurrentUser user,
    ILogger<IndexModel> logger) : PageModel
{
    private const string _changedFlag = "account.password-changed";

    // Properties, not handler parameters: Razor Pages writes a handler's arguments to the log at Trace. From the form
    // only: an address is logged and kept.
    [BindProperty]
    [FromForm(Name = "current")]
    public string? PostedCurrent { get; set; }

    [BindProperty]
    [FromForm(Name = "new")]
    public string? PostedNew { get; set; }

    public bool Changed { get; private set; }

    public string? CurrentError { get; private set; }

    public string? NewError { get; private set; }

    /// <summary>The password would cross the network unencrypted.</summary>
    public bool PlainHttp => RequestScheme.CrossesNetworkInClear(Request);

    public void OnGet() => Changed = TempData[_changedFlag] is true;

    public async Task<IActionResult> OnPostAsync(CancellationToken ct)
    {
        // Before a try is taken: a new password that is too short guesses nothing.
        if (!Password.IsLongEnough(PostedNew))
        {
            NewError = "That’s too short. Use 12 characters or more.";
            return Page();
        }

        var known = knownBrowser.Read(HttpContext);

        // Before the current password is looked at: see SignInTries.
        if (tries.Take(known, ClientAddress.PartitionKey(HttpContext.Connection.RemoteIpAddress), out var wait) is not { } taken)
        {
            var minutes = (int)Math.Ceiling(wait.TotalMinutes);
            CurrentError = $"Too many wrong tries. Try again in {minutes} {(minutes == 1 ? "minute" : "minutes")}.";
            Response.Headers.RetryAfter = Math.Ceiling(wait.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return Page();
        }

        var userId = user.UserId;
        var account = new Shared.Data.Entities.Account();
        var hash = await db.Accounts.Select(a => a.PasswordHash).SingleAsync(ct);
        if (hash is null || hasher.VerifyHashedPassword(account, hash, PostedCurrent ?? "") == PasswordVerificationResult.Failed)
        {
            return Refuse();
        }

        tries.GiveBack(taken);

        // Only over the hash that was checked. When it is gone, what was typed is no longer the current password.
        if (await PasswordChange.ReplaceAsync(db, hash, hasher.HashPassword(account, PostedNew!), ct) is not { } stamp)
        {
            return Refuse();
        }

        AuthLog.PasswordChanged(logger, userId);
        await Session.SignInAsync(HttpContext, knownBrowser, userId, stamp);
        TempData[_changedFlag] = true;
        return LocalRedirect("/settings/account");
    }

    private PageResult Refuse()
    {
        AuthLog.PasswordChangeRefused(logger);
        CurrentError = "That isn’t your current password.";
        return Page();
    }
}
