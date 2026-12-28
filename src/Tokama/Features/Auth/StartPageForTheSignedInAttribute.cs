using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Core.Infrastructure;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Tokama.Features.Auth;

/// <summary>
/// The second click of a double click that comes after the first answer: the browser is signed in by then, and the
/// form's antiforgery token was made for a signed-out visitor, so the post is refused. A signed-in visitor goes to the
/// start page instead of the error. The refusal stands: no handler runs, nothing is created, nobody is signed in.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class StartPageForTheSignedInAttribute : Attribute, IAlwaysRunResultFilter
{
    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is IAntiforgeryValidationFailedResult && context.HttpContext.User.Identity is { IsAuthenticated: true })
        {
            context.Result = new LocalRedirectResult(ReturnPath.AfterSignIn);
        }
    }

    public void OnResultExecuted(ResultExecutedContext context)
    {
    }
}
