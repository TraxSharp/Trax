using Trax.Samples.GraphQLClient.Schema;

namespace Trax.Samples.GraphQLClient.Documents;

/// <summary>The variables of <see cref="PlayerDocuments.RenamePlayer"/>: the mutation's input, sent as <c>$input</c>.</summary>
public sealed record RenameVariables(RenamePlayerInput Input);
