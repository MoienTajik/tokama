using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;

namespace Tokama.Shared.Auth;

internal sealed class HttpContextCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => accessor.HttpContext?.User;

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated == true;

    public long UserId => long.Parse(Claim(ClaimTypes.NameIdentifier), CultureInfo.InvariantCulture);

    private string Claim(string type) =>
        IsAuthenticated && Principal!.FindFirstValue(type) is { } value
            ? value
            : throw new InvalidOperationException("There is no signed-in user.");
}
