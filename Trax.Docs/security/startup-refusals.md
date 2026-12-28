---
title: Startup refusals
description: "Every security posture a Trax host refuses to start with: the cause, when the refusal is raised, how its message begins, and what answers it."
type: reference
area: security
nav_order: 4
source:
  - Trax.Api/src/Trax.Api.GraphQL/Startup
  - Trax.Api/src/Trax.Api.GraphQL/Configuration/ExposureAuthorizationRule.cs
  - Trax.Api/src/Trax.Api.GraphQL/Configuration/ExposureViolation.cs
  - Trax.Api/src/Trax.Api.GraphQL/Configuration/TypeExtensionExposureRule.cs
  - Trax.Api/src/Trax.Api.GraphQL/Configuration/TypeExtensionParentPosture.cs
  - Trax.Api/src/Trax.Api.GraphQL/Configuration/TraxGraphQLBuilder/TraxGraphQLBuilder.Build.cs
  - Trax.Api/src/Trax.Api.GraphQL/Configuration/TraxGraphQLBuilder/TraxGraphQLBuilder.Operations.cs
  - Trax.Api/src/Trax.Api.GraphQL/Authorization/TraxGraphQLAuthPolicyValidator.cs
  - Trax.Api/src/Trax.Api.Auth.ApiKey/DemoApiKeyEnvironmentValidator.cs
  - Trax.Api/src/Trax.Api.Auth.Jwt/DemoJwtKeyEnvironmentValidator.cs
  - Trax.Api/src/Trax.Api.Auth.Jwt/TraxDevTokenIssuerEnvironmentValidator.cs
  - Trax.Api/src/Trax.Api.Auth.Jwt/JwtAuthServiceCollectionExtensions.Configuration.cs
  - Trax.Mediator/src/Trax.Mediator/Services/TrainAuthorization/AuthorizationRegistrationValidator.cs
  - Trax.Api/src/Trax.Api.Dashboard/Extensions/ApiDashboardEndpointExtensions.cs
  - Trax.Api/src/Trax.Api.Dashboard/Configuration/TraxApiDashboardOptions.cs
---

# Startup refusals

A Trax host whose security posture is missing or contradictory does not start. Each refusal is an
`InvalidOperationException` whose message names the offending type, field, policy or call and the
change that answers it. Nothing on this page is a warning: the host stops.

A refusal is raised at one of these points:

| Point | What runs there |
|---|---|
| The builder call | The method itself throws while `Program.cs` registers services, before `builder.Build()`. |
| `AddTraxGraphQL` | The GraphQL builder's `Build()` and the train census, while `AddTraxGraphQL(...)` runs. |
| Host start | A hosted service checks the built container and schema in `StartingAsync`, before the host serves a request. |
| `UseTraxGraphQL` | The endpoint checks the contract schemas' paths while it is mapped. |
| `UseTraxApiDashboard` | The operations console checks its posture while it is mapped, and once more as the endpoint is built at host start. |

## Exposed surfaces

A surface is exposed when it is a `[TraxQuery]` or `[TraxMutation]` train, a `[TraxBroadcast]`
train, a `[TraxQueryModel]` entity, an entity a query model reaches, or a field a type extension
adds. The rule behind these refusals is [Required exposure posture](/docs/security/authorization-rules#required-exposure-posture).

| Cause | Raised | Message begins | Answer |
|---|---|---|---|
| An exposed train with neither `[TraxAuthorize]` nor `[TraxAllowAnonymous]`, on an endpoint without `RequireAuthorization()` | `AddTraxGraphQL` | `Trax GraphQL exposure authorization check failed:`, then one line per train: `GraphQL-exposed train '<type>' is exposed via GraphQL but declares neither ...` (`[TraxBroadcast] train` for a broadcast-only one) | Add one of the two markers, or gate the endpoint |
| A `[TraxQueryModel]` entity with neither marker, on an endpoint without `RequireAuthorization()` | `AddTraxGraphQL` | `[TraxQueryModel] entity '<type>' is exposed via GraphQL but declares neither ...` | Add one of the two markers, or gate the endpoint |
| Both markers on one train or entity, directly or through a base class or interface | `AddTraxGraphQL` | `... '<type>' declares both [TraxAllowAnonymous] and [TraxAuthorize] ...` | Remove one |
| `[TraxAllowAnonymous]` on an exposed train or entity while the builder calls `RequireAuthorization()` | `AddTraxGraphQL` | `... '<type>' declares [TraxAllowAnonymous], but the GraphQL endpoint is gated via RequireAuthorization(). ...` | Remove the attribute, or the endpoint gate |
| `[TraxAuthorize]` with an empty or whitespace `Policy`, or a `Roles` list that holds no role, on a query model | `AddTraxGraphQL` | `[TraxAuthorize] on '<type>' has an empty or whitespace Policy value.` or `[TraxAuthorize(Roles="...")] on '<type>' parsed to zero roles ...` | Name a policy or a role, or drop the argument |
| The same, on a train or one of its interfaces | Host start | As above | As above |
| An entity a query model reaches (a navigation, or a method returning an entity) that is not a query model and declares neither marker, on an endpoint without `RequireAuthorization()` | Host start | `<n> entit(y/ies) reached from a [TraxQueryModel] declare no usable authorization posture ...`, naming every schema coordinate that reaches it | A marker on the entity class, the navigation left out of the model's field set (`BindFields = Explicit` or `ExposeAs`), or an endpoint gate |
| A field a type extension adds to a parent that gives it no gate (a `[TraxAllowAnonymous]` type, a root type, a namespace reached from the root, the `operations` namespace under `AllowAnonymousOperations()`), with no marker of its own | Host start | `<n> GraphQL fields or type extensions cannot be served as declared:` | `[TraxAuthorize]` or `[TraxAllowAnonymous]` on the resolver method or the extension class. See [Fields added by a type extension](/docs/security/authorization-rules#fields-added-by-a-type-extension) |
| Both markers on such a field | Host start | As above | Remove one |
| HotChocolate's `[Authorize]` or `[AllowAnonymous]` on a field a type extension adds, or on the extension class | Host start | As above, then `GraphQL field '<Type.field>' (<resolver>) declares its authorization posture with [Authorize], which Trax does not read. ...` | `[TraxAuthorize]` or `[TraxAllowAnonymous]` |
| The `@authorize` directive Trax put on a gated query model, its entry field or a gated reached entity is missing from the built schema, or one is present on a `[TraxAllowAnonymous]` entity | Host start | `... ConfigureSchema callback has ...` | Remove the `ConfigureSchema` override that replaced the type or directive |

## Policies

| Cause | Raised | Message begins | Answer |
|---|---|---|---|
| `RequireAuthorization(policy)` names a policy that is not registered, or `RequireAuthorization()` is called and no `AddTrax*Auth` call contributed the combined Trax policy | Host start | `AddTraxGraphQL(graphql => graphql.RequireAuthorization(...)) was called, but the authorization policy '<name>' is not registered.` | Register the policy, or an auth scheme |
| A train's `[TraxAuthorize]` names a policy that is not registered | Host start | `<n> authorization polic(y is/ies are) named by a train but not registered:` | `AddAuthorization(o => o.AddPolicy("<name>", ...))`, or correct the name |
| A query model's `[TraxAuthorize]` names a policy that is not registered | Host start | `... references an authorization policy that is not registered.` | As above |
| `GateOperations(policy: ...)`, a type extension's `[TraxAuthorize]`, or any other `@authorize` directive in the built schema names a policy that is not registered | Host start | `... named in the GraphQL schema but not registered:` | As above |

Roles are never checked at startup: Trax has no list of the roles that can exist.

## The operations namespace

| Cause | Raised | Message begins | Answer |
|---|---|---|---|
| `ExposeOperationQueries()` or `ExposeOperationMutations()` with no gate: no `GateOperations(...)`, no `GateOperationsToAuthenticatedUsers()`, no `AllowAnonymousOperations()` | `AddTraxGraphQL` | `ExposeOperationMutations() exposes scheduler-control mutations ... but the namespace carries no gate of its own ...` (`ExposeOperationQueries() exposes the scheduler control plane's read surface ...` when only the queries are exposed) | `GateOperations(policy, roles)`, `GateOperationsToAuthenticatedUsers()`, or `AllowAnonymousOperations()` |
| The same, on an endpoint gated with `RequireAuthorization()` | `AddTraxGraphQL` | `... and the namespace carries no gate of its own. RequireAuthorization() decides who may call the endpoint ...` | `GateOperations(policy, roles)` or `GateOperationsToAuthenticatedUsers()`; the endpoint gate admits the application's users, not its operators |
| `GateOperations()` with neither a policy nor roles | The builder call | `GateOperations() needs a policy or roles: ...` | Name a policy or roles, or call `GateOperationsToAuthenticatedUsers()` |
| `GateOperations(roles: ...)` with a list that names no role (`","`) | The builder call | `GateOperations(roles: "<list>") names no role: ...` | Name one or more roles |
| `GateOperations(...)` with the namespace not exposed | `AddTraxGraphQL` | `GateOperations() was called but the operations namespace is not exposed ...` | Expose it, or remove the call |
| `AllowAnonymousOperations()` with `RequireAuthorization()` | `AddTraxGraphQL` | `AllowAnonymousOperations() was called together with RequireAuthorization(). ...` | Remove `AllowAnonymousOperations()` |
| `AllowAnonymousOperations()` with `GateOperations(...)` | `AddTraxGraphQL` | `AllowAnonymousOperations() was called together with GateOperations(). ...` | Remove one |
| The namespace exposed without `IOperationsService` | Host start | `AddTraxGraphQL() exposes the operations surface (ExposeOperationQueries / ExposeOperationMutations), but IOperationsService is not registered, ...` | `AddScheduler(...)` on the same host |
| The namespace exposed without the mediator's `ITrainExecutionService` | Host start | `AddTraxGraphQL() exposes the operations surface, but ITrainExecutionService is not registered, ...` | `AddMediator(...)` |
| The mutations exposed without `ITraxScheduler` or without an `IJobSubmitter` | Host start | `AddTraxGraphQL() exposes the operations mutations (ExposeOperationMutations), but ITraxScheduler is not registered, ...`, or `... but no IJobSubmitter is registered, ...` | `AddScheduler(...)` |

## Train authorization

| Cause | Raised | Message begins | Answer |
|---|---|---|---|
| A registered train carries `[TraxAuthorize]` and no `ITrainAuthorizationService` is registered | Host start | `One or more registered trains declare [TraxAuthorize] but no ITrainAuthorizationService is registered in the DI container. ...`, ending with the trains | `AddTraxGraphQL()` or `AddTraxApi()` registers the default; a host that serves no submissions calls [`AllowMissingAuthorizationService()`](/docs/security/authorization-rules#opting-out-for-scheduler-only-hosts) |
| A junction takes `TraxPrincipal` in its constructor and nothing registers it (every `AddTrax*Auth` call was skipped) | Host start | `<n> of <m> registered trains cannot run:`, naming the junction and `Trax.Api.Auth.TraxPrincipal` | `services.AddTraxPrincipalAccessor()`. See [Injecting TraxPrincipal](/docs/security/inject-the-current-principal) |

## Credentials

| Cause | Raised | Message begins | Answer |
|---|---|---|---|
| An API key containing `do-not-use-in-production` registered with `keys.Add(...)`, outside Development | Host start | `AddTraxApiKeyAuth() registered a key containing 'do-not-use-in-production', which marks a published demo key, ...` | Register demo keys only inside `IsDevelopment()`; elsewhere `AddHashed(...)` or a resolver |
| An API key shorter than 32 characters registered with `keys.Add(...)`, outside Development | Host start | `AddTraxApiKeyAuth() registered a key shorter than 32 characters, and the environment is '<name>'. ...` | Keys of at least 32 random characters, from a secret store through `AddHashed(...)` or a resolver |
| `AddTraxTailscaleAuth` on a host whose `Trax:Deploy:Exposure` is not `tailnet`, in any environment | Host start | `AddTraxTailscaleAuth() trusts Tailscale identity headers, and this host's exposure is ...` | Deploy the hub with `"exposure": "tailnet"`, which sets it. See [Tailnet sign-in](/docs/security/tailnet-sign-in) |
| `AddTraxTailscaleAuth` with no proxy secret, or one shorter than 32 characters | Host start | `AddTraxTailscaleAuth() needs the proxy's secret, of at least 32 characters, ...` | `trax deploy` sets `Trax__Deploy__ProxySecret` on an exposed hub |
| `AddTraxTailscaleAuth` with a default CORS policy that lets any origin in (`AllowAnyOrigin()`, or a predicate that admits an origin nobody serves) | Host start | `AddTraxTailscaleAuth() signs in whoever's device sent a request, and the default CORS policy lets any origin in ...` | Name the origins with `WithOrigins(...)`. See [AddTraxTailscaleAuth](/docs/sdk-reference/api-auth/add-trax-tailscale-auth#the-login-is-an-ambient-credential) |
| `AddTraxTailscaleAuth` with an `AllowedOrigins` value that is not an origin | Host start | `AddTraxTailscaleAuth() AllowedOrigins holds a value that is not an origin ...` | Give a scheme and host, with a port if it is not the default: `https://app.example.com`. See [AddTraxTailscaleAuth](/docs/sdk-reference/api-auth/add-trax-tailscale-auth) |
| A JWT bearer scheme whose signing key contains `do-not-use-in-production`, outside Development, however the key was set | Host start | `The JWT bearer scheme '<scheme>' validates tokens with a signing key containing 'do-not-use-in-production', ...` | Load the key from a secret store, or `UseAuthority(...)` |
| `AddTraxJwtAuth(configuration, environment)` outside Development with `Auth:Authority` or `Auth:Audience` unset | The builder call | `Auth:Authority is not set, and the environment is '<environment>'. ...` | Set both settings for the identity provider |
| A `TraxDevTokenIssuer` registered, outside Development: `AddTraxJwtAuth(configuration, environment)` was given an environment other than the host's | Host start | `The Development token issuer is registered, and the environment is '<environment>'. ...` | Pass the host's own `builder.Environment` |
| A JWT bearer scheme that fetches its authority's metadata and keys without requiring HTTPS (`AllowHttpMetadata()`, or `RequireHttpsMetadata = false` however it was set), outside Development | Host start | `The JWT bearer scheme '<scheme>' fetches its authority's metadata and signing keys without requiring HTTPS ...` | Serve the authority over HTTPS and remove `AllowHttpMetadata()`. See [AddTraxJwtAuth](/docs/sdk-reference/api-auth/add-trax-jwt-auth#http-metadata-starts-only-in-development) |
| The same for an OpenID Connect scheme and its provider | Host start | `The OpenID Connect scheme '<scheme>' fetches its provider's metadata and signing keys without requiring HTTPS ...` | Serve the provider over HTTPS and remove `AllowHttpMetadata()`. See [AddTraxOidcAuth](/docs/sdk-reference/api-auth/add-trax-oidc-auth) |

A key fetched from an authority's JWKS, or produced by an `IssuerSigningKeyResolver`, does not exist
at startup and is not checked.

## Registration order

`AddTraxGraphQL()` checks the posture of the trains, machines and views registered before it and builds
the schema from them, so one registered after it would be served unchecked or not at all. See
[Registration order](/docs/reference/registration-order).

| Cause | Raised | Message begins | Answer |
|---|---|---|---|
| A `[TraxQuery]`, `[TraxMutation]` or `[TraxBroadcast]` train registered after `AddTraxGraphQL()` | Host start | `These trains are exposed to GraphQL but were registered after AddTraxGraphQL(), ...` | Register them before `AddTraxGraphQL()`, for example inside `AddTrax(...)` |
| A `[TraxMachine]` machine registered after `AddTraxGraphQL()`, or through a factory, so the schema has no `machines` root | Host start | `These machines are marked [TraxMachine], but AddTraxGraphQL() saw none of them, ...` | Register the machines before `AddTraxGraphQL()`, by their type or as an instance |
| Views of machines served from features registered after `AddTraxGraphQL()`, so the schema has no `views` root | Host start | `These views of machines served from features are registered, but AddTraxGraphQL() saw none of them, ...` | Register the machines directory before `AddTraxGraphQL()` |

## Persisted operations

| Cause | Raised | Message begins | Answer |
|---|---|---|---|
| `RequirePersisted(true)` with an allowlist (`AllowOperations` or `AllowOperationsMatching`), outside Development | Host start | `UsePersistedOperations requires persisted operations and declares an allowlist ...` | Persist the documents that must run and send them by id, or declare the allowlist only in Development. See [Allowlist and dev carve-outs](/docs/api/persisted-operations#allowlist-and-dev-carve-outs) |
| `AddPersistedOperationStore` declares a management gate other than the one `UsePersistedOperations` declares | Host start | `AddPersistedOperationStore declares the management gate <gate> and UsePersistedOperations declares <gate>, ...` | Declare the gate on `UsePersistedOperations` and remove `GateManagement` from the store |
| Machines exposed through the typed GraphQL surface without persisted operations | Host start | `AddStateMachines exposes '<machine>' through the typed GraphQL surface, but persisted operations are not configured. ...` | `UsePersistedOperations(po => po.SingleNode())` on one node, or `po.UseRabbitMqInvalidation(...)` on more |
| `UseRabbitMqInvalidation` with no `SigningKey` and no `AllowUnsignedMessages()`, or a key shorter than 32 bytes | `AddTraxGraphQL` | `UseRabbitMqInvalidation requires a SigningKey of at least 32 bytes, ...` or `RabbitMqInvalidationOptions.SigningKey must be at least 32 bytes ...` | A shared key of 32 random bytes on every node and uploader. See [Signing and transport](/docs/sdk-reference/persisted-operations/persisted-operations-builder#signing-and-transport) |
| `PreviousSigningKeys` without a `SigningKey`, or one of them shorter than 32 bytes | `AddTraxGraphQL` | `RabbitMqInvalidationOptions.PreviousSigningKeys verify only beside a current SigningKey; ...` or `Every one of RabbitMqInvalidationOptions.PreviousSigningKeys must be at least 32 bytes.` | Set `SigningKey`, and give every previous key 32 bytes or more |
| `MaxClockSkew` not positive, or longer than one hour | `AddTraxGraphQL` | `RabbitMqInvalidationOptions.MaxClockSkew must be ...` | A skew above zero and at most one hour |
| A plain `amqp://` broker that is not on this machine, without `AllowInsecureTransport` | `AddTraxGraphQL` | `The RabbitMQ broker <host> is not reached over TLS, ...` | An `amqps://` URI, or `AllowInsecureTransport` when the network to the broker is trusted |

## Contract schemas

A [contract schema](/docs/sdk-reference/graphql-api/add-contract-schema) is checked with every problem
named at once; the rows here are the ones about posture. Its
[Startup checks](/docs/sdk-reference/graphql-api/add-contract-schema#startup-checks) list the rest.

| Cause | Raised | Message begins | Answer |
|---|---|---|---|
| A contract train with neither `[TraxAuthorize]` nor `[TraxAllowAnonymous]` on a contract with no `RequireAuthorization`, with both, or with `[TraxAllowAnonymous]` on a gated contract | `AddTraxGraphQL` | `The contract schema '<name>' (<source>) cannot be served as written:`, then `<coordinate>: contract-schema train '<type>' ...` | Add one marker, remove one, or gate the contract |
| An idempotent field whose train is `[TraxAllowAnonymous]` | `AddTraxGraphQL` | As above, then `<coordinate> is idempotent, but its train <type> is [TraxAllowAnonymous]: ...` | Mark the train `[TraxAuthorize]`, or drop `.Idempotent(...)` |
| A contract at the trax schema's route prefix or the operations console's path | `UseTraxGraphQL` | `The contract schema '<name>' is at '<path>', where UseTraxGraphQL maps the trax schema. ...` or `... where UseTraxApiDashboard maps the operations console. ...` | Give the contract a path of its own with `At(...)` |

## Brokers and the database

| Cause | Raised | Message begins | Answer |
|---|---|---|---|
| `UseRabbitMq` with no `SigningKey` and no `AllowUnsignedMessages()`, or a key shorter than 32 bytes | The builder call | `RabbitMqBroadcasterOptions requires a SigningKey of at least 32 bytes, ...` or `RabbitMqBroadcasterOptions.SigningKey must be at least 32 bytes ...` | A key of 32 random bytes shared by every process on the exchange. See [Signing and transport](/docs/sdk-reference/configuration/use-rabbit-mq#signing-and-transport) |
| `PreviousSigningKeys` without a `SigningKey`, or one of them shorter than 32 bytes | The builder call | `RabbitMqBroadcasterOptions.PreviousSigningKeys verify only beside a current SigningKey; ...` or `Every one of RabbitMqBroadcasterOptions.PreviousSigningKeys must be at least 32 bytes.` | Set `SigningKey`, and give every previous key 32 bytes or more |
| `MaxClockSkew` not positive, or longer than one hour | The builder call | `RabbitMqBroadcasterOptions.MaxClockSkew must be ...` | A skew above zero and at most one hour |
| A plain `amqp://` broker that is not on this machine, without `AllowInsecureTransport` | The builder call | `The RabbitMQ broker <host> is not reached over TLS, ...` | An `amqps://` URI, or `AllowInsecureTransport` when the network to the broker is trusted |
| `UsePostgres` with a server that is not on this machine and an SSL mode below `VerifyCA` | The builder call | `The Postgres server <host> is not reached over a verified TLS connection, ...` | `SSL Mode=VerifyFull` (or `VerifyCA`) in the connection string; or, on a trusted network, `AllowInsecurePostgresTransport()` before `UsePostgres`, or `TRAX_POSTGRES_INSECURE_TRANSPORT=allow`. See [UsePostgres](/docs/sdk-reference/configuration/use-postgres) |

## Subscriptions

| Cause | Raised | Message begins | Answer |
|---|---|---|---|
| The socket interceptor for the Trax schema has been replaced by HotChocolate's default, which accepts every `connection_init` | Host start | `<scheme> is registered, but the subscription socket interceptor for the Trax schema is HotChocolate's default, which accepts every connection_init. ...` | Remove the replacement, or register your own interceptor type with `ConfigureSchema(b => b.AddSocketSessionInterceptor<T>())` |

## The operations console

| Cause | Raised | Message begins | Answer |
|---|---|---|---|
| `AddTraxGraphQL()` was not called | `UseTraxApiDashboard` | `UseTraxApiDashboard() requires AddTraxGraphQL(): the dashboard reads and changes everything through the Trax GraphQL endpoint. ...` | Call `AddTraxGraphQL(...)` before `builder.Build()` and map it with `UseTraxGraphQL()` |
| `AddTraxGraphQL()` does not expose the operations namespace | `UseTraxApiDashboard` | `UseTraxApiDashboard() requires the GraphQL operations namespace, which every page of the dashboard reads, and AddTraxGraphQL() does not expose it. ...` | Call `ExposeOperationQueries()`, and `ExposeOperationMutations()` for the actions, with a gate (`GateOperations(...)` or `GateOperationsToAuthenticatedUsers()`) |
| The build of `Trax.Api.Dashboard` carries no app (a build from the repository without the ClientApp's npm packages) | `UseTraxApiDashboard` | `This build of Trax.Api.Dashboard carries no app. ...` | Use the package from nuget.org, or run `npm ci --ignore-scripts` in `Trax.Api/src/Trax.Api.Dashboard/ClientApp` and build again |
| `UseTraxApiDashboard()` called after the host started, when the console's persisted documents have already been registered | `UseTraxApiDashboard` | `UseTraxApiDashboard() was called after the host started, when the operations console's documents have already been registered, so they would never be. ...` | Call it while configuring the app, before `app.Run()` or `app.StartAsync()` |
| The host has no `DiagnosticListener` (not an ASP.NET Core host) | `UseTraxApiDashboard` | `UseTraxApiDashboard() needs the host's DiagnosticListener, which ASP.NET Core registers, ...` | Map it on an ASP.NET Core host |
| No posture: no `RequirePolicy(...)`, `RequireRoles(...)` or `AllowAnonymousShell()` | `UseTraxApiDashboard` | `UseTraxApiDashboard() needs to know who may load the dashboard, ...` | Choose one |
| `AllowAnonymousShell()` together with `RequirePolicy(...)` or `RequireRoles(...)` | The options call | `AllowAnonymousShell() and RequirePolicy()/RequireRoles() contradict each other: ...` | Remove one |
| `AllowAnonymousShell()` together with `HostAuthenticates()` | The options call | `AllowAnonymousShell() and HostAuthenticates() contradict each other: ...` | Remove one |
| `RequirePolicy(name)` names a policy that is not registered | `UseTraxApiDashboard` | `The dashboard requires the authorization policy '<name>', which is not registered. ...` | Register the policy |
| The console is gated but no authentication scheme can challenge or forbid a refused caller | `UseTraxApiDashboard` | `The dashboard requires authorization, but the host has no authentication scheme ...`, or names the missing schemes | Register a scheme, or name it on the policy with `AddAuthenticationSchemes(...)` |
| `AllowAnonymous()` chained on the returned builder over a policy or roles posture | Host start | `The Trax API dashboard at <path> was given AllowAnonymous(), which removes its RequirePolicy()/RequireRoles() posture ...` | Remove `AllowAnonymous()`, or use `AllowAnonymousShell()` |

[UseTraxApiDashboard](/docs/sdk-reference/api-dashboard/use-trax-api-dashboard) documents the options
these refer to.

## The checks that run at host start

The checks Trax.Api registers, each run in `StartingAsync` before the host serves a request, and the
refusals each raises. The mediator's check on train authorization and the console's endpoint check
are not among them.

| Check | Refusals |
|---|---|
| `QueryModelReachValidator` | Exposed surfaces: an entity a query model reaches with no posture |
| `TypeExtensionExposureValidator` | Exposed surfaces: a type extension's field with no gate, both markers, or HotChocolate's attributes |
| `QueryModelAuthorizationSchemaValidator` | Exposed surfaces: a missing or misplaced `@authorize` directive |
| `TrainAuthorizationPolicyValidator` | Policies: a train's unregistered policy |
| `QueryModelAuthorizationValidator` | Policies: a query model's unregistered policy |
| `SchemaAuthorizationPolicyValidator` | Policies: any other `@authorize` directive naming an unregistered policy |
| `TraxGraphQLAuthPolicyValidator` | Policies: the endpoint policy is not registered |
| `TraxOperationsServiceValidator` | The operations namespace: a missing scheduler or mediator service |
| `DemoApiKeyEnvironmentValidator` | Credentials: a demo API key outside Development |
| `ShortApiKeyEnvironmentValidator` | Credentials: an API key shorter than 32 characters outside Development |
| `DemoJwtKeyEnvironmentValidator` | Credentials: a demo JWT signing key outside Development |
| `TraxDevTokenIssuerEnvironmentValidator` | Credentials: the Development token issuer outside Development |
| `HttpMetadataJwtEnvironmentValidator` | Credentials: JWT metadata over HTTP outside Development |
| `HttpMetadataOidcEnvironmentValidator` | Credentials: OpenID Connect metadata over HTTP outside Development |
| `TailscaleTrustValidator` | Credentials: every `AddTraxTailscaleAuth` refusal |
| `TrainRegistrationOrderValidator` | Registration order: a train registered after `AddTraxGraphQL()` |
| `MachineRegistrationOrderValidator` | Registration order: a machine `AddTraxGraphQL()` did not see |
| `ViewRegistrationOrderValidator` | Registration order: views `AddTraxGraphQL()` did not see |
| `PersistedOperationsAllowlistEnvironmentValidator` | Persisted operations: an allowlist under enforcement outside Development |
| `PersistedOperationStoreGateValidator` | Persisted operations: two management gates |
| `MachineSurfacePersistedOperationsValidator` | Persisted operations: machines exposed without them |
| `TraxSubscriptionAuthWiringValidator` | Subscriptions: HotChocolate's default socket interceptor |

## Not refused at startup

- A host with no `AddTrax*Auth` call at all and no endpoint gate. Every gated surface then refuses
  every caller with `TRAX_AUTHORIZATION`, and only `[TraxAllowAnonymous]` surfaces answer.
- A train that is not exposed (no `[TraxQuery]`, `[TraxMutation]` or `[TraxBroadcast]`) and carries
  no marker. It is not reachable over GraphQL.
- A request that meets an `@authorize` directive naming an unknown policy on a host that never ran
  its startup checks. The caller gets `TRAX_AUTHORIZATION` with the generic message, and the policy
  name goes to the log.

A remote worker's entry points refuse to start without an authorization posture of their own; see
[Remote execution](/docs/scheduler/remote-execution).

## See also

- [Authorization rules](/docs/security/authorization-rules): the rules these refusals enforce.
- [Where Trax checks authorization](/docs/security/where-authorization-is-checked): why the host
  refuses rather than serves open.
- [Secure a GraphQL host](/docs/security/secure-a-graphql-host): a host that passes every check.
