namespace Tokama.Features.ApiKeys;

/// <summary>The cheap check before any provider call: a key is 20 to 300 characters with no whitespace.</summary>
public static class ApiKeyShape
{
    public const int MinLength = 20;
    public const int MaxLength = 300;

    /// <returns>The trimmed text, and whether it passes. Callers use the text only when it does.</returns>
    public static (bool Ok, string Trimmed) Check(string? raw)
    {
        var trimmed = raw?.Trim() ?? "";
        var ok = trimmed.Length is >= MinLength and <= MaxLength && !trimmed.Any(char.IsWhiteSpace);
        return (ok, trimmed);
    }
}
