namespace Trax.Api.Tests.Contracts;

/// <summary>The Tracker contract: a schema the Tracker app owns, which a Widgets host serves.</summary>
public static class TrackerContract
{
    public const string Sdl = """
        # Tracker's context protocol. Tracker owns this file; a server serves it as written.
        schema {
          query: Query
          mutation: Mutation
        }

        type Query {
          "Discovery. Needs no sign-in."
          server: Server!

          "An item, or null when the server doesn't know it."
          item(owner: String!, repo: String!, number: Int!): Item
        }

        type Mutation {
          "File work against an item. Repeating a key answers the first answer."
          fileWork(input: FileWorkInput!): FileWorkResult!
        }

        type Server {
          name: String!
          version: Int!
          features: [String!]!
        }

        enum ItemKind {
          ISSUE
          PULL_REQUEST
        }

        type Item {
          kind: ItemKind!
          title: String!
          "Up to 20 are shown."
          notes: [Note!]!
        }

        type Note {
          label: String!
          url: String
        }

        input FileWorkInput {
          idempotencyKey: ID!
          title: String!
          kind: ItemKind!
        }

        type FileWorkResult {
          url: String
          runs: Int!
        }
        """;
}
