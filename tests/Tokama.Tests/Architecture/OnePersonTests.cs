using Microsoft.EntityFrameworkCore;
using Tokama.Tests.Infrastructure;

namespace Tokama.Tests.Architecture;

/// <summary>Tokama is for one person: a row is theirs without saying so, and no table names whose it is.</summary>
public sealed class OnePersonTests(TestDb db) : IClassFixture<TestDb>
{
    [global::Xunit.Fact]
    public void No_table_has_a_column_for_a_user_or_a_profile()
    {
        using var context = db.NewContext();

        var columns = context.Model.GetRelationalModel().Tables
            .SelectMany(table => table.Columns.Select(column => $"{table.Name}.{column.Name}"))
            .ToList();

        global::Xunit.Assert.NotEmpty(columns);
        global::Xunit.Assert.DoesNotContain(columns, c => c.EndsWith(".user_id", StringComparison.Ordinal) || c.EndsWith(".profile_id", StringComparison.Ordinal));
    }
}
