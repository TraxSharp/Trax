using System.Collections.Concurrent;
using HotChocolate;
using HotChocolate.Authorization;
using HotChocolate.Execution;
using HotChocolate.Features;
using HotChocolate.Language;
using HotChocolate.Validation;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.GraphQL.PersistedOperations.Storage.Exceptions;
using Trax.Core.Extensions;

namespace Trax.Api.GraphQL.PersistedOperations.Storage.Validation;

/// <summary>
/// Validates a candidate persisted-operation document against the live
/// HotChocolate schema. Runs the same validation rules HotChocolate runs at
/// execution time, so anything that passes here will execute at runtime
/// (modulo runtime data shape).
/// </summary>
public sealed class HotChocolateSchemaValidator : IPersistedOperationValidator
{
    private readonly IServiceProvider _services;
    private readonly string _schemaName;

    private readonly ConcurrentDictionary<string, ExecutorCacheEntry> _executorCache = new(
        StringComparer.Ordinal
    );

    /// <summary>
    /// Build the validator. <paramref name="schemaName"/> defaults to the
    /// Trax schema name used by <c>AddTraxGraphQL</c>. The
    /// <see cref="IRequestExecutorProvider"/> is resolved from
    /// <paramref name="services"/> lazily on first validation, so the
    /// validator can be constructed even before GraphQL composition is final.
    /// </summary>
    public HotChocolateSchemaValidator(IServiceProvider services, string schemaName = "trax")
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrEmpty(schemaName);
        _services = services;
        _schemaName = schemaName;
    }

    /// <inheritdoc />
    public Task ValidateAsync(string document, CancellationToken ct) =>
        ValidateAgainstAsync(_schemaName, document, ct);

    /// <summary>
    /// Validates <paramref name="document"/> against the schema its <paramref name="id"/> names:
    /// a contract schema's documents are stored under <c>{schema}:</c>, so an id with a served
    /// contract schema's prefix is checked against that schema, and any other against this
    /// validator's own.
    /// </summary>
    public Task ValidateAsync(string id, string document, CancellationToken ct) =>
        ValidateAgainstAsync(SchemaFor(id), document, ct);

    private string SchemaFor(string id)
    {
        var colon = id.IndexOf(':', StringComparison.Ordinal);
        if (colon <= 0)
            return _schemaName;
        var prefix = id[..colon];
        var configuration =
            _services.GetService<Trax.Api.GraphQL.Configuration.GraphQLConfiguration>();
        return
            configuration is not null
            && configuration.BuiltSchemas.Any(s =>
                string.Equals(s.Name, prefix, StringComparison.Ordinal)
            )
            ? prefix
            : _schemaName;
    }

    private async Task ValidateAgainstAsync(
        string schemaName,
        string document,
        CancellationToken ct
    )
    {
        ArgumentException.ThrowIfNullOrEmpty(document);
        ct.ThrowIfCancellationRequested();
        RefuseAnUnservedTraxSchema(schemaName);

        DocumentNode parsed;
        try
        {
            parsed = Utf8GraphQLParser.Parse(document);
        }
        catch (SyntaxException ex)
        {
            // HC parser reports 1-based line/column.
            throw new PersistedOperationParseException(ex.Message, ex.Line, ex.Column, ex);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new PersistedOperationParseException(ex.Message, line: null, column: null, ex);
        }

        var entry = await GetExecutorAsync(schemaName, ct).ConfigureAwait(false);

        // IAuthorizationHandler is registered as scoped by AddAuthorization, so it is
        // resolved through a per-call scope and handed to the validation rules as a
        // feature. GetService (not GetRequiredService) keeps the validator usable for
        // hosts that never wire @authorize.
        var scope = _services.CreateAsyncScope();

        // IAuthorizationHandler is registered as scoped by AddAuthorization, so it is
        // resolved through a per-call scope and handed to the validation rules as a
        // feature. GetService (not GetRequiredService) keeps the validator usable for
        // hosts that never wire @authorize.
        await using (scope.ConfigureAwait(false))
        {
            var features = new FeatureCollection();
            var authorizationHandler = scope.ServiceProvider.GetService<IAuthorizationHandler>();
            if (authorizationHandler is not null)
            {
                features.Set(authorizationHandler);
            }

            ct.ThrowIfCancellationRequested();

            var result = entry.Validator.Validate(
                entry.Schema,
                new OperationDocumentId("trax-po-validator"),
                parsed,
                features,
                onlyNonCacheable: false
            );

            if (!result.HasErrors)
                return;

            var failures = result.Errors.Select(ToFailure).ToArray();
            throw new PersistedOperationValidationException(failures);
        }
    }

    /// <summary>
    /// Refuses a document for the trax schema on a host that serves only contract schemas, so an id
    /// with no contract's prefix is told why rather than that a schema does not exist.
    /// </summary>
    private void RefuseAnUnservedTraxSchema(string schemaName)
    {
        if (
            !string.Equals(schemaName, TraxSchemaName, StringComparison.Ordinal)
            || _services.GetService<Trax.Api.GraphQL.Configuration.GraphQLConfiguration>()
                is not { TraxSchemaServed: false }
        )
            return;
        throw new PersistedOperationValidationException([
            ValidationFailure.FromMessage(
                "This host serves no trax schema, only contract schemas: store a contract's "
                    + "document under its schema's prefix, such as 'tracker:Q'."
            ),
        ]);
    }

    private const string TraxSchemaName = "trax";

    private async ValueTask<ExecutorCacheEntry> GetExecutorAsync(
        string schemaName,
        CancellationToken ct
    )
    {
        if (_executorCache.TryGetValue(schemaName, out var cached))
            return cached;

        var provider = _services.GetRequiredService<IRequestExecutorProvider>();
        var executor = await provider.GetExecutorAsync(schemaName, ct).ConfigureAwait(false);

        // The DocumentValidator lives in the schema's own service provider, so it carries
        // exactly the rule set this schema was composed with.
        var validator = executor.Schema.Services.GetRequiredService<DocumentValidator>();

        var entry = new ExecutorCacheEntry(executor.Schema, validator);
        _executorCache[schemaName] = entry;
        return entry;
    }

    private static ValidationFailure ToFailure(IError error)
    {
        var locations = error.Locations is { Count: > 0 } locs
            ? locs.Select(l => new ValidationFailureLocation(l.Line, l.Column)).ToArray()
            : Array.Empty<ValidationFailureLocation>();

        var path =
            error.Path?.ToList()?.Where(p => p is not null).Select(p => p.NotNull()).ToArray()
            ?? Array.Empty<object>();

        return new ValidationFailure(error.Message, locations, path);
    }

    private readonly record struct ExecutorCacheEntry(
        ISchemaDefinition Schema,
        DocumentValidator Validator
    );
}
