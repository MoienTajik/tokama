namespace Tokama.Shared.Auth;

/// <summary>
/// The signed-in user of the current request. Read it in pages, endpoints and view components only, and pass it to
/// <c>ProfileLookup</c>; other code below them takes a user id or a profile id. <c>HttpContextCurrentUser</c> is the only
/// implementation: <c>ArchitectureTests</c> fails on a second one.
/// </summary>
public interface ICurrentUser
{
    bool IsAuthenticated { get; }

    /// <summary>Throws <see cref="InvalidOperationException"/> when the request is anonymous.</summary>
    long UserId { get; }
}
