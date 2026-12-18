namespace Trax.Effect.Data.Services.DomainContext;

/// <summary>A context that owns one schema, read where its options are built.</summary>
internal interface ISchemaOwner
{
    /// <summary>
    /// The schema the context asks its EF migrations history table to be in, or
    /// <see langword="null"/> to leave it where EF puts it.
    /// </summary>
    string? MigrationsHistorySchema { get; }
}
