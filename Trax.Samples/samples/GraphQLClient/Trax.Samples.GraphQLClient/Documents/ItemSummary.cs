namespace Trax.Samples.GraphQLClient.Documents;

/// <summary>One item of a player's inventory, as <see cref="PlayerProfile"/> selects it.</summary>
public sealed record ItemSummary(string Id, string Name, string Category);
