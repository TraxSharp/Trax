namespace Trax.Effect.Data.Services.DomainContext;

/// <summary>A context that owns one schema, read where its options are built.</summary>
internal interface ISchemaOwner
{
    /// <summary>The schema the context's tables are in.</summary>
    string OwnedSchema { get; }
}
