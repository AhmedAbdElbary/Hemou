using Microsoft.EntityFrameworkCore;

namespace Hemou.Infrastructure.Persistence;

public sealed class HemouWriteDbContext(DbContextOptions<HemouWriteDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(HemouWriteDbContext).Assembly);
    }
}
