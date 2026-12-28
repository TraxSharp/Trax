---
title: PersistedOperationsBuilder
description: "Reference for PersistedOperationsBuilder: enforcement, the allowlist, node invalidation, caching, the management gate and machine document retention."
type: reference
area: api
parent: Persisted Operations
grand_parent: SDK Reference
nav_order: 2
package: Trax.Api.GraphQL.PersistedOperations
namespace: Trax.Api.GraphQL.PersistedOperations.Configuration
source:
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Configuration/PersistedOperationsBuilder.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Configuration/PersistedOperationsBuilder.Enforcement.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Configuration/PersistedOperationsBuilder.Allowlist.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Configuration/PersistedOperationsBuilder.Broadcasting.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Configuration/PersistedOperationsBuilder.Cache.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Configuration/CacheOptions.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Configuration/PersistedOperationsBuilder.Management.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Configuration/PersistedOperationsBuilder.MachineDocuments.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Configuration/PersistedOperationsBuilder.Database.cs
  - Trax.Api/src/Trax.Api.GraphQL.PersistedOperations/Configuration/PersistedOperationsBuilder.Build.cs
---

# PersistedOperationsBuilder

The options passed to [UsePersistedOperations](/docs/sdk-reference/persisted-operations/use-persisted-operations). Every method returns the builder.

## Signature

```csharp fragment
public sealed partial class PersistedOperationsBuilder
{
    public PersistedOperationsBuilder RequirePersisted(bool require = true);
    public PersistedOperationsBuilder LogNonPersistedRequests(bool log = true);
    public PersistedOperationsBuilder RequirePersistedOutsideDevelopment(
        IHostEnvironment environment,
        IConfiguration configuration
    );
    public PersistedOperationsBuilder AllowOperations(params string[] operationNames);
    public PersistedOperationsBuilder AllowOperationsMatching(Func<string, bool> predicate);
    public PersistedOperationsBuilder AllowIntrospection();
    public PersistedOperationsBuilder DisableIntrospection();
    public PersistedOperationsBuilder WithInMemoryCache(Action<CacheOptions>? configure = null);
    public PersistedOperationsBuilder WithCacheMaxAge(TimeSpan maxAge);
    public PersistedOperationsBuilder UseRabbitMqInvalidation(
        string connectionString,
        Action<RabbitMqInvalidationOptions> configure
    );
    public PersistedOperationsBuilder UseRabbitMqInvalidation(string connectionString);
    public PersistedOperationsBuilder UseRabbitMqInvalidation(
        IConfiguration configuration,
        Action<RabbitMqInvalidationOptions> configure,
        string name = "RabbitMq"
    );
    public PersistedOperationsBuilder SingleNode();
    public PersistedOperationsBuilder GateManagement(string? policy = null, string? roles = null);
    public PersistedOperationsBuilder GateManagementToAuthenticatedUsers();
    public PersistedOperationsBuilder KeepOlderMachineDocumentsFor(TimeSpan grace);
    public PersistedOperationsBuilder ClientDocuments(string path);
    public PersistedOperationsBuilder UseDatabase(string connectionString); // obsolete
}

public sealed class CacheOptions
{
    public TimeSpan? Ttl { get; }
    public CacheOptions WithTtl(TimeSpan ttl);
}

public sealed class RabbitMqInvalidationOptions
{
    public const int MinimumSigningKeyLength = 32;
    public byte[]? SigningKey { get; set; }
    public IList<byte[]> PreviousSigningKeys { get; set; }
    public TimeSpan MaxClockSkew { get; set; }
    public bool AllowInsecureTransport { get; set; }
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public bool UnsignedMessagesAllowed { get; }
    public RabbitMqInvalidationOptions AllowUnsignedMessages();
}
```

## Members

| Method | Default | Purpose |
|---|---|---|
| `RequirePersisted(bool require = true)` | `true` | Refuse inline documents. `false` is shadow mode, which needs `LogNonPersistedRequests(true)`. |
| `LogNonPersistedRequests(bool log = true)` | `false` | Log every inline-document request at Information. |
| `RequirePersistedOutsideDevelopment(IHostEnvironment environment, IConfiguration configuration)` | none | The usual posture in one call. Outside Development it is `RequirePersisted(true)` and the setting below is not read; an unset environment is Production. In Development `PersistedOperations:Require` decides, defaulting to `true`. When enforcement ends up off it also calls `LogNonPersistedRequests(true)`, and the startup report warns. Throws `ArgumentNullException` for a null argument. |
| `AllowOperations(params string[] names)` | empty | Operation names that bypass enforcement. Case-sensitive. Matched against the caller-supplied `operationName`, not the document: a convenience for developer tools, not a security control. With `RequirePersisted(true)` the host starts only in Development. |
| `AllowOperationsMatching(Func<string, bool>)` | empty | Predicate form, such as `id => id.StartsWith("dev_")`. The predicate sees the caller-supplied `operationName` (or `documentId`), never the document. With `RequirePersisted(true)` the host starts only in Development. |
| `AllowIntrospection()` | follows enforcement | Let a document that selects only `__schema`, `__type` or `__typename` through enforcement. Without it introspection passes only while enforcement is off. Whether the caller may read the schema at all is still decided by [AllowIntrospection on the GraphQL builder](/docs/sdk-reference/graphql-api/add-trax-graphql), which refuses outside Development unless given a predicate. |
| `DisableIntrospection()` | follows enforcement | Refuse inline introspection like any other inline document, also with enforcement off. Under enforcement this is already the default. |
| `WithInMemoryCache(Action<CacheOptions>?)` | no cache | Cache the store's lookups in `IMemoryCache`, under the document and prepared-operation caches, which are always on. Without it the database is read when a node first serves an id, after a change empties those caches, and when an entry reaches its maximum age. |
| `WithCacheMaxAge(TimeSpan maxAge)` | 5 minutes | The longest any cache on a node keeps a persisted operation, counted from when its document was read from the database. The backstop for a change that did not reach the node: it serves what it cached for at most this long, then reads the store again. Must be positive. |
| `UseRabbitMqInvalidation(string connectionString, Action<RabbitMqInvalidationOptions> configure)` | none | Broadcast every change over a RabbitMQ fanout so every node empties its caches, each message signed with the key `configure` sets. Required when more than one node serves the endpoint. Works with or without `WithInMemoryCache()`. A publish the broker does not confirm is reported as `CHANGE_NOT_BROADCAST`. See [Signing and transport](#signing-and-transport). |
| `UseRabbitMqInvalidation(string connectionString)` | none | The same broker with no key set, which refuses the start until one is set through the overload above. |
| `UseRabbitMqInvalidation(IConfiguration configuration, Action<RabbitMqInvalidationOptions> configure, string name = "RabbitMq")` | none | The first overload, with the broker read from configuration: `ConnectionStrings:{name}` when it is set, otherwise `{name}:Host` and `{name}:Port` (default 5672) over plain `amqp://`, with `{name}:UserName` and `{name}:Password` in place of any user and password in the URI. These are the settings [UseRabbitMq](/docs/sdk-reference/configuration/use-rabbit-mq#reading-the-broker-from-configuration) reads, and the ones `trax deploy` sets on compose and Kubernetes. Throws `ArgumentException` when neither the URI nor the host is set. |
| `SingleNode()` | none | Declare that one process serves the endpoint and writes the store, so no broadcast is needed. |
| `GateManagement(string? policy = null, string? roles = null)` | not served | Serve the [management fields](/docs/sdk-reference/persisted-operations/management-mutations), `persistedOperations { ... }` at the root, behind `@authorize` with this policy or these roles. A comma-separated `roles` list is any of; repeated calls are all of. A policy or roles is required. Without this call or the next, the fields are not in the schema. |
| `GateManagementToAuthenticatedUsers()` | not served | Serve the management fields to any authenticated caller. On a host with public sign-up that is anyone, so prefer `GateManagement`. |
| `KeepOlderMachineDocumentsFor(TimeSpan grace)` | 7 days | How long a version of the [generated documents](/docs/sdk-reference/graphql-api/machines#persisted-documents) stays active once no node registers it, older or newer. Each node registers its own documents when it starts and again every hour (at most a quarter of this) while it runs, so a node still running another version keeps serving its documents; a version no node has registered for this long is deactivated. Must be positive. The same period applies to [client documents](/docs/api/fetch-only-what-a-component-needs). |
| `ClientDocuments(string path)` | none | Register the documents a frontend wrote, from the `trax.documents.json` that `trax client --documents` writes, when the host starts. `path` resolves against the content root; repeated calls add files. Each document is one named query or mutation of exposed trains under `dispatch` or `discover`, with no directive, and must pass the host's own validation. A missing or malformed file, a name used twice, or a document breaking either rule refuses the start, naming it. Each is stored under `trax_client_<name>_<hash of its text>`; a version a frontend no longer holds keeps running while it validates, until no node has registered it for the grace period above. A host that builds no `trax` schema, because its `AddTraxGraphQL` has only [contract schemas](/docs/sdk-reference/graphql-api/add-contract-schema), refuses the start when it names client documents. |

`UseDatabase(string)` is obsolete, hidden from IntelliSense, and does nothing beyond throwing `ArgumentException` for a blank string: storage reads and writes `trax.persisted_operation` through the Trax data context that `AddEffects(e => e.UsePostgres(...))` registers.

## CacheOptions

| Method | Default | Purpose |
|---|---|---|
| `WithTtl(TimeSpan ttl)` | the maximum age | Entry lifetime for the Trax lookup cache, read back from `Ttl`. Must be positive (`ArgumentOutOfRangeException`) and may not exceed `WithCacheMaxAge` (`InvalidOperationException` when the options are built). |

## Signing and transport

A message on the invalidation exchange empties a node's caches, so the broadcast is signed. Every
node and every uploader (`AddPersistedOperationStore`) sets the same key, and each message carries a
`trax-signature` header: HMAC-SHA256 over the body, the exchange, a timestamp and a message id. The
header has the format [UseRabbitMq](/docs/sdk-reference/configuration/use-rabbit-mq#signing-and-transport)
uses for train events, but the MAC is tagged for invalidations, so a train event never verifies as
an invalidation even when both use the same key. A node drops a message delivered from any exchange
but the one it subscribed to, then checks the signature before it reads the body and drops a
message that is unsigned, signed with a key it does not hold, further than `MaxClockSkew` from its
clock, or a repeat of one it already accepted within that window (it remembers up to 100,000 ids),
logging a warning at most once a minute.

| `RabbitMqInvalidationOptions` | Default | Purpose |
|---|---|---|
| `SigningKey` | `null` | The shared key, at least `MinimumSigningKeyLength` (32) bytes. Required unless `AllowUnsignedMessages()` is called. |
| `PreviousSigningKeys` | empty | Keys a message may also be signed with while the shared key rotates, each at least 32 bytes. Messages are always published with `SigningKey`. Needs a `SigningKey`. Rotate a key in three deployments: add the new key here everywhere, make it the current key with the old one here, then remove the old one. |
| `MaxClockSkew` | 5 minutes | How far a message's timestamp may be from the receiving node's clock, either way, and how long an accepted message id is remembered. Must be positive and at most one hour. |
| `AllowUnsignedMessages()` | off | Publish unsigned and accept messages without a signature when no key is set. The receiver logs a warning when it starts. Only for a broker no one else can publish to. Read back from `UnsignedMessagesAllowed`. |
| `UserName` | `null` | The broker user, in place of the one in the connection string. |
| `Password` | `null` | The broker password, in place of the one in the connection string. Taken as it is: a `/`, `@`, `:` or `;` in it needs no encoding. |
| `AllowInsecureTransport` | `false` | Accept plain `amqp://` to a broker that is not loopback. Without it such a URI refuses the start, since the broker credentials and every message would cross the network in cleartext. The receiver logs a warning when it is what lets the connection through. |

```csharp compile
services.AddTraxGraphQL(graphql => graphql
    .UsePersistedOperations(opts => opts
        .UseRabbitMqInvalidation(
            "amqps://trax:secret@rabbitmq.internal:5671/",
            o => o.SigningKey = Convert.FromBase64String(configuration["Trax:InvalidationSigningKey"]!)
        )
    )
);
```

## Behavior

- Exactly one of `SingleNode()` and `UseRabbitMqInvalidation(...)` is required. See [One node or many](/docs/api/persisted-operations#one-node-or-many).
- `GateManagement` throws `InvalidOperationException` with neither a policy nor roles, or with a role list that holds only separators. A policy it names that is not registered with `AddAuthorization` fails startup.
- `ClientDocuments` throws `ArgumentException` for a blank path.
- With `UseRabbitMqInvalidation`, building the options throws `InvalidOperationException` without a
  `SigningKey` (unless `AllowUnsignedMessages()`), with one shorter than 32 bytes, or for plain
  `amqp://` to a host that is not loopback without `AllowInsecureTransport`.
- `UseRabbitMqInvalidation` throws `ArgumentException` for a blank connection string; `WithCacheMaxAge` and `KeepOlderMachineDocumentsFor` throw `ArgumentOutOfRangeException` for a value that is not positive; a second `WithInMemoryCache` throws `InvalidOperationException`.
- The remaining checks run when `UsePersistedOperations` builds the options and throw `InvalidOperationException`; the [UsePersistedOperations validation table](/docs/sdk-reference/persisted-operations/use-persisted-operations#validation) lists them.
- With `RequirePersisted(true)`, a host that declares `AllowOperations` or `AllowOperationsMatching` fails at startup outside Development.
- What the allowlist does and does not protect: [Allowlist and dev carve-outs](/docs/api/persisted-operations#allowlist-and-dev-carve-outs).

## Example

The posture most hosts want, with the setting read in Development only:

```csharp compile
builder.Services.AddTraxGraphQL(graphql => graphql
    .UsePersistedOperations(opts => opts
        .RequirePersistedOutsideDevelopment(builder.Environment, builder.Configuration)
        .SingleNode()
    )
);
```

Every option spelled out:

```csharp compile
services.AddTraxGraphQL(graphql => graphql
    .UsePersistedOperations(opts => opts
        .RequirePersisted(true)
        .LogNonPersistedRequests(true)
        .WithCacheMaxAge(TimeSpan.FromMinutes(5))
        .WithInMemoryCache(c => c.WithTtl(TimeSpan.FromMinutes(2)))
        .UseRabbitMqInvalidation(
            rabbitMqConnectionString,
            o => o.SigningKey = Convert.FromBase64String(configuration["Trax:InvalidationSigningKey"]!)
        )
        .GateManagement(roles: "Deployer")
    )
);
```

## See also

- [UsePersistedOperations](/docs/sdk-reference/persisted-operations/use-persisted-operations)
- [PersistedOperationsOptions](/docs/sdk-reference/persisted-operations/persisted-operations-options)
- [Persisted Operations](/docs/api/persisted-operations)
