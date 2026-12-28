using System.Text.Json;

namespace Tokama.Shared.Ai.Answers;

/// <summary>
/// Reads strings from a parsed answer without ever throwing. A JSON string with a lone surrogate parses, but
/// <c>GetString()</c> throws on it; such a value counts as "not a string".
/// </summary>
internal static class JsonText
{
    public static bool TryGetString(JsonElement obj, string name, out string value)
    {
        value = "";
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        try
        {
            return obj.TryGetProperty(name, out var property) && TryGetString(property, out value);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public static bool TryGetString(JsonElement element, out string value)
    {
        value = "";
        if (element.ValueKind != JsonValueKind.String)
        {
            return false;
        }

        try
        {
            value = element.GetString() ?? "";
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>The property value, or null when missing or when <paramref name="obj"/> is not an object. A duplicated key gives the last value.</summary>
    public static JsonElement? GetProperty(JsonElement obj, string name)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        try
        {
            return obj.TryGetProperty(name, out var property) ? property : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }
}
