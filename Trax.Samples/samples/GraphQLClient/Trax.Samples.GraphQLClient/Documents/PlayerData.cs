namespace Trax.Samples.GraphQLClient.Documents;

/// <summary>The data of <see cref="PlayerDocuments.Player"/>: the root <c>player</c> field, null for an unknown id.</summary>
public sealed record PlayerData(PlayerProfile? Player);
