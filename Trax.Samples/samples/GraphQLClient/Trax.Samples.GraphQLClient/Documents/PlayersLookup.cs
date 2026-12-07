namespace Trax.Samples.GraphQLClient.Documents;

/// <summary>The <c>players</c> namespace under <c>discover</c>: its <c>lookupPlayer</c>, null for an unknown id.</summary>
public sealed record PlayersLookup(PlayerProfile? LookupPlayer);
