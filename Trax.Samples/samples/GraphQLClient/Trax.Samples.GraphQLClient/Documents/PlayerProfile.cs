namespace Trax.Samples.GraphQLClient.Documents;

/// <summary>
/// The player fields every document here selects. The server's enums arrive as their GraphQL names (<c>GOLD</c>,
/// <c>WEAPON</c>), read as strings.
/// </summary>
public sealed record PlayerProfile(
    string Id,
    string Name,
    int? Level,
    string Rank,
    GuildSummary? Guild,
    IReadOnlyList<ItemSummary> Inventory
);
