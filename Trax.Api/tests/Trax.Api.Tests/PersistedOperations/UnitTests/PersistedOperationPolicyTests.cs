using AwesomeAssertions;
using Trax.Api.GraphQL.PersistedOperations.Configuration;
using Trax.Api.GraphQL.PersistedOperations.Middleware;

namespace Trax.Api.Tests.PersistedOperations.UnitTests;

/// <summary>
/// The decision persisted-operation enforcement takes for a document the caller sent inline.
/// How a document arrives is covered by <c>PersistedOperationTransportTests</c>; these pin what
/// is decided once it has.
/// </summary>
[TestFixture]
public class PersistedOperationPolicyTests
{
    private static PersistedOperationPolicy Build(Action<PersistedOperationsBuilder> configure)
    {
        var builder = new PersistedOperationsBuilder().SingleNode();
        configure(builder);
        var options = builder.Build();
        return new PersistedOperationPolicy(options, new AllowlistMatcher(options));
    }

    private static PersistedOperationDecision Decide(
        PersistedOperationPolicy policy,
        string query,
        string? operationName = null,
        string? documentId = null
    ) => policy.Decide(operationName, documentId, GraphQLDocumentParser.TryParse(query));

    [Test]
    public void InlineDocument_RequirePersisted_IsRejected()
    {
        Decide(Build(b => b.RequirePersisted(require: true)), "{ user { id } }")
            .Should()
            .Be(PersistedOperationDecision.Reject);
    }

    [Test]
    public void InlineDocument_ShadowMode_IsLogged()
    {
        Decide(
                Build(b => b.RequirePersisted(require: false).LogNonPersistedRequests(log: true)),
                "{ user { id } }"
            )
            .Should()
            .Be(PersistedOperationDecision.Log);
    }

    [Test]
    public void InlineDocument_AllowlistedByName_PassesThrough()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true).AllowOperations("DevExplore")),
                "query DevExplore { user { id } }",
                operationName: "DevExplore"
            )
            .Should()
            .Be(PersistedOperationDecision.PassThrough);
    }

    [Test]
    public void InlineDocument_AllowlistedByPredicate_PassesThrough()
    {
        Decide(
                Build(b =>
                    b.RequirePersisted(require: true)
                        .AllowOperationsMatching(s =>
                            s.StartsWith("dev_", StringComparison.Ordinal)
                        )
                ),
                "query dev_something { user { id } }",
                operationName: "dev_something"
            )
            .Should()
            .Be(PersistedOperationDecision.PassThrough);
    }

    [Test]
    public void InlineDocument_AllowlistedByDocumentId_WhenNoNameIsGiven_PassesThrough()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true).AllowOperations("dev_doc")),
                "{ user { id } }",
                documentId: "dev_doc"
            )
            .Should()
            .Be(PersistedOperationDecision.PassThrough);
    }

    [Test]
    public void ManagementMutation_PassesThrough()
    {
        // Persisting the upload mutation by id would be a chicken-and-egg.
        Decide(
                Build(b => b.RequirePersisted(require: true).GateManagement(roles: "admin")),
                """
                mutation {
                  persistedOperations {
                    uploadPersistedOperation(input: { id: "x", document: "{ x }" }) { success }
                  }
                }
                """
            )
            .Should()
            .Be(PersistedOperationDecision.PassThrough);
    }

    [Test]
    public void ManagementQuery_PassesThrough()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true).GateManagement(roles: "admin")),
                "query { persistedOperations { persistedOperations { totalCount } } }"
            )
            .Should()
            .Be(PersistedOperationDecision.PassThrough);
    }

    [Test]
    public void Without_a_management_gate_a_root_persistedOperations_document_is_not_carved_out()
    {
        // The management fields are not served, so a root field of that name is the host's own
        // and gets no pass from this package.
        Decide(
                Build(b => b.RequirePersisted(require: true)),
                "query { persistedOperations { persistedOperations { totalCount } } }"
            )
            .Should()
            .Be(PersistedOperationDecision.Reject);
    }

    [Test]
    public void ManagementUnderTheOperationsNamespace_IsRejected()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true)),
                "query { operations { persistedOperations { persistedOperations { totalCount } } } }"
            )
            .Should()
            .Be(
                PersistedOperationDecision.Reject,
                "the management fields live at the root, and operations holds nothing of them"
            );
    }

    [Test]
    public void AnInlineOperationsRead_IsRejected()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true)),
                "query { operations { machineDocuments { id } } }"
            )
            .Should()
            .Be(
                PersistedOperationDecision.Reject,
                "the only inline carve-out is root persistedOperations; a client reads machine document ids "
                    + "from the exported client manifest"
            );
    }

    [Test]
    public void ManagementMixedWithAnOperationsRead_IsRejected()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true)),
                """
                query {
                  persistedOperations { persistedOperations { totalCount } }
                  operations { executions { totalCount } }
                }
                """
            )
            .Should()
            .Be(PersistedOperationDecision.Reject);
    }

    [Test]
    public void ManagementFieldNamedInAnArgument_IsRejected()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true)),
                """query { user(name: "persistedOperations") { id } }"""
            )
            .Should()
            .Be(
                PersistedOperationDecision.Reject,
                "the name inside a string argument is data, not a selection"
            );
    }

    [Test]
    public void FieldAliasedToTheManagementName_IsRejected()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true)),
                "query { persistedOperations: __typename user { id } }"
            )
            .Should()
            .Be(PersistedOperationDecision.Reject, "an alias is a response key, not a selection");
    }

    [Test]
    public void ManagementMixedWithAnotherRootField_IsRejected()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true)),
                """
                mutation {
                  persistedOperations {
                    uploadPersistedOperation(input: { id: "x", document: "{ x }" }) { success }
                  }
                  operations { deadLetters { totalCount } }
                }
                """
            )
            .Should()
            .Be(PersistedOperationDecision.Reject);
    }

    [Test]
    public void DocumentThatDoesNotParse_IsRejected()
    {
        Decide(Build(b => b.RequirePersisted(require: true)), "query { persistedOperations {")
            .Should()
            .Be(PersistedOperationDecision.Reject);
    }

    [Test]
    public void Introspection_UnderEnforcement_IsRejectedByDefault()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true)),
                "query IntrospectionQuery { __schema { types { name } } }",
                operationName: "IntrospectionQuery"
            )
            .Should()
            .Be(PersistedOperationDecision.Reject, "introspection is a document sent as text");
        Decide(Build(b => b.RequirePersisted(require: true)), "{ __typename }")
            .Should()
            .Be(PersistedOperationDecision.Reject);
    }

    [Test]
    public void Introspection_WithAllowIntrospection_PassesThrough()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true).AllowIntrospection()),
                "query IntrospectionQuery { __schema { types { name } } }",
                operationName: "IntrospectionQuery"
            )
            .Should()
            .Be(PersistedOperationDecision.PassThrough);
    }

    [Test]
    public void UnnamedIntrospection_WithAllowIntrospection_PassesThrough()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true).AllowIntrospection()),
                "{ __schema { types { name } } }"
            )
            .Should()
            .Be(PersistedOperationDecision.PassThrough);
    }

    [Test]
    public void DocumentNamedIntrospectionQuery_SelectingData_IsRejected()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true).AllowIntrospection()),
                "query IntrospectionQuery { users { id } }",
                operationName: "IntrospectionQuery"
            )
            .Should()
            .Be(PersistedOperationDecision.Reject);
    }

    [Test]
    public void Introspection_WithDisableIntrospection_IsRejected()
    {
        Decide(
                Build(b => b.RequirePersisted(require: true).DisableIntrospection()),
                "{ __schema { types { name } } }"
            )
            .Should()
            .Be(PersistedOperationDecision.Reject);
    }
}
