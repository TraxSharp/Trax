using Trax.Effect.Data.Postgres.Services.DomainContext;

namespace Shopfront.Data;

// What dotnet ef builds the context from, instead of starting the hub. It reads the model and
// connects to nothing.
public class ShopfrontDbContextFactory : DomainDataContextDesignTimeFactory<ShopfrontDbContext>;
