namespace Trax.Api.Tests.Contracts;

/// <summary>A Tracker contract with a subscription: a session's changes, for its participants.</summary>
public static class TrackerSessionContract
{
    public const string Sdl = """
        type Query {
          "Discovery. Needs no sign-in."
          server: Server!
        }

        type Subscription {
          "The session each time it changes, while the caller may follow it."
          sessionChanged(id: ID!): Session!
        }

        type Server {
          name: String!
          version: Int!
          features: [String!]!
        }

        type Session {
          id: ID!
          title: String!
        }
        """;
}
