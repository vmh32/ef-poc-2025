using EdiConsole.Persistence;
using Microsoft.EntityFrameworkCore;

namespace EdiConsole.Tests.Persistence;

/// <summary>
/// The migrations against the model. No database is opened: EF Core compares the model with the last migration's
/// snapshot, so this runs anywhere, with no SQL Server.
/// </summary>
public sealed class MigrationsTests
{
    [Fact]
    public void Every_change_to_the_model_has_its_migration()
    {
        using var context = new EdiDbContext(new DbContextOptionsBuilder<EdiDbContext>()
            .UseSqlServer("Server=nowhere;Database=never-opened")
            .Options);

        Assert.False(
            context.Database.HasPendingModelChanges(),
            "The model changed after the last migration. From vicente-m/, run: " +
            "dotnet dotnet-ef migrations add <Name> --project src/EdiConsole");
    }
}
