using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Catalogue;
using ShopfrontPlain.Checkouts;
using ShopfrontPlain.Failures;
using ShopfrontPlain.Orders;
using ShopfrontPlain.Parcels;
using ShopfrontPlain.PlaceOrder;
using ShopfrontPlain.Refunds;
using ShopfrontPlain.Returns;
using ShopfrontPlain.Runs;
using ShopfrontPlain.Scheduling;

namespace ShopfrontPlain.Data;

// The tables are made by the SQL files in Data/Migrations; the model only says how to read them.
public sealed class ShopDbContext : DbContext
{
    private readonly IShopCaller caller;

    [ActivatorUtilitiesConstructor]
    public ShopDbContext(DbContextOptions<ShopDbContext> options, IShopCaller caller)
        : base(options) => this.caller = caller;

    public ShopDbContext(DbContextOptions<ShopDbContext> options)
        : this(options, NoShopCaller.Instance) { }

    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderReturn> OrderReturns => Set<OrderReturn>();
    public DbSet<ReturnTransition> ReturnTransitions => Set<ReturnTransition>();
    public DbSet<ReturnCheckJob> ReturnCheckJobs => Set<ReturnCheckJob>();
    public DbSet<ReturnCheckRun> ReturnCheckRuns => Set<ReturnCheckRun>();
    public DbSet<ReturnApprovalJob> ReturnApprovalJobs => Set<ReturnApprovalJob>();
    public DbSet<StaffRead> StaffReads => Set<StaffRead>();
    public DbSet<Checkout> Checkouts => Set<Checkout>();
    public DbSet<CheckoutTransition> CheckoutTransitions => Set<CheckoutTransition>();
    public DbSet<Run> Runs => Set<Run>();
    public DbSet<RunStep> RunSteps => Set<RunStep>();
    public DbSet<Schedule> Schedules => Set<Schedule>();
    public DbSet<DeadLetter> DeadLetters => Set<DeadLetter>();
    public DbSet<Parcel> Parcels => Set<Parcel>();
    public DbSet<Refund> Refunds => Set<Refund>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema("shop");
        modelBuilder.Entity<Refund>().HasKey(r => r.ReturnId);

        // A customer reads their own orders; staff read them all; nobody else reads any.
        modelBuilder
            .Entity<Order>()
            .HasQueryFilter(o =>
                caller.IsStaff || (caller.CustomerId != null && o.CustomerId == caller.CustomerId)
            );
        // An item is readable exactly when its order is.
        modelBuilder
            .Entity<OrderItem>()
            .HasQueryFilter(i =>
                caller.IsStaff
                || Set<Order>()
                    .Any(o =>
                        o.Id == i.OrderId
                        && caller.CustomerId != null
                        && o.CustomerId == caller.CustomerId
                    )
            );

        // The foreign keys the SQL declares, so a save inserts a parent before its rows.
        modelBuilder
            .Entity<CheckoutTransition>()
            .HasOne<Checkout>()
            .WithMany()
            .HasForeignKey(t => t.CheckoutId);
        modelBuilder.Entity<Run>().HasOne<Checkout>().WithMany().HasForeignKey(r => r.CheckoutId);
        modelBuilder.Entity<RunStep>().HasOne<Run>().WithMany().HasForeignKey(s => s.RunId);
        modelBuilder.Entity<Schedule>().HasOne<Schedule>().WithMany().HasForeignKey(s => s.Parent);
        modelBuilder
            .Entity<DeadLetter>()
            .HasOne<Schedule>()
            .WithMany()
            .HasForeignKey(d => d.ScheduleName);
        modelBuilder
            .Entity<Parcel>()
            .HasOne<Checkout>()
            .WithMany()
            .HasForeignKey(p => p.CheckoutId);

        modelBuilder
            .Entity<Checkout>()
            .Property(c => c.Lines)
            .HasColumnType("jsonb")
            .HasConversion(
                lines => JsonSerializer.Serialize(lines, RunJson.Options),
                json => JsonSerializer.Deserialize<List<OrderLine>>(json, RunJson.Options)
            );
    }

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<decimal>().HavePrecision(10, 2);
        configurationBuilder.Properties<ReturnState>().HaveConversion<string>();
        configurationBuilder.Properties<CheckoutState>().HaveConversion<string>();
        configurationBuilder.Properties<RunState>().HaveConversion<string>();
        configurationBuilder.Properties<FailureClass>().HaveConversion<string>();
        configurationBuilder.Properties<DeadLetterStatus>().HaveConversion<string>();
        configurationBuilder.Properties<ParcelState>().HaveConversion<string>();
        configurationBuilder.Properties<RefundState>().HaveConversion<string>();
        configurationBuilder.Properties<WhatWentWrong>().HaveConversion<string>();
    }
}
