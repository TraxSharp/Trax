using GraphQLParser.AST;
using Trax.Cli.Models;

namespace Trax.Cli.Generator.Contracts;

/// <summary>One root field of a contract schema and the trains <c>trax generate --contract</c> writes for it.</summary>
/// <param name="Kind">Query, mutation or subscription.</param>
/// <param name="Coordinate">The field's schema coordinate, as the file names it (<c>Query.item</c>).</param>
/// <param name="Field">The field's definition.</param>
/// <param name="Operation">The PascalCase name its trains are named after (<c>Item</c>: <c>IItemTrain</c>).</param>
/// <param name="Group">The folder and namespace segment its trains are filed under.</param>
/// <param name="Unwrapped">The input object whose record is the train's input, when the field's only argument is
/// <c>input</c>; null when the train takes a record of the field's arguments.</param>
/// <param name="IdempotencyKey">The argument path of a mutation's idempotency key, or null.</param>
internal sealed record ContractRootField(
    OperationKind Kind,
    string Coordinate,
    GraphQLFieldDefinition Field,
    string Operation,
    string Group,
    GraphQLType? Unwrapped,
    string? IdempotencyKey
);
