using Microsoft.EntityFrameworkCore;
using Shopfront.Data.Models;

namespace Shopfront.Data;

public interface IShopfrontDbContext : IDomainDataContext
{
    DbSet<Product> Products { get; }
    DbSet<Order> Orders { get; }
}
