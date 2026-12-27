using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Shopfront.Auth;
using Shopfront.Data.Models;
using Trax.Api.Auth;
using Trax.Effect.Data.Services.DomainContext;
using Trax.Mediator.Services.TrustedExecution;

namespace Shopfront.Data;

public class ShopfrontDbContext : DomainDataContext<ShopfrontDbContext>, IShopfrontDbContext
{
    // Who reads the orders: the signed-in customer. Staff read them all.
    private readonly TraxCaller caller;

    [ActivatorUtilitiesConstructor]
    public ShopfrontDbContext(DbContextOptions<ShopfrontDbContext> options, TraxCaller caller)
        : base(options) => this.caller = caller;

    // Built with no caller, by the EF tools or a test: nobody is signed in, so it sees no orders.
    public ShopfrontDbContext(DbContextOptions<ShopfrontDbContext> options)
        : this(options, new TraxCaller(new HttpContextAccessor(), new TrustedExecutionScope())) { }

    public DbSet<Product> Products => Set<Product>();
    public DbSet<Order> Orders => Set<Order>();

    protected override string Schema => "shop";

    // The migrations' history goes in the shop's own schema, beside its tables.
    protected override bool MigrationsHistoryInSchema => true;

    protected override void ConfigureModel(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Product>(product =>
        {
            product.HasKey(p => p.Sku);
            product.Property(p => p.Price).HasPrecision(10, 2);
            product.HasData(
                new Product
                {
                    Sku = "MUG",
                    Name = "Mug",
                    Price = 12.00m,
                    Stock = 10,
                },
                new Product
                {
                    Sku = "TEE",
                    Name = "T-shirt",
                    Price = 25.00m,
                    Stock = 3,
                },
                new Product
                {
                    Sku = "CAP",
                    Name = "Cap",
                    Price = 18.50m,
                    Stock = 0,
                }
            );
        });

        modelBuilder.Entity<Order>(order =>
        {
            order.Property(o => o.Total).HasPrecision(10, 2);
            order.HasIndex(o => o.CustomerId);
            order.HasMany(o => o.Items).WithOne().HasForeignKey(i => i.OrderId);
            // A customer reads their own orders; staff read them all; nobody else reads any.
            order.HasQueryFilter(o =>
                caller.IsInRole(Roles.Staff)
                || (caller.UserKey != null && o.CustomerId == caller.UserKey)
            );
        });

        modelBuilder.Entity<OrderItem>(item =>
        {
            item.Property(i => i.UnitPrice).HasPrecision(10, 2);
            // An item is readable exactly when its order is.
            item.HasQueryFilter(i =>
                caller.IsInRole(Roles.Staff)
                || Set<Order>()
                    .Any(o =>
                        o.Id == i.OrderId
                        && caller.UserKey != null
                        && o.CustomerId == caller.UserKey
                    )
            );
        });
    }
}
