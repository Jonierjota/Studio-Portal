using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Studio.Portal.Infrastructure.Persistence;

/// <summary>Solo para <c>dotnet ef</c>: genera migraciones sin conectarse a una base real.</summary>
public sealed class DesignTimeFactory : IDesignTimeDbContextFactory<PortalDbContext>
{
    public PortalDbContext CreateDbContext(string[] args)
    {
        var connection = Environment.GetEnvironmentVariable("ConnectionStrings__Portal") ?? "Host=localhost;Database=studio_portal_design;Username=postgres";
        var options = new DbContextOptionsBuilder<PortalDbContext>()
            .UseNpgsql(connection, npgsql => npgsql.MigrationsHistoryTable("__ef_migrations_history", PortalDbContext.Schema))
            .UseSnakeCaseNamingConvention()
            .UseOpenIddict()
            .Options;
        return new PortalDbContext(options);
    }
}
