namespace Tokama.Shared.Web;

/// <summary>
/// Endpoint metadata: the response holds bytes that came from outside. <see cref="SecurityHeadersMiddleware"/> gives it a
/// CSP that lets it load and run nothing. Both CSP texts are in that class, so no handler can write one of its own.
/// </summary>
public sealed class SandboxedResponse;
