namespace Trax.Api.GraphQL.PersistedOperations.Configuration;

public sealed partial class PersistedOperationsBuilder
{
    /// <summary>
    /// Allow inline queries carrying one of these operation names to bypass enforcement.
    /// Case-sensitive.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This is a convenience for developer tools, not a security control.</b> The name
    /// matched is the <c>operationName</c> the caller puts in the request body, and nothing
    /// ties it to what the document does. <c>AllowOperations("HealthProbe")</c> admits any
    /// inline document containing an operation called <c>HealthProbe</c>, whatever that
    /// operation selects. An unnamed request is matched on its <c>documentId</c> or <c>id</c>,
    /// which the caller also supplies.
    /// </para>
    /// <para>
    /// With <c>RequirePersisted(true)</c>, a host that declares an allowlist starts only in
    /// Development; in any other environment it fails at startup. With enforcement off it only
    /// keeps these names out of the shadow log. To let a known document run outside Development,
    /// persist it and have the client send its id.
    /// </para>
    /// <para>
    /// Enforcement shapes which documents run; per-type <c>[TraxAuthorize]</c> still decides who
    /// may run what, and the allowlist does not weaken that.
    /// </para>
    /// </remarks>
    public PersistedOperationsBuilder AllowOperations(params string[] operationNames)
    {
        ArgumentNullException.ThrowIfNull(operationNames);
        foreach (var name in operationNames)
            _allowedOperationNames.Add(name);
        return this;
    }

    /// <summary>
    /// Allow inline queries whose operation name (or, for unnamed operations, document id)
    /// matches the predicate to bypass enforcement.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This is a convenience for developer tools, not a security control.</b> The predicate
    /// sees the <c>operationName</c> (or <c>documentId</c>) the caller puts in the request body,
    /// never the document itself. <c>id =&gt; id.StartsWith("dev_")</c> admits any inline
    /// document whose caller names its operation with a <c>dev_</c> prefix. It is not a way to
    /// admit a second client's catalogue: persist that catalogue instead.
    /// </para>
    /// <para>
    /// With <c>RequirePersisted(true)</c>, a host that declares a predicate starts only in
    /// Development; in any other environment it fails at startup.
    /// </para>
    /// <para>
    /// Enforcement shapes which documents run; per-type <c>[TraxAuthorize]</c> still decides who
    /// may run what, and the allowlist does not weaken that.
    /// </para>
    /// </remarks>
    public PersistedOperationsBuilder AllowOperationsMatching(Func<string, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        _allowOperationPredicates.Add(predicate);
        return this;
    }

    /// <summary>
    /// Let introspection documents (<c>__schema</c>, <c>__type</c>, <c>__typename</c>) through
    /// enforcement, so a playground or a codegen tool can read the schema while
    /// <c>RequirePersisted(true)</c> refuses every other inline document.
    /// </summary>
    /// <remarks>
    /// Without this call introspection passes only while enforcement is off: a document that
    /// selects the schema is a document sent as text like any other. This only lifts the
    /// persisted-operation refusal; whether the caller may read the schema at all is still
    /// decided by <c>TraxGraphQLBuilder.AllowIntrospection</c>, which refuses outside
    /// Development unless the host gives it a predicate.
    /// </remarks>
    public PersistedOperationsBuilder AllowIntrospection()
    {
        _allowIntrospection = true;
        return this;
    }

    /// <summary>
    /// Refuse introspection documents like any other inline document, even with enforcement off,
    /// where it then only keeps them in the shadow log. With enforcement on this is already the
    /// default.
    /// </summary>
    public PersistedOperationsBuilder DisableIntrospection()
    {
        _allowIntrospection = false;
        return this;
    }
}
