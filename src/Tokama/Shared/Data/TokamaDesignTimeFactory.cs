using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Tokama.Shared.Data;

/// <summary>Used by <c>dotnet ef</c>. Adding or scripting a migration opens no database.</summary>
internal sealed class TokamaDesignTimeFactory : IDesignTimeDbContextFactory<TokamaDbContext>
{
    public TokamaDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<TokamaDbContext>().UseTokamaSqlite("Data Source=design.db").Options);
}
