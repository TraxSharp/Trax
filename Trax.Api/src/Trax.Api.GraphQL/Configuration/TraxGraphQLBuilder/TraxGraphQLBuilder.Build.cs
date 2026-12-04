using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Trax.Core.Extensions;
using Trax.Effect.Attributes;

namespace Trax.Api.GraphQL.Configuration.TraxGraphQLBuilder;

public partial class TraxGraphQLBuilder
{
    internal GraphQLConfiguration Build()
    {
        var modelRegistrations = DiscoverModelRegistrations();

        // ConfigureFiltering(...) modules attach to HotChocolate's filtering convention,
        // which Trax only adds when at least one entity has filtering enabled. Without
        // that, the modules would be silently dropped, so fail loud at build time.
        if (FilterModules.Count > 0 && !modelRegistrations.Exists(r => r.Attribute.Filtering))
            throw new InvalidOperationException(
                "ConfigureFiltering(...) registered custom filter operations, but no "
                    + "[TraxQueryModel] entity has filtering enabled. The filtering "
                    + "convention is never added, so the operations would be dropped. "
                    + "Enable filtering on at least one entity (it is on by default) or "
                    + "remove the ConfigureFiltering(...) call."
            );

        ValidateOperationsAuthorization();

        return new GraphQLConfiguration(
            modelRegistrations,
            AdditionalTypeModules,
            SchemaConfigurations,
            AdditionalTypeExtensions,
            MaxExecutionDepthValue,
            CostOverride,
            IntrospectionPredicate,
            MaxOperationsPerRequestValue,
            AuthorizationRequired,
            AuthorizationPolicy,
            OperationQueriesExposed,
            OperationMutationsExposed,
            FilterModules,
            OperationsAuthorizeAttributes
        )
        {
            AnonymousOperationsAllowed = AnonymousOperationsAllowed,
            GetRequestsAllowed = GetRequestsAllowed,
            FeatureRootFields = FeatureRootFields.ToHashSet(StringComparer.Ordinal),
            JunctionAnswersForBroadcastAllowed = JunctionAnswersForBroadcastAllowed,
            BroadcastOutputTrainTypes = BroadcastOutputTrains.ToArray(),
            SocketAllowedOrigins = SocketAllowedOrigins,
            MachineSpelledEnums = MachineSpelledEnums,
            MaxOperationsPerConnection = MaxOperationsPerConnectionValue,
            MaxConnectionLifetime = MaxConnectionLifetimeValue,
            ConnectionCredentialRecheckInterval = ConnectionCredentialRecheckIntervalValue,
            MaxOffsetSkip = MaxOffsetSkipValue,
            BuiltSchemas = BuiltSchemas.ToArray(),
            EverySchemaConfigurations = EverySchemaConfigurations.ToArray(),
            NavigationTargets = NavigationTargetPosture.Discover(
                modelRegistrations.Select(r => r.EntityType)
            ),
        };
    }

    /// <summary>
    /// Registers every <c>[TraxQueryModel]</c> entity the registered DbContexts expose, each
    /// validated as it is found.
    /// </summary>
    private List<QueryModelRegistration> DiscoverModelRegistrations()
    {
        var modelRegistrations = new List<QueryModelRegistration>();

        foreach (var dbContextType in DbContextTypes)
        {
            var dbSetProps = dbContextType
                .GetProperties(BindingFlags.Public | BindingFlags.Instance)
                .Where(p =>
                    p.PropertyType.IsGenericType
                    && p.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>)
                );

            foreach (var prop in dbSetProps)
            {
                var entityType = prop.PropertyType.GetGenericArguments()[0];
                var attr = entityType.GetCustomAttribute<TraxQueryModelAttribute>();
                if (attr is null)
                    continue;

                ValidateExposeAs(entityType, attr);

                FilterTypeOverrides.TryGetValue(entityType, out var filterType);
                SortTypeOverrides.TryGetValue(entityType, out var sortType);

                var authorizeAttributes = DiscoverAuthorizeAttributes(entityType);
                ValidateAuthorizeAttributeShapes(entityType, authorizeAttributes);

                var allowAnonymous = DiscoverAllowAnonymous(entityType);
                ValidateExposureAuthorization(
                    entityType,
                    allowAnonymous,
                    authorizeAttributes,
                    AuthorizationRequired
                );

                modelRegistrations.Add(
                    new QueryModelRegistration(
                        entityType,
                        dbContextType,
                        attr,
                        filterType,
                        sortType,
                        authorizeAttributes,
                        allowAnonymous
                    )
                    {
                        Paging = ResolvePaging(entityType, attr),
                    }
                );
            }
        }
        return modelRegistrations;
    }

    /// <summary>
    /// Fails at build when the operations namespace is exposed without a gate of its own. Its
    /// mutations drive the scheduler directly (trigger/enable/disable/cancel, dead-letter
    /// requeue/acknowledge, config changes) and its queries report internal hostnames, execution
    /// volumes and scheduler configuration, so who may reach either must be a deliberate choice,
    /// never a forgotten one. Extends the "anonymous access is always deliberate" stance of
    /// <see cref="ExposureAuthorizationRule"/> to the built-in admin namespace, which is otherwise
    /// exempt from the per-surface rule.
    /// </summary>
    /// <remarks>
    /// There are three answers: <c>GateOperations(...)</c> names the policy or roles an operator
    /// holds, <c>GateOperationsToAuthenticatedUsers()</c> admits any signed-in caller, and
    /// <c>AllowAnonymousOperations()</c> opts into a public control plane. <c>RequireAuthorization()</c>
    /// is not one of them: it decides who may call the endpoint at all, which on most hosts is every
    /// user of the application, not who may operate it.
    /// </remarks>
    private void ValidateOperationsAuthorization()
    {
        if (AuthorizationRequired && AnonymousOperationsAllowed)
            throw new InvalidOperationException(
                "AllowAnonymousOperations() was called together with RequireAuthorization(). They "
                    + "contradict: the endpoint gate already rejects anonymous callers, so the "
                    + "anonymous opt-in can never take effect. Remove AllowAnonymousOperations()."
            );

        if (OperationsGated && !OperationMutationsExposed && !OperationQueriesExposed)
            throw new InvalidOperationException(
                "GateOperations() was called but the operations namespace is not exposed, so there "
                    + "is no field to put the gate on and the call does nothing. Expose it with "
                    + "ExposeOperationQueries() / ExposeOperationMutations(), or remove "
                    + "GateOperations()."
            );

        if (AnonymousOperationsAllowed && OperationsGated)
            throw new InvalidOperationException(
                "AllowAnonymousOperations() was called together with GateOperations(). They "
                    + "contradict: GateOperations() puts @authorize on the operations field, so the "
                    + "anonymous opt-in can never take effect. Remove one."
            );

        if (
            (OperationMutationsExposed || OperationQueriesExposed)
            && !OperationsGated
            && !AnonymousOperationsAllowed
        )
            throw new InvalidOperationException(
                AuthorizationRequired
                    ? Exposed()
                        + " and the namespace carries no gate of its own. RequireAuthorization() "
                        + "decides who may call the endpoint, which is every user of the "
                        + "application, not who may operate it, so it does not answer for this "
                        + "namespace. Declare who may: GateOperations(policy, roles) for the "
                        + "operators' policy or roles, or GateOperationsToAuthenticatedUsers() if "
                        + "every caller the endpoint admits really is an operator."
                    : Exposed()
                        + " but the namespace carries no gate of its own, so an unauthenticated "
                        + "caller can reach it. Pick one: GateOperations(policy, roles) to gate it to "
                        + "the operators' policy or roles, GateOperationsToAuthenticatedUsers() to "
                        + "admit any signed-in caller, or, if the surface is protected another way (a "
                        + "private network, a sidecar, ASP.NET endpoint authorization) or is "
                        + "intentionally public, AllowAnonymousOperations() to acknowledge that."
            );

        string Exposed() =>
            OperationMutationsExposed
                ? "ExposeOperationMutations() exposes scheduler-control mutations "
                    + "(trigger/enable/disable/cancel, dead-letter requeue/acknowledge, config "
                    + "changes)"
                : "ExposeOperationQueries() exposes the scheduler control plane's read surface "
                    + "(hosts, logs, executions, work queue, dead letters, manifests, config), "
                    + "which reports internal hostnames, private-network topology and workload "
                    + "volume";
    }

    /// <summary>
    /// Collects every <see cref="TraxAuthorizeAttribute"/> declared on the entity type
    /// (including any inherited via base classes or interfaces). De-duplicates by
    /// reference identity so a single attribute instance is not counted twice when the
    /// CLR returns it via multiple inheritance paths.
    /// </summary>
    internal static IReadOnlyList<TraxAuthorizeAttribute> DiscoverAuthorizeAttributes(
        Type entityType
    )
    {
        var seen = new HashSet<TraxAuthorizeAttribute>(ReferenceEqualityComparer.Instance);
        var ordered = new List<TraxAuthorizeAttribute>();

        // The entity class itself, plus every interface it implements. `Inherited = true`
        // on the attribute already walks the base-class chain.
        var carriers = new List<Type> { entityType };
        carriers.AddRange(entityType.GetInterfaces());

        foreach (var carrier in carriers)
        {
            foreach (var attr in carrier.GetCustomAttributes<TraxAuthorizeAttribute>(inherit: true))
            {
                if (seen.Add(attr))
                    ordered.Add(attr);
            }
        }

        return ordered;
    }

    /// <summary>
    /// Build-time shape validation for <see cref="TraxAuthorizeAttribute"/> on a query
    /// model entity. Mirrors the train-side validator at
    /// <c>AuthorizationRegistrationValidator.ValidateAttributeShapes</c>: whitespace
    /// Policy and Roles values are caught here rather than producing a runtime gate
    /// that silently denies everyone.
    /// </summary>
    private static void ValidateAuthorizeAttributeShapes(
        Type entityType,
        IReadOnlyList<TraxAuthorizeAttribute> attributes
    )
    {
        foreach (var attribute in attributes)
        {
            if (attribute.Policy is not null && string.IsNullOrWhiteSpace(attribute.Policy))
                throw new InvalidOperationException(
                    $"[TraxAuthorize] on '{entityType.FullName}' has an empty or whitespace "
                        + "Policy value. Remove the parameter or provide a real policy name."
                );

            if (
                attribute.Roles is not null
                && attribute
                    .Roles.Split(',', StringSplitOptions.TrimEntries)
                    .All(string.IsNullOrEmpty)
            )
                throw new InvalidOperationException(
                    $"[TraxAuthorize(Roles=\"{attribute.Roles}\")] on '{entityType.FullName}' "
                        + "parsed to zero roles after splitting on ','. Remove the Roles "
                        + "argument or provide one or more non-empty role names."
                );
        }
    }

    /// <summary>
    /// Returns <see langword="true"/> when the entity carries <see cref="TraxAllowAnonymousAttribute"/>
    /// directly, via a base class, or via any implemented interface. Mirrors the
    /// walk in <see cref="DiscoverAuthorizeAttributes"/> so the two attributes
    /// have symmetric discovery semantics.
    /// </summary>
    internal static bool DiscoverAllowAnonymous(Type entityType)
    {
        if (Attribute.IsDefined(entityType, typeof(TraxAllowAnonymousAttribute), inherit: true))
            return true;

        foreach (var iface in entityType.GetInterfaces())
        {
            if (Attribute.IsDefined(iface, typeof(TraxAllowAnonymousAttribute), inherit: true))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Enforces the GraphQL exposure authorization rule for a <see cref="TraxQueryModelAttribute"/>
    /// entity: an exposed surface must declare <see cref="TraxAuthorizeAttribute"/> or
    /// <see cref="TraxAllowAnonymousAttribute"/> (never both), and <see cref="TraxAllowAnonymousAttribute"/>
    /// is contradictory when the endpoint is gated via <c>RequireAuthorization()</c>. Shares the
    /// decision with the train-side validator via <see cref="ExposureAuthorizationRule"/>. Fails at
    /// build with a message naming the entity so the misconfiguration surfaces during host startup,
    /// not when a request lands.
    /// </summary>
    private static void ValidateExposureAuthorization(
        Type entityType,
        bool allowAnonymous,
        IReadOnlyList<TraxAuthorizeAttribute> authorizeAttributes,
        bool endpointGated
    )
    {
        var violation = ExposureAuthorizationRule.Evaluate(
            hasAuthorize: authorizeAttributes.Count > 0,
            hasAllowAnonymous: allowAnonymous,
            endpointGated: endpointGated
        );

        if (violation == ExposureViolation.None)
            return;

        throw new InvalidOperationException(
            ExposureAuthorizationRule.BuildMessage(
                "[TraxQueryModel] entity",
                entityType.FullName.NotNull(),
                violation
            )
        );
    }

    private static void ValidateExposeAs(Type entityType, TraxQueryModelAttribute attr)
    {
        if (attr.ExposeAs is not { } exposeAs)
            return;

        if (attr.BindFields == FieldBindingBehavior.Explicit)
        {
            throw new InvalidOperationException(
                $"[TraxQueryModel] on {entityType.Name}: cannot set both "
                    + $"BindFields = Explicit and ExposeAs = typeof({exposeAs.Name}). "
                    + "Both restrict the exposed field set; choose one. Drop "
                    + "BindFields if ExposeAs is the source of truth, or drop "
                    + "ExposeAs if [Column]-decorated properties are."
            );
        }

        if (!exposeAs.IsInterface)
        {
            throw new InvalidOperationException(
                $"[TraxQueryModel(ExposeAs = typeof({exposeAs.Name}))] on "
                    + $"{entityType.Name}: ExposeAs must reference an interface, "
                    + $"but {exposeAs.Name} is a {(exposeAs.IsClass ? "class" : "non-interface type")}. "
                    + "Create a scalar-only interface (e.g. I"
                    + entityType.Name
                    + "Reference) and have the entity implement it."
            );
        }

        if (!exposeAs.IsAssignableFrom(entityType))
        {
            throw new InvalidOperationException(
                $"[TraxQueryModel(ExposeAs = typeof({exposeAs.Name}))] on "
                    + $"{entityType.Name}: the entity does not implement "
                    + $"{exposeAs.Name}. Add `: {exposeAs.Name}` to {entityType.Name} "
                    + "or remove ExposeAs."
            );
        }

        // The exposed interface must have at least one property; an empty
        // interface produces a GraphQL type with no fields, which is invalid
        // and would only emerge as a confusing HC error at schema build time.
        var exposedNames = TypeModules.QueryModelTypeModule.GetExposedPropertyNames(exposeAs);
        if (exposedNames.Count == 0)
        {
            throw new InvalidOperationException(
                $"[TraxQueryModel(ExposeAs = typeof({exposeAs.Name}))] on "
                    + $"{entityType.Name}: {exposeAs.Name} declares no properties. "
                    + "GraphQL types require at least one field. Add scalar properties "
                    + "to the interface or remove ExposeAs."
            );
        }
        ValidateExposedPropertiesAreImplicit(entityType, exposeAs, exposedNames);
    }

    private static void ValidateExposedPropertiesAreImplicit(
        Type entityType,
        Type exposeAs,
        IReadOnlyCollection<string> exposedNames
    )
    {
        // Catch the explicit-interface-implementation footgun: if the interface
        // has a property that the entity implements explicitly (or hides via
        // `new`), reflection's name match won't find a matching public
        // property on the entity and the field will silently vanish. Fail loud.
        foreach (var name in exposedNames)
        {
            var entityProp = entityType.GetProperty(
                name,
                BindingFlags.Public | BindingFlags.Instance
            );

            if (entityProp is null)
            {
                throw new InvalidOperationException(
                    $"[TraxQueryModel(ExposeAs = typeof({exposeAs.Name}))] on "
                        + $"{entityType.Name}: the interface declares '{name}', but "
                        + $"{entityType.Name} has no matching public instance "
                        + "property. ExposeAs requires implicit interface "
                        + "implementations so the GraphQL field can be named. "
                        + "Replace the explicit implementation with an implicit "
                        + "one, or remove the member from the interface."
                );
            }
        }
    }
}
