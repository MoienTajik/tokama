using System.Diagnostics.CodeAnalysis;
using Npgsql;

namespace Tokama.Shared.Data;

internal static class TokamaConnectionString
{
    /// <summary>The fixed end of every "malformed" message. It never holds any part of the string.</summary>
    public const string Malformed = "is malformed. Its text is not logged: check the variable for an unquoted ';' or '=' in a value.";

    /// <summary>
    /// The one place a connection string is adjusted before Npgsql gets it. GSS encryption is turned off: we never use
    /// Kerberos, and Npgsql would otherwise probe for libgssapi on every start. It overrides a value in the string.
    /// A malformed string throws a fixed message with no inner exception.
    /// </summary>
    public static string Normalize(string connectionString)
    {
        if (!TryParse(connectionString, out var builder))
        {
            throw new InvalidOperationException($"The connection string {Malformed}");
        }

        builder.GssEncryptionMode = GssEncryptionMode.Disable;
        return builder.ConnectionString;
    }

    /// <summary>
    /// The only place in <c>src/</c> that parses a connection string. Npgsql's parse errors quote parts of the string
    /// (a password's tail, a bad value), so every exception becomes <c>false</c> and is dropped: never logged, stored
    /// or rethrown.
    /// </summary>
    public static bool TryParse(string connectionString, [NotNullWhen(true)] out NpgsqlConnectionStringBuilder? builder)
    {
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
            return true;
        }
#pragma warning disable CA1031 // Npgsql's parse errors quote the string: every one becomes false and is dropped.
        catch (Exception)
#pragma warning restore CA1031
        {
            builder = null;
            return false;
        }
    }
}
