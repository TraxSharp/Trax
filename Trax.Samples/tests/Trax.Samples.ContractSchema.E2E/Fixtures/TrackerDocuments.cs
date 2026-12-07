using Trax.Client;

namespace Trax.Samples.ContractSchema.E2E.Fixtures;

/// <summary>The operations Tracker's client sends, as it would write them against the file.</summary>
public static class TrackerDocuments
{
    public static readonly TraxDocument<TraxNoVariables, ServerData> Server = new(
        "Server",
        TraxOperationKind.Query,
        Id: null,
        "query Server { server { name version features } }"
    );

    public static readonly TraxDocument<SessionVariables, SessionData> Session = new(
        "Session",
        TraxOperationKind.Query,
        Id: null,
        "query Session($id: ID!) { session(id: $id) { id name state people actions } }"
    );

    public static readonly TraxDocument<JoinVariables, JoinData> Join = new(
        "Join",
        TraxOperationKind.Mutation,
        Id: null,
        "mutation Join($input: JoinInput!) { joinSession(input: $input) { id state people actions } }"
    );

    public static readonly TraxDocument<SessionVariables, SessionChangedData> SessionChanged = new(
        "SessionChanged",
        TraxOperationKind.Subscription,
        Id: null,
        "subscription SessionChanged($id: ID!) { sessionChanged(id: $id) { id state people actions } }"
    );
}
