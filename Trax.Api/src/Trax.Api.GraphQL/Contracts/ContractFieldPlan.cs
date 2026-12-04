using HotChocolate.Language;
using Trax.Mediator.Services.TrainDiscovery;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>One root field of a contract schema, checked, with everything its resolver needs.</summary>
/// <param name="Coordinate">The field's coordinate, such as <c>Query.item</c>.</param>
/// <param name="Field">The field as the file declares it.</param>
/// <param name="Train">The train that answers it (for a subscription, the topic train).</param>
/// <param name="Unwrap">
/// The one argument whose value is the train's input, when the field takes a single input object
/// named <c>input</c>; null when the arguments themselves are the input.
/// </param>
/// <param name="IdempotencyPath">The argument path of a mutation's idempotency key.</param>
/// <param name="AnswerWith">The train that answers each of a subscription's events.</param>
/// <param name="IsSubscription">True for a field of the subscription type.</param>
internal sealed record ContractFieldPlan(
    string Coordinate,
    FieldDefinitionNode Field,
    TrainRegistration Train,
    string? Unwrap,
    IReadOnlyList<string>? IdempotencyPath,
    TrainRegistration? AnswerWith,
    bool IsSubscription
)
{
    /// <summary>The root type's name.</summary>
    public string TypeName => Coordinate[..Coordinate.IndexOf('.', StringComparison.Ordinal)];
}
