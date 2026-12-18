---
title: TraxQueryModel
description: "Reference for TraxQueryModel, which exposes an EF Core entity as a GraphQL query field with paging, filtering, sorting and projection."
type: reference
area: api
package: Trax.Effect
namespace: Trax.Effect.Attributes
parent: GraphQL API
grand_parent: SDK Reference
nav_order: 6
source:
  - Trax.Effect/src/Trax.Effect/Attributes/TraxQueryModelAttribute.cs
  - Trax.Effect/src/Trax.Effect/Attributes/FieldBindingBehavior.cs
  - Trax.Effect/src/Trax.Effect/Attributes/TraxPaging.cs
  - Trax.Api/src/Trax.Api.GraphQL/TypeModules/QueryModelTypeModule.cs
---

# TraxQueryModel

`[TraxQueryModel]` exposes an EF Core entity as a GraphQL query field under `discover`, with cursor
or offset pagination, filtering, sorting and projection. The entity is found through a `DbSet<T>` on a
`DbContext` registered with [`AddDbContext<TDbContext>()`](/docs/sdk-reference/graphql-api/add-trax-graphql#builder-methods)
on the GraphQL builder. Where `[TraxQuery]` exposes a train, `[TraxQueryModel]` exposes a table; see
[Query models and query trains](/docs/api/query-models-and-query-trains).

## Signature

```csharp fragment
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public class TraxQueryModelAttribute : Attribute
{
    public string? Name { get; init; }
    public string? Description { get; init; }
    public string? DeprecationReason { get; init; }
    public TraxPaging Paging { get; init; } = TraxPaging.Default;
    public bool Filtering { get; init; } = true;
    public bool Sorting { get; init; } = true;
    public bool Projection { get; init; } = true;
    public FieldBindingBehavior BindFields { get; init; } = FieldBindingBehavior.Implicit;
    public string? Namespace { get; init; }
    public Type? ExposeAs { get; init; }
}
```

## Properties

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Name` | `string?` | `null` | Overrides the auto-derived GraphQL field name. When null, derived by pluralizing and camelCasing the class name (e.g. `Player` → `players`). |
| `Description` | `string?` | `null` | Human-readable description that appears in the GraphQL schema documentation. |
| `DeprecationReason` | `string?` | `null` | Marks the generated field as deprecated in the schema. |
| `Namespace` | `string?` | `null` | Groups this field under a sub-namespace. When set, the field appears under `discover { namespace { field } }` instead of directly under `discover`. |
| `Paging` | `TraxPaging` | `Default` | How the field is paged: `Cursor`, `Offset`, `None`, or `Default`, which takes the schema's default (`Cursor` unless the host sets another with [`DefaultPaging`](/docs/sdk-reference/graphql-api/add-trax-graphql#builder-methods)). See [Paging](#paging). |
| `Filtering` | `bool` | `true` | Enables filtering via a `where` argument. The filter input offers the fields the entity's GraphQL type exposes (see `BindFields` and `ExposeAs`). |
| `Sorting` | `bool` | `true` | Enables sorting via an `order` argument. HotChocolate generates sort input types for all entity properties. |
| `Projection` | `bool` | `true` | Enables field projection. Only the columns requested by the GraphQL client are selected from the database. |
| `BindFields` | `FieldBindingBehavior` | `Implicit` | Controls how fields are bound on the generated GraphQL ObjectType and on its filter and sort inputs. When `Explicit`, only properties with `[Column]` are exposed; `[NotMapped]`, methods, and non-column members are excluded. |
| `ExposeAs` | `Type?` | `null` | Restricts the GraphQL surface to the property set declared by the supplied interface. The entity must implement the interface implicitly. Filter and sort input types are constrained to the same set unless a custom override is supplied. Mutually exclusive with `BindFields = Explicit`. |

## Behavior

Only `DbSet<T>` properties whose `T` carries `[TraxQueryModel]` are exposed; other `DbSet`
properties on the same context are ignored. The context is registered in DI separately (with
`AddDomainDataContext`, `AddDbContext`, `AddDbContextFactory` or `AddPooledDbContextFactory`), and
each request resolves the concrete type named in `AddDbContext<TDbContext>()`.

Each of `Paging`, `Filtering`, `Sorting` and `Projection` switches its HotChocolate middleware off
on its own.

### Paging

| `TraxPaging` | Arguments | Returns |
|---|---|---|
| `Cursor` | `first`, `after`, `last`, `before` | A connection: `nodes`, `edges`, `pageInfo`, `totalCount` |
| `Offset` | `skip`, `take` | A collection segment: `items`, `pageInfo`, `totalCount` |
| `None` | none | A plain list (`[Entity!]!`) |
| `Default` | | Whatever the schema's default is: `Cursor`, unless the host calls `DefaultPaging(...)` |

A page's `nodes`, `items` and each edge's `node` are non-null (`[Entity!]`): every row the query reads is a node,
so a client reads a page without filtering nulls. A node that fails to resolve, such as one the caller may not read,
nulls the page and reports the error.

```csharp fragment
[TraxQueryModel(Namespace = "catalog", Paging = TraxPaging.Offset)]
public class Product { /* ... */ }

services.AddTraxGraphQL(graphql => graphql
    .AddDbContext<CatalogContext>()
    .DefaultPaging(TraxPaging.Offset));
```

A model that names a style keeps it whatever the default is. A `Paging` that is not one of the four
values, such as a cast integer, fails `AddTraxGraphQL` with an `InvalidOperationException` naming
the model. Both paged styles take the same
`where` and `order` arguments, project the same way, and hold `totalCount` and `pageInfo` behind the
model's `[TraxAuthorize]` gate. A page is 10 rows when `first` or `take` is left out, and a `first`
or `take` above 50 is refused with HotChocolate's paging error rather than trimmed (HotChocolate's
defaults).

Offset paging is for numbered pages. The database reads and throws away every row before the page,
so both styles hold a page to start at most
[`MaxOffsetSkip`](/docs/sdk-reference/graphql-api/add-trax-graphql#builder-methods) rows in (10,000
unless the host changes it), whether the row is named by `skip` or by an `after`/`before` cursor. A
deeper page is refused with `TRAX_SKIP_TOO_DEEP`, carrying `extensions.maxSkip`, before the query
runs; narrow the query with `where` instead. On a cursor field `last` needs a `before` cursor: a
page counted back from the end of the set would start wherever the set's size puts it, so `last`
alone is refused with the same code. To read the end of the set, reverse `order` and use `first`.
A negative `skip` or `take` is refused with `TRAX_INVALID_PAGE`. A model holds one style; to serve both during a move, run one deployment per
style.

### Projection and hand-written resolvers

Projection narrows the `SELECT` to the columns the caller's selection set names. A query for
`{ players { nodes { displayName } } }` reads one column, not the whole row.

That has a consequence for any field you add to a query model with `[ExtendObjectType]`. Such a
resolver reads its `[Parent]` in C#, where projection cannot see what it touches, so a property
nobody selected arrives as `0` or `null` and the resolver silently returns an empty or zero
answer.

Trax closes the common case: for every field on a query model that is not backed by an entity
property, it adds the entity's key to the projection. A resolver that batches on the parent's
key needs no annotation.

```csharp compile
[ExtendObjectType(typeof(Player))]
public sealed class PlayerAchievements
{
    // player.Id arrives whether or not the caller selected `id`.
    public Task<IReadOnlyList<Achievement>> GetAchievements(
        [Parent] Player player,
        AchievementLoader loader,
        CancellationToken ct
    ) => loader.LoadAsync(player.Id, ct);
}
```

A resolver that reads something other than the key declares it, and HotChocolate merges that
with the key Trax already requires:

```csharp compile
[ExtendObjectType(typeof(Player))]
public sealed class PlayerTeam
{
    public Task<Team?> GetTeam(
        [Parent(requires: nameof(Player.TeamId))] Player player,
        TeamLoader loader,
        CancellationToken ct
    ) => loader.LoadAsync(player.TeamId, ct);
}
```

The requirement is per field and only applies when the field is selected, so a query that does
not ask for `team` still projects exactly the columns it named.

The key is read from the entity class: a `[Key]` property (all of them, for a composite key),
otherwise `Id`, otherwise `{TypeName}Id`. A key configured only through the fluent API's
`HasKey` is not visible there, so resolvers on such an entity declare what they read with
`[Parent(requires: ...)]`.

#### Such a field also declares its authorization posture

A field added this way to a `[TraxAllowAnonymous]` entity inherits no gate, because there is no
`@authorize` on the parent type to inherit, and the host refuses to start until the field says
what it is. Put `[TraxAuthorize]` or `[TraxAllowAnonymous]` on the resolver method; both apply to
a method and Trax emits the matching directive. HotChocolate's `[Authorize]` and
`[AllowAnonymous]` are refused in their place. A field on a `[TraxAuthorize]` entity inherits that
gate and needs nothing. See
[Fields Added by a Type Extension](/docs/security/authorization-rules#fields-added-by-a-type-extension).

`ExtensionResolversDeclareParentRequirements` in `Trax.Api.GraphQL.Testing` fails the build when
a resolver reads an undeclared property. See
[architecture guards](/docs/reference/architecture-guards).

### Field binding

By default, HotChocolate exposes all public properties on an entity as GraphQL fields. When your entity has `[NotMapped]` aliases, DataLoader methods, or infrastructure methods that should not appear in the schema, use explicit binding:

```csharp fragment
[TraxQueryModel(BindFields = FieldBindingBehavior.Explicit)]
[Table("players", Schema = "game")]
public class Player
{
    [Column("id")]
    public long Id { get; set; }

    [Column("display_name")]
    public string DisplayName { get; set; } = "";

    [NotMapped]
    public string Alias => $"Player-{Id}";      // excluded from schema

    public void AddToDbContext(GameDb db) { }    // excluded from schema
}
```

With `BindFields = FieldBindingBehavior.Explicit`, only `Id` and `DisplayName` appear in the GraphQL schema, on the object type and in the `where` and `order` inputs alike. The `Alias` property and `AddToDbContext` method are excluded. The same narrowed inputs are used wherever another model filters or sorts through a navigation to `Player`.

| Value | Behavior |
|-------|----------|
| `Implicit` (default) | All public properties exposed (standard HotChocolate behavior) |
| `Explicit` | Only properties with `[Column]` are exposed |

FK fields added via `ObjectTypeExtension` (from custom TypeModules registered with `AddTypeModule<T>()`) still work when using explicit binding, since extensions are separate from the base type's field set.

### ExposeAs

When an entity is shared across DbContexts (typical pattern: a "reference" projection of a cross-schema entity), the entity class carries every column required by every owning context, but consumers reading it through a non-owning context cannot navigate the relationships. `ExposeAs` constrains the GraphQL schema to a separately-declared interface so the schema reflects what the consumer can actually query, rather than auto-binding every public property on the entity.

```csharp compile
public interface IBookReference
{
    int Id { get; }
    string Title { get; }
    string Author { get; }
    int Rating { get; }
}

[TraxQueryModel(ExposeAs = typeof(IBookReference))]
public class Book : IBookReference
{
    public int Id { get; set; }
    public string Title { get; set; } = "";
    public string Author { get; set; } = "";
    public int Rating { get; set; }

    // Owned only by the authoring context; not on IBookReference, so
    // it is hidden from the GraphQL schema produced here.
    public ICollection<Review>? Reviews { get; set; }
}
```

The generated schema contains only the four interface fields. `reviews` does not appear on the object type, in the `FilterInput`, or in the `SortInput`. Queries referencing it fail at schema validation, not at LINQ-translation time.

| Aspect | Behavior |
|--------|----------|
| **GraphQL type name** | Still derived from the entity (`Book`), not the interface. Consumers see `type Book { ... }`. |
| **Object type fields** | The intersection of the entity's public properties and the interface's property names. |
| **Filter input type** | Restricted to the same property set. Filtering on hidden properties produces a schema-validation error. |
| **Sort input type** | Restricted to the same property set. |
| **Navigations from other models** | Another model's filter or sort input reaches the entity through the same restricted input, so a hidden property cannot be filtered on through a navigation either. |
| **Custom filter/sort overrides** | When `AddFilterType<T>` or `AddSortType<T>` is registered, the override wins and `ExposeAs` is not consulted for that input type. The override is also what a navigation from another model reaches. |
| **Interface inheritance** | The full inherited interface graph is walked. Properties declared on parent interfaces are exposed. |
| **Field metadata** | Description, deprecation, and other attributes are read from the **entity** property (interface declarations cannot carry attributes that influence the schema). |

#### Validation

The configuration is validated at `Build()` time. Each failure mode throws `InvalidOperationException` with a message that names both the entity and the interface.

| Misconfiguration | Error |
|------------------|-------|
| `ExposeAs` combined with `BindFields = Explicit` | Both restrict the field set; pick one. |
| `ExposeAs` references a class instead of an interface | Must be an interface. |
| Entity does not implement the interface | Add the interface to the entity declaration. |
| Interface declares no properties | A GraphQL type with no fields is invalid. |
| Interface declares a property the entity implements explicitly | `ExposeAs` cannot bind explicit-interface implementations; make it implicit. |

#### Mutations

`ExposeAs` only applies to `[TraxQueryModel]` (the query surface). Mutations are trains, not query models, and are not affected.

### Authorization

A `[TraxQueryModel]` entity is exposed via GraphQL, so it must declare its authorization posture explicitly: `[TraxAuthorize]` to gate it or `[TraxAllowAnonymous]` to open it. An entity with neither fails at `TraxGraphQLBuilder.Build()` (unless the endpoint is gated with `RequireAuthorization()`, which covers it). See [Authorization guide - Required Exposure Posture](/docs/security/authorization-rules#required-exposure-posture).

Apply `[TraxAuthorize]` to a `[TraxQueryModel]` entity to gate access. The directive attaches at GraphQL type level *and* at the entry field, so the gate enforces uniformly:

- the top-level field under `discover` (including Connection-shaped scalars like `totalCount` and `pageInfo`),
- any other field elsewhere in the schema whose return type is this entity (e.g. a navigation property on an ungated parent),
- a `where` or `order` that filters or sorts through a navigation to this entity, on any field that takes one: another model's entry field, a type extension's `[UseFiltering]` or `[UseSorting]` resolver, or a filtered navigation.

```csharp fragment
[TraxQueryModel(Namespace = "library")]
[TraxAuthorize(Roles = "Subscriber")]
public class Article { ... }
```

Combinator semantics, exact case-sensitive role matching, and inheritance behavior match the per-train `[TraxAuthorize]` surface. Policy names referenced by a `[TraxQueryModel]` entity must be registered with `services.AddAuthorization(...)`; a `QueryModelAuthorizationValidator` hosted service throws at host start if any policy is missing.

The inverse opt-in, `[TraxAllowAnonymous]`, opens an entity to unauthenticated reads. It is mutually exclusive with `[TraxAuthorize]` and does not cascade through navigation properties to gated children. See [Authorization guide - Anonymous Access via TraxAllowAnonymous](/docs/security/authorization-rules#anonymous-access-via-traxallowanonymous).

An entity a query model reaches through a navigation, that is not itself a `[TraxQueryModel]`, declares its posture the same way, with `[TraxAuthorize]` or `[TraxAllowAnonymous]` on its class; the host refuses to start naming the navigation when it does not, unless the endpoint is gated with `RequireAuthorization()`. A class EF Core maps as owned is part of its owner and needs no marker. See [Authorization guide - Entities a Query Model Reaches](/docs/security/authorization-rules#entities-a-query-model-reaches).

See the [Authorization guide - Per-Model Authorization](/docs/security/authorization-rules#per-model-authorization) for the full semantics table and limitations (a property cannot be gated on its own, though a resolver method can; no row-level filtering).

### Name derivation

When `Name` is null, the field name is derived automatically:

1. Pluralize the class name (naive English rules: `Player` → `Players`, `Match` → `Matches`, `Category` → `Categories`)
2. camelCase the result (`Players` → `players`)

Override with `Name` for cases where the automatic pluralization is incorrect:

```csharp fragment
[TraxQueryModel(Name = "people")]
public class Person { ... }
```

#### Name collisions

Every field under `discover`, `dispatch` and their namespaces has exactly one owner. When two surfaces would put a field of the same name in the same place, the host refuses to start and names both: a query model and a `[TraxQuery]` train (`Team` and `ITeamsTrain` both make `teams`), one entity exposed by two `DbContext`s, a namespace and a model of the same name, or a type extension that adds a field Trax or another extension already adds. HotChocolate would otherwise merge the two into one field and keep whichever resolver it built last. Give one of them its own name: `Name` on `[TraxQueryModel]`, `[TraxQuery]` or `[TraxMutation]`, a different `Namespace`, or a different method name on the extension.

### Custom filter and sort types

By default, Trax generates the filter and sort inputs from the entity's exposed field set: every public property, or the narrower set `BindFields = Explicit` or `ExposeAs` declares. When you need to hide properties, rename filter fields, or customize the generated input types, register custom overrides via the builder:

```csharp compile
builder.Services.AddTraxGraphQL(graphql => graphql
    .AddDbContext<GameDbContext>()
    .AddFilterType<Player, PlayerFilterInputType>()
    .AddSortType<Player, PlayerSortInputType>());
```

Create the custom types by extending `FilterInputType<TEntity>` or `SortInputType<TEntity>`:

```csharp fragment
public class PlayerFilterInputType : FilterInputType<Player>
{
    protected override void Configure(IFilterInputTypeDescriptor<Player> descriptor)
    {
        // Hide internal properties from the schema
        descriptor.Field(x => x.InternalMappedId).Ignore();

        // Rename a property for the public API
        descriptor.Field(x => x.MappedId).Name("playerId");
    }
}

public class PlayerSortInputType : SortInputType<Player>
{
    protected override void Configure(ISortInputTypeDescriptor<Player> descriptor)
    {
        descriptor.Field(x => x.InternalMappedId).Ignore();
        descriptor.Field(x => x.MappedId).Name("playerId");
    }
}
```

When an override is registered, it replaces the default for that entity only. Entities without overrides continue to use the auto-generated types.

### Case-insensitive filtering

The auto-generated string filters (`contains`, `eq`, `startsWith`, ...) are case-sensitive, since they map to plain `LIKE` / `=` on a deterministic collation. To add case-insensitive operators, opt in with `ConfigureFiltering`:

```csharp compile
builder.Services.AddTraxGraphQL(graphql => graphql
    .AddDbContext<GameDbContext>()
    .ConfigureFiltering(filter => filter.AddCaseInsensitiveStringOperations()));
```

This adds `icontains` (case-insensitive substring) and `ieq` (case-insensitive equality) to every string filter input, including `ExposeAs`-projected and custom filter types. The existing case-sensitive operators are unchanged; a client opts in per query by choosing the operator. See [ConfigureFiltering](/docs/sdk-reference/graphql-api/configure-filtering) for the translation, indexing, and extension details.

### Scalar collections (PostgreSQL arrays)

A property typed as a collection of scalars (`Badge[]`, `string[]`, `List<int>`) maps to a
PostgreSQL array column and is filtered with array containment. This fits a small bounded
set of values that carries no data of its own, such as roles or feature flags on a row.
If the membership itself needs fields (`GrantedAt`, `GrantedBy`), use a junction table
instead and expose that as its own query model.

```csharp compile
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

public enum Badge { Founder, Veteran, Champion }

[TraxQueryModel(Namespace = "players")]
[Table("player_records", Schema = "game")]
public class PlayerRecord
{
    [Key]
    [Column("id")]
    public long Id { get; set; }

    [Column("badges")]
    public Badge[] Badges { get; set; } = [];
}
```

The DbContext maps the enum and declares the index. Both matter, for different reasons
(see [The GIN index declaration changes the SQL](#the-gin-index-declaration-changes-the-sql)):

```csharp fragment
protected override void OnConfiguring(DbContextOptionsBuilder options) =>
    options.UseNpgsql(connectionString, npgsql => npgsql.MapEnum<Badge>("badge", "game"));

protected override void OnModelCreating(ModelBuilder modelBuilder)
{
    modelBuilder.HasPostgresEnum<Badge>(schema: "game");
    modelBuilder.Entity<PlayerRecord>().HasIndex(x => x.Badges).HasMethod("gin");
}
```

The column and its index are created by a migration, like any other table.

#### Generated filter surface

The schema exposes the enum by name and the collection as a list filter:

```graphql
enum Badge { FOUNDER, VETERAN, CHAMPION }

input ListBadgeElementFilterInput {
  all: BadgeElementFilterInput
  none: BadgeElementFilterInput
  some: BadgeElementFilterInput
  any: Boolean
}

input BadgeElementFilterInput {
  eq: Badge
  in: [Badge!]
  nin: [Badge!]
}
```

A collection of a nullable scalar (`int?[]`, `Badge?[]`) shares the element input of its
underlying type, so it has no `neq` either; `eq: null` matches an element that is null.

Set membership is expressed with the standard list operators, and each one reaches
PostgreSQL as an array operator a GIN index can serve:

| Query | SQL | Uses GIN |
|-------|-----|----------|
| `badges: { some: { eq: CHAMPION } }` | `badges @> ARRAY[$v]` | Yes |
| `badges: { some: { in: [A, B] } }` | `badges && ARRAY[$v]` | Yes |
| `and: [{ badges: { some: { eq: A } } }, { badges: { some: { eq: B } } }]` | `badges @> ARRAY[$a] AND badges @> ARRAY[$b]` | Yes |
| `badges: { all: { in: [A, B] } }` | `badges <@ ARRAY[$v]` | Yes |
| `badges: { none: { eq: A } }` | `NOT (badges @> ARRAY[$v])` | No, negated |
| `badges: { any: false }` | `cardinality(badges) = 0` | No |

Those first three cover "contains", "contains any" and "contains all" respectively. There
is no separate `contains` operator, because `some: { eq: }` already compiles to exactly
the containment operator a hand-written one would emit.

```graphql
query PlayersHoldingBothBadges {
  discover {
    players {
      playerRecords(
        where: {
          and: [
            { badges: { some: { eq: CHAMPION } } }
            { badges: { some: { eq: VETERAN } } }
          ]
        }
      ) {
        totalCount
        nodes { id badges }
      }
    }
  }
}
```

#### The GIN index declaration changes the SQL

`HasIndex(...).HasMethod("gin")` does more than describe the database. Npgsql reads it
when it compiles a single-value membership filter and picks a different operator:

| EF model | `some: { eq: X }` compiles to | Plan |
|----------|-------------------------------|------|
| `HasIndex(x => x.Badges).HasMethod("gin")` | `badges @> ARRAY[$v]` | Index scan |
| No index declared | `$v = ANY(badges)` | Sequential scan, no index can serve it |

Both return identical rows, and the GraphQL schema, the query and the response are the
same either way. Only the plan differs, so the omission stays invisible until the table
grows. Trax logs a warning at startup for any filterable scalar collection with no GIN
index declared in the EF model, naming the property and the fix. The multi-value
operators (`some: { in: }`, `all: { in: }`) compile to `&&` and `<@` either way and are
unaffected, so a collection filtered only those ways does not need the declaration.

The collection type is not what decides this. `Badge[]` and `List<Badge>` both map to the
same array column and behave identically; only the index declaration matters.

#### `neq` is not available inside a collection

The element filter offers `eq`, `in` and `nin` but not `neq`. Inside a collection, `neq`
lowers to `Any(x => x != value)` over a primitive collection, which no EF Core provider
can translate, so it would pass GraphQL validation and then fail at execution. Trax
removes it from the element input so the query is rejected up front instead.

Scalar properties are unaffected and keep `neq`:

```graphql
# Rejected: `neq` does not exist on the element input.
where: { badges: { some: { neq: CHAMPION } } }

# Fine: `tier` is a scalar enum property, not a collection.
where: { tier: { neq: CHAMPION } }
```

The one filter this costs is `all: { neq: X }`, which did translate. `none: { eq: X }` is
exactly equivalent and still available.

## Examples

An entity, its context, and the registration:

```csharp compile
[TraxAuthorize]
[TraxQueryModel(Description = "Player profiles")]
public class PlayerProfile
{
    public long Id { get; set; }
    public string PlayerId { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public int Rating { get; set; }
}

public class ProfileDbContext(DbContextOptions<ProfileDbContext> options) : DbContext(options)
{
    public DbSet<PlayerProfile> PlayerProfiles { get; set; } = null!;
}
```

```csharp compile
builder.Services.AddTraxGraphQL(graphql => graphql
    .AddDbContext<GameDbContext>()
    .AddDbContext<InventoryDbContext>());
```

The field the first entity produces, `playerProfiles` under `discover`:

```graphql
query {
  discover {
    playerProfiles(first: 10, where: { rating: { gte: 1500 } }, order: { rating: DESC }) {
      nodes { playerId displayName rating }
      pageInfo { hasNextPage endCursor }
      totalCount
    }
  }
}
```

## See also

- [Expose an entity as a query model](/docs/api/expose-an-entity-as-a-query-model)
- [Query models and query trains](/docs/api/query-models-and-query-trains)
- [AddTraxGraphQL](/docs/sdk-reference/graphql-api/add-trax-graphql)
- [ConfigureFiltering](/docs/sdk-reference/graphql-api/configure-filtering)
- [Cross-schema data loaders](/docs/sdk-reference/graphql-api/cross-schema-data-loaders)
- [Authorization: Per-Model Authorization](/docs/security/authorization-rules#per-model-authorization)
