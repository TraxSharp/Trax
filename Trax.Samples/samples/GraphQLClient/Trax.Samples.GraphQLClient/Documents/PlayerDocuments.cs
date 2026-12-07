using Trax.Client;

namespace Trax.Samples.GraphQLClient.Documents;

/// <summary>
/// The documents the sample sends to its player server, which is a plain HotChocolate server, not a Trax host. Each is
/// typed by its variables and its data. They are written out by hand so the sample reads on its own; in an app,
/// <c>trax client --schema players.graphql --documents 'ops/*.graphql' --target dotnet</c> generates documents like
/// these from the server's schema file. <see cref="TraxDocument.Id"/> is null: the server runs each document as text.
/// </summary>
public static class PlayerDocuments
{
    private const string PlayerFields =
        "id name level rank guild { id name } inventory { id name category }";

    /// <summary>A player by id, through the root <c>player</c> field.</summary>
    public static readonly TraxDocument<PlayerVariables, PlayerData> Player = new(
        "Player",
        TraxOperationKind.Query,
        Id: null,
        $"query Player($id: String!) {{ player(id: $id) {{ {PlayerFields} }} }}"
    );

    /// <summary>The same player through <c>discover.players</c>, the envelope a Trax host puts its queries in.</summary>
    public static readonly TraxDocument<PlayerVariables, LookupData> LookupPlayer = new(
        "LookupPlayer",
        TraxOperationKind.Query,
        Id: null,
        $"query LookupPlayer($id: String!) {{ discover {{ players {{ lookupPlayer(id: $id) {{ {PlayerFields} }} }} }} }}"
    );

    /// <summary>Renames a player and reads it back.</summary>
    public static readonly TraxDocument<RenameVariables, RenameData> RenamePlayer = new(
        "RenamePlayer",
        TraxOperationKind.Mutation,
        Id: null,
        $"mutation RenamePlayer($input: RenamePlayerInput!) {{ renamePlayer(input: $input) {{ {PlayerFields} }} }}"
    );
}
