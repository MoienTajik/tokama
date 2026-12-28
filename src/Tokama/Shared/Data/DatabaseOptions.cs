namespace Tokama.Shared.Data;

/// <summary>The database settings. Filled from <c>ConnectionStrings:Tokama</c> and validated at startup.</summary>
public sealed class DatabaseOptions
{
    public string ConnectionString { get; set; } = "";
}
