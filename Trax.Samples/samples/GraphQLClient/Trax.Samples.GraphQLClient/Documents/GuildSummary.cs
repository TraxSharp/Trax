namespace Trax.Samples.GraphQLClient.Documents;

/// <summary>A player's guild, as <see cref="PlayerProfile"/> selects it.</summary>
public sealed record GuildSummary(string Id, string Name);
