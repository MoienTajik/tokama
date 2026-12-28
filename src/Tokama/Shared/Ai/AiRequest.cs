using System.Globalization;
using System.Text;

namespace Tokama.Shared.Ai;

public sealed record AiRequest(string ModelId, string System, string User, int MaxOutputTokens, AiHints Hints)
{
    // The generated ToString would print the prompts. Print their lengths only, so a logged request leaks nothing.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(CultureInfo.InvariantCulture, $"ModelId = {ModelId}, MaxOutputTokens = {MaxOutputTokens}, Hints = {Hints}, ");
        builder.Append(CultureInfo.InvariantCulture, $"SystemLength = {System?.Length ?? 0}, UserLength = {User?.Length ?? 0}");
        return true;
    }
}

public sealed record AiHints(bool CacheableSystemPrompt);
