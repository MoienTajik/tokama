namespace Tokama.Shared.Auth;

/// <summary>Checks an extension token. Implemented by the Saves feature, which owns the tokens.</summary>
public interface IExtensionTokenCheck
{
    /// <summary>False for an unknown or revoked token.</summary>
    Task<bool> IsValidAsync(string token, CancellationToken ct);
}
