using HotChocolate.Execution.Configuration;

namespace Trax.Samples.GraphQLClient.Schema;

/// <summary>
/// The sample server's GraphQL schema, applied to <c>AddGraphQLServer()</c> by the sample's <c>Program.cs</c> and by
/// its E2E suite, so both serve the same schema.
/// </summary>
public static class PlayerSchemaConfiguration
{
    public static void Configure(IRequestExecutorBuilder builder) =>
        builder
            .AddQueryType<PlayerQuery>()
            .AddMutationType<PlayerMutation>()
            .DisableIntrospection(disable: false);
}
