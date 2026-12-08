using Microsoft.EntityFrameworkCore;

namespace Trax.Api.Tests;

/// <summary>The database the gated roots read.</summary>
public sealed class PolicyGateDbContext(DbContextOptions<PolicyGateDbContext> options)
    : DbContext(options)
{
    public DbSet<PolicyRow> PolicyRows => Set<PolicyRow>();

    public DbSet<OpenRow> OpenRows => Set<OpenRow>();
}
