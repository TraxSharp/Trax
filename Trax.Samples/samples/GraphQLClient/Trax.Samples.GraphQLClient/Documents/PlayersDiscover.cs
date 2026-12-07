namespace Trax.Samples.GraphQLClient.Documents;

/// <summary>The server's <c>discover</c> field, shaped the way a Trax host groups its trains' queries.</summary>
public sealed record PlayersDiscover(PlayersLookup Players);
