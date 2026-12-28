namespace Tokama.Shared.Web;

/// <summary>
/// The level of what <c>/api</c> takes and answers, sent with every answer under it, whatever its status. The extension
/// is updated apart from the app and reads it to say which of the two is behind. It goes up only for a breaking change.
/// </summary>
public static class ApiLevel
{
    public const string Header = "Tokama-Api";

    public const int Current = 1;
}
