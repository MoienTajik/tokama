using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Tokama.Shared.Auth;
using Tokama.Shared.Data;
using Tokama.Shared.Web;

namespace Tokama.Features.Auth;

[AllowAnonymous]
[RequestSizeLimit(Password.MaximumBodyBytes)]
[StartPageForTheSignedIn]
public sealed class SignInModel(
    TokamaDbContext db,
    IPasswordHasher<Shared.Data.Entities.Account> hasher,
    SignInTries tries,
    KnownBrowserCookie knownBrowser,
    TimeProvider clock,
    ILogger<SignInModel> logger) : PageModel
{
    // A property, not a handler parameter: Razor Pages writes a handler's arguments to the log at Trace. From the
    // form only: an address is logged and kept.
    [BindProperty]
    [FromForm(Name = "password")]
    public string? PostedPassword { get; set; }

    /// <summary>That the reader signed out, or null. Unknown codes show nothing, and no input is echoed.</summary>
    public string? Message { get; private set; }

    public string? Error { get; private set; }

    /// <summary>Set while no try is left: the whole minutes until one is.</summary>
    public int? PausedMinutes { get; private set; }

    /// <summary>A post was refused by the pause: its notice takes the focus.</summary>
    public bool Refused { get; private set; }

    /// <summary>This page again, with the return path.</summary>
    public string Again { get; private set; } = "/signin";

    public async Task<IActionResult> OnGetAsync(string? notice, string? returnUrl, CancellationToken ct)
    {
        if (User.Identity?.IsAuthenticated == true)
        {
            return LocalRedirect(ReturnPath.AfterSignIn);
        }

        if (!await db.Accounts.AnyAsync(a => a.PasswordHash != null, ct))
        {
            return LocalRedirect("/setup");
        }

        Message = notice switch
        {
            "signedout" => "You’re signed out.",
            "signedout-all" => "You’re signed out everywhere.",
            _ => null,
        };
        ShowPause(tries.Wait(knownBrowser.Read(HttpContext), Address), returnUrl);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync(string? returnUrl, CancellationToken ct)
    {
        var known = knownBrowser.Read(HttpContext);

        // Before the password is looked at: see SignInTries.
        if (tries.Take(known, Address, out var wait) is not { } taken)
        {
            ShowPause(wait, returnUrl);
            Refused = true;
            Response.Headers.RetryAfter = Math.Ceiling(wait.TotalSeconds).ToString(CultureInfo.InvariantCulture);
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return Page();
        }

        // One read: the session gets the stamp of the password that was checked, so that a change or a reset that runs
        // at the same moment ends it too.
        var row = await db.Accounts
            .Select(a => new
            {
                a.PasswordHash,
                a.SessionStamp,
                UserId = db.Users.OrderBy(u => u.Id).Select(u => (long?)u.Id).FirstOrDefault(),
            })
            .SingleAsync(ct);
        if (row.PasswordHash is not { } hash || row.SessionStamp is not { } stamp || row.UserId is not { } userId)
        {
            tries.GiveBack(taken);
            return LocalRedirect("/setup");
        }

        var account = new Shared.Data.Entities.Account();
        var result = hasher.VerifyHashedPassword(account, hash, PostedPassword ?? "");
        if (result == PasswordVerificationResult.Failed)
        {
            AuthLog.PasswordRefused(logger);
            Error = "That isn’t the password.";
            return Page();
        }

        tries.GiveBack(taken);
        if (result == PasswordVerificationResult.SuccessRehashNeeded)
        {
            var newHash = hasher.HashPassword(account, PostedPassword!);

            // Only over the hash that was checked, so that it cannot undo a change or a reset.
            await db.Accounts.Where(a => a.PasswordHash == hash)
                .ExecuteUpdateAsync(set => set.SetProperty(a => a.PasswordHash, newHash), ct);
        }

        var now = clock.GetUtcNow();
        await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(set => set.SetProperty(u => u.LastSignInAt, now), ct);
        AuthLog.SignedIn(logger, userId);
        await Session.SignInAsync(HttpContext, knownBrowser, userId, stamp);
        return LocalRedirect(ReturnPath.Clean(returnUrl) ?? ReturnPath.AfterSignIn);
    }

    private string Address => ClientAddress.PartitionKey(HttpContext.Connection.RemoteIpAddress);

    private void ShowPause(TimeSpan wait, string? returnUrl)
    {
        if (wait <= TimeSpan.Zero)
        {
            return;
        }

        PausedMinutes = (int)Math.Ceiling(wait.TotalMinutes);
        Again = ReturnPath.Clean(returnUrl) is { } path ? "/signin?returnUrl=" + Uri.EscapeDataString(path) : "/signin";
    }
}
