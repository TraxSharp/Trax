using System.Reflection;
using Microsoft.AspNetCore.Http;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// Describes a contract schema: a GraphQL schema file another party wrote and owns, served by this
/// host at its own path, each of its root fields answered by one train. Given to the callback of
/// <c>TraxGraphQLBuilder.AddContractSchema(name, ...)</c>.
/// </summary>
/// <remarks>
/// The file is the source of truth: it is served as written, under its own type and field names,
/// and a type it does not declare is never exposed. Startup refuses, naming each, a root field
/// with no train, a train whose input or output does not fit its field, and a train that declares
/// neither <c>[TraxAuthorize]</c> nor <c>[TraxAllowAnonymous]</c>. The schema is served under every
/// protection the trax schema has (<c>TraxGraphQLBuilder</c>'s limits, introspection decision, error
/// filter, transport and socket rules, persisted operations); the methods here override one for
/// this schema alone.
/// </remarks>
/// <example>
/// <code>
/// services.AddTraxGraphQL(graphql => graphql
///     .AddContractSchema("tracker", contract => contract
///         .FromFile("contracts/tracker.graphql")
///         .At("/tracker/graphql")
///         .Field("Query.item", f => f.Train&lt;IItemTrain&gt;())
///         .Field("Mutation.fileWork", f => f.Train&lt;IFileWorkTrain&gt;().Idempotent("input.idempotencyKey"))
///         .Field("Subscription.sessionChanged", f => f
///             .Topic&lt;ISessionTopicTrain&gt;()
///             .AnswerWith&lt;ISessionTrain&gt;())));
/// </code>
/// </example>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/graphql-api/add-contract-schema">SDK reference</seealso>
public sealed class ContractSchemaBuilder
{
    private readonly List<ContractField> _fields = [];

    internal ContractSchemaBuilder(string name)
    {
        Name = name;
    }

    internal string Name { get; }

    internal string? Document { get; private set; }

    internal string? DocumentSource { get; private set; }

    internal string? Path { get; private set; }

    internal IReadOnlyList<ContractField> Fields => _fields;

    internal int? MaxExecutionDepthValue { get; private set; }

    internal int? MaxOperationsPerRequestValue { get; private set; }

    internal Predicate<HttpContext>? IntrospectionPredicate { get; private set; }

    internal bool AuthorizationRequired { get; private set; }

    internal string? AuthorizationPolicy { get; private set; }

    internal bool InlineOperationsAllowed { get; private set; }

    /// <summary>
    /// Reads the schema from a file, once, when this is called. A relative path is read from the
    /// application's base directory, where a file copied to the output lands.
    /// </summary>
    /// <param name="path">The schema file's path.</param>
    public ContractSchemaBuilder FromFile(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        var full = System.IO.Path.IsPathRooted(path)
            ? path
            : System.IO.Path.Combine(AppContext.BaseDirectory, path);
        if (!File.Exists(full))
            throw new FileNotFoundException(
                $"The contract schema '{Name}' names the file '{path}', which does not exist at '{full}'.",
                full
            );
        return Use(File.ReadAllText(full), path);
    }

    /// <summary>Reads the schema from a resource embedded in <paramref name="assembly"/>.</summary>
    /// <param name="assembly">The assembly that embeds the file.</param>
    /// <param name="resourceName">The resource's full name.</param>
    public ContractSchemaBuilder FromEmbeddedResource(Assembly assembly, string resourceName)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(resourceName);
        using var stream =
            assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException(
                $"The contract schema '{Name}' names the resource '{resourceName}', which "
                    + $"'{assembly.GetName().Name}' does not embed."
            );
        using var reader = new StreamReader(stream);
        return Use(reader.ReadToEnd(), resourceName);
    }

    /// <summary>Uses <paramref name="sdl"/> as the schema.</summary>
    /// <param name="sdl">The schema, in GraphQL's schema definition language.</param>
    public ContractSchemaBuilder FromString(string sdl)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sdl);
        return Use(sdl, "(string)");
    }

    /// <summary>The path the schema is served at, such as <c>/tracker/graphql</c>.</summary>
    /// <param name="path">The route.</param>
    public ContractSchemaBuilder At(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!path.StartsWith('/'))
            throw new ArgumentException("A contract schema's path starts with '/'.", nameof(path));
        Path = path;
        return this;
    }

    /// <summary>
    /// Maps one root field, named by its coordinate (<c>Query.item</c>, <c>Mutation.file</c>,
    /// <c>Subscription.sessionChanged</c>), to what answers it.
    /// </summary>
    /// <param name="coordinate">The field's schema coordinate.</param>
    /// <param name="map">Names the train (and, for a subscription, the topic) that answers it.</param>
    public ContractSchemaBuilder Field(
        string coordinate,
        Func<ContractFieldBuilder, ContractFieldBuilder> map
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(coordinate);
        ArgumentNullException.ThrowIfNull(map);
        if (_fields.Exists(f => string.Equals(f.Coordinate, coordinate, StringComparison.Ordinal)))
            throw new ArgumentException(
                $"The contract schema '{Name}' maps '{coordinate}' twice.",
                nameof(coordinate)
            );
        var field = map(new ContractFieldBuilder(coordinate)).Build();
        _fields.Add(field);
        return this;
    }

    /// <summary>
    /// Every operation on this schema must satisfy <paramref name="policy"/> (the combined Trax
    /// policy when none is named), on every transport. A field whose train is
    /// <c>[TraxAllowAnonymous]</c> is then refused at startup. The trax schema's
    /// <c>RequireAuthorization</c> does not apply here: each schema decides its own.
    /// </summary>
    /// <param name="policy">The policy, or null for the combined Trax policy.</param>
    public ContractSchemaBuilder RequireAuthorization(string? policy = null)
    {
        AuthorizationRequired = true;
        AuthorizationPolicy = policy;
        return this;
    }

    /// <summary>Overrides the trax schema's depth limit for this schema.</summary>
    /// <param name="depth">The deepest a query may reach.</param>
    public ContractSchemaBuilder MaxExecutionDepth(int depth)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(depth);
        MaxExecutionDepthValue = depth;
        return this;
    }

    /// <summary>Overrides the trax schema's per-request operation cap for this schema.</summary>
    /// <param name="maxOperations">The most top-level selections one request may carry.</param>
    public ContractSchemaBuilder MaxOperationsPerRequest(int maxOperations)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxOperations);
        MaxOperationsPerRequestValue = maxOperations;
        return this;
    }

    /// <summary>Overrides the trax schema's introspection decision for this schema.</summary>
    /// <param name="predicate">True for a request that may introspect.</param>
    public ContractSchemaBuilder AllowIntrospection(Predicate<HttpContext> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        IntrospectionPredicate = predicate;
        return this;
    }

    /// <summary>
    /// Accepts inline documents on this schema when the host requires persisted operations. A
    /// contract's client usually belongs to another party and sends its documents as text, so it
    /// cannot register ids with every server it talks to. The trax schema and every other contract
    /// keep the host's rule; this schema keeps every other protection (depth, cost, operation cap,
    /// introspection, authorization), and a persisted id sent to it still runs its stored
    /// document. The startup report names each contract that calls this.
    /// </summary>
    public ContractSchemaBuilder AllowInlineOperations()
    {
        InlineOperationsAllowed = true;
        return this;
    }

    private ContractSchemaBuilder Use(string sdl, string source)
    {
        if (Document is not null)
            throw new InvalidOperationException(
                $"The contract schema '{Name}' already has its document, from {DocumentSource}."
            );
        Document = sdl;
        DocumentSource = source;
        return this;
    }
}
