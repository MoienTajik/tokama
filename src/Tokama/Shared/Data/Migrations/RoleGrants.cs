using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.EntityFrameworkCore.Migrations.Operations.Builders;

namespace Tokama.Shared.Data.Migrations;

/// <summary>
/// Grants and revokes a service role's table rights from a migration. Every table the fetcher touches is granted
/// here, never in the script that creates the roles; rights that <c>web</c> and <c>digest</c> get by default are
/// taken away here. The SQL is skipped when the role does not exist, so a local database without it still migrates.
/// The role and the table build SQL text, so they are validated.
/// </summary>
internal static partial class RoleGrants
{
    public const string Owner = "tokama_owner";
    public const string Web = "tokama_web";
    public const string Digest = "tokama_digest";
    public const string Fetcher = "tokama_fetcher";

    /// <summary>EF's history table, the only name that is not a plain lowercase identifier.</summary>
    public const string HistoryTable = "\"__EFMigrationsHistory\"";

    private static readonly string[] _allowedPrivileges = ["SELECT", "INSERT", "UPDATE", "DELETE"];
    private static readonly string[] _serviceRoles = [Web, Digest, Fetcher];

    public static OperationBuilder<SqlOperation> GrantToFetcher(this MigrationBuilder builder, string table, string privileges) =>
        builder.Sql(GrantSql(table, privileges));

    public static OperationBuilder<SqlOperation> RevokeFromFetcher(this MigrationBuilder builder, string table, string privileges) =>
        builder.Sql(RevokeSql(table, privileges));

    /// <summary>For <c>Down</c> methods only: it undoes a <see cref="RevokeFromRole"/> of <c>web</c> or <c>digest</c>.</summary>
    public static OperationBuilder<SqlOperation> GrantToRole(this MigrationBuilder builder, string role, string table, string privileges) =>
        builder.Sql(GrantSql(role, table, privileges));

    public static OperationBuilder<SqlOperation> RevokeFromRole(this MigrationBuilder builder, string role, string table, string privileges) =>
        builder.Sql(RevokeSql(role, table, privileges));

    /// <summary>
    /// Grants EXECUTE on a function in schema <c>public</c>, by name (so the function must have one signature). Functions
    /// are not executable by any service role until a migration grants them here, and the grant must also be an entry in
    /// <c>ServiceRoleTests._execute</c>.
    /// </summary>
    public static OperationBuilder<SqlOperation> GrantExecute(this MigrationBuilder builder, string role, string function) =>
        builder.Sql(GrantExecuteSql(role, function));

    public static OperationBuilder<SqlOperation> RevokeExecute(this MigrationBuilder builder, string role, string function) =>
        builder.Sql(RevokeExecuteSql(role, function));

    internal static string GrantExecuteSql(string role, string function) =>
        Guarded(role, $"GRANT EXECUTE ON FUNCTION {ValidateFunction(role, function)} TO {role};");

    internal static string RevokeExecuteSql(string role, string function) =>
        Guarded(role, $"REVOKE EXECUTE ON FUNCTION {ValidateFunction(role, function)} FROM {role};");

    internal static string GrantSql(string table, string privileges) => GrantSql(Fetcher, table, privileges);

    internal static string RevokeSql(string table, string privileges) => RevokeSql(Fetcher, table, privileges);

    internal static string GrantSql(string role, string table, string privileges) =>
        Guarded(role, $"GRANT {Validate(role, table, privileges)} ON {table} TO {role};");

    internal static string RevokeSql(string role, string table, string privileges) =>
        Guarded(role, $"REVOKE {Validate(role, table, privileges)} ON {table} FROM {role};");

    private static string Guarded(string role, string statement) =>
        $"""
        DO $$
        BEGIN
            IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = '{role}') THEN
                {statement}
            END IF;
        END
        $$;
        """;

    /// <summary>Checks all three arguments and returns the privilege list in the given order.</summary>
    private static string Validate(string role, string table, string privileges)
    {
        if (!_serviceRoles.Contains(role, StringComparer.Ordinal))
        {
            throw new ArgumentException("Not a service role.", nameof(role));
        }

        // \z, not $: in .NET, $ also matches before a trailing newline.
        if (!TableName().IsMatch(table) && !string.Equals(table, HistoryTable, StringComparison.Ordinal))
        {
            throw new ArgumentException("Not a plain lowercase table name.", nameof(table));
        }

        var tokens = privileges.Split(',').Select(t => t.Trim()).ToArray();
        if (tokens.Any(t => !_allowedPrivileges.Contains(t, StringComparer.Ordinal)) || tokens.Distinct(StringComparer.Ordinal).Count() != tokens.Length)
        {
            throw new ArgumentException("Privileges must be distinct values of SELECT, INSERT, UPDATE and DELETE.", nameof(privileges));
        }

        return string.Join(", ", tokens);
    }

    private static string ValidateFunction(string role, string function)
    {
        if (!_serviceRoles.Contains(role, StringComparer.Ordinal))
        {
            throw new ArgumentException("Not a service role.", nameof(role));
        }

        // The same shape as a table name: no schema, no argument list, no quotes.
        return TableName().IsMatch(function) ? function : throw new ArgumentException("Not a plain lowercase function name.", nameof(function));
    }

    [GeneratedRegex(@"^[a-z_][a-z0-9_]{0,62}\z")]
    private static partial Regex TableName();
}
