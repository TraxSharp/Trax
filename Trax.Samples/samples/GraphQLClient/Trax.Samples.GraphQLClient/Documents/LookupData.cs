namespace Trax.Samples.GraphQLClient.Documents;

/// <summary>The data of <see cref="PlayerDocuments.LookupPlayer"/>: <c>discover { players { lookupPlayer } }</c>.</summary>
public sealed record LookupData(PlayersDiscover Discover);
