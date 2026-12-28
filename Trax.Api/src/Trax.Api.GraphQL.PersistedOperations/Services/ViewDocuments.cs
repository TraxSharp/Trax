using HotChocolate;
using HotChocolate.Language;
using HotChocolate.Types;
using Trax.Api.GraphQL.TypeModules;

namespace Trax.Api.GraphQL.PersistedOperations.Services;

/// <summary>
/// Generates the persisted documents of each view a host serves from features (ADR <c>Trax.Docs/adr/0058</c>): one query
/// per field of the <c>views</c> root, selecting everything the view shows, and its push,
/// <c>subscription { &lt;view&gt;ViewChanged }</c>, with the same selection. The view's own read rule still decides who
/// reads it, in its resolver; the document only lets a host that requires persisted operations run it.
/// </summary>
/// <remarks>
/// The id is <c>trax_view_&lt;field&gt;_&lt;shapeHash&gt;&lt;textHash&gt;</c>, the field being the view's camelCase
/// field, which holds no <c>_</c>, and the hashes made as every generated id's are (<see cref="TrainDocuments.TextHash"/>),
/// so a client built against one shape of a view is told <c>CLIENT_OUTDATED</c> once it changes.
/// </remarks>
internal static class ViewDocuments
{
    /// <summary>The id prefix view documents are stored under, and no uploaded document may use.</summary>
    public const string ReservedIdPrefix = "trax_view_";

    /// <summary>Whether <paramref name="id"/> is under the reserved prefix.</summary>
    public static bool IsReserved(string? id) =>
        id is not null && id.StartsWith(ReservedIdPrefix, StringComparison.Ordinal);

    /// <summary>One document per view the schema serves, in field order; none when it serves no <c>views</c> root.</summary>
    public static IReadOnlyList<ViewDocument> Generate(ISchemaDefinition schema)
    {
        ArgumentNullException.ThrowIfNull(schema);
        if (
            schema.QueryType is not { } query
            || !query.Fields.TryGetField(MachineViewTypeModule.RootField, out var root)
            || root.Type.NamedType() is not IObjectTypeDefinition views
        )
            return [];

        var sdl = DocumentTypes.Definitions(schema);
        var wrappers = DocumentTypes.Wrappers(schema);
        var documents = new List<ViewDocument>();
        foreach (
            var view in views
                .Fields.Where(f => !f.Name.StartsWith("__", StringComparison.Ordinal))
                .OrderBy(f => f.Name, StringComparer.Ordinal)
        )
        {
            var pascal = $"{char.ToUpperInvariant(view.Name[0])}{view.Name[1..]}";
            var selection = DocumentSelection.Selection(
                schema,
                view.Type,
                new SelectionWalk($"The view {view.Name}")
            );
            var text =
                $"query {pascal}View {{ {MachineViewTypeModule.RootField} {{ {view.Name}{selection} }} }}";
            documents.Add(Document(schema, sdl, wrappers, view, text, push: false));
            // The view's push, where the host serves subscriptions: the same selection, streamed.
            var pushField = MachineViewTypeModule.PushFieldOf(view.Name);
            if (
                schema.SubscriptionType is { } subscriptions
                && subscriptions.Fields.TryGetField(pushField, out var push)
            )
                documents.Add(
                    Document(
                        schema,
                        sdl,
                        wrappers,
                        push,
                        $"subscription {pascal}ViewChanged {{ {pushField}{selection} }}",
                        push: true
                    )
                );
        }
        return documents;
    }

    private static ViewDocument Document(
        ISchemaDefinition schema,
        IReadOnlyDictionary<string, INamedSyntaxNode> sdl,
        IReadOnlySet<string> wrappers,
        IOutputFieldDefinition field,
        string text,
        bool push
    )
    {
        var view = push ? field.Name[..^"ViewChanged".Length] : field.Name;
        var shape = DocumentSelection.ShapeHash(schema, sdl, wrappers, field, text);
        return new ViewDocument(
            $"{SlotFor(push ? field.Name : view)}_{shape}{TrainDocuments.TextHash(shape, text)}",
            view,
            text,
            shape
        )
        {
            Push = push,
        };
    }

    /// <summary>The slot of a view's documents: its id without the hash.</summary>
    public static string SlotFor(string field) => $"{ReservedIdPrefix}{field}";

    /// <summary>The slot a view id names, or null when the id is not one: the prefix, a field and a well-formed hash.</summary>
    public static string? SlotOf(string id)
    {
        if (!IsReserved(id) || !MachineDocuments.IsWellFormed(id))
            return null;
        var parts = id[ReservedIdPrefix.Length..].Split('_');
        return parts.Length == 2 && parts[0].Length > 0 ? id[..id.LastIndexOf('_')] : null;
    }
}
