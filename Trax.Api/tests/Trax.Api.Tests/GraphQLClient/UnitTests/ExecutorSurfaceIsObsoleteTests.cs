using System.Reflection;
using AwesomeAssertions;
using Trax.Api.GraphQL.Client;
using Trax.Core.Extensions;

namespace Trax.Api.Tests.GraphQLClient.UnitTests;

/// <summary>
/// Everything that hands out the outbound executor is obsolete, each pointing at <c>Trax.Client</c> and saying when it
/// goes. The members are found by name, because naming them in code is the warning this asserts.
/// </summary>
[TestFixture]
public class ExecutorSurfaceIsObsoleteTests
{
    private static readonly Assembly ClientAssembly = typeof(ServiceExtensions).Assembly;

    private static IEnumerable<TestCaseData> ExecutorSurface()
    {
        yield return new TestCaseData(
            ClientAssembly.GetType(
                "Trax.Api.GraphQL.Client.IGraphQLClientExecutor",
                throwOnError: true
            )
        ).SetName("IGraphQLClientExecutor");
        yield return new TestCaseData(
            ClientAssembly.GetType(
                "Trax.Api.GraphQL.Client.GraphQLClientExecutor",
                throwOnError: true
            )
        ).SetName("GraphQLClientExecutor");
        yield return new TestCaseData(
            typeof(ServiceExtensions).GetMethod("AddTraxGraphQLClient")
        ).SetName("AddTraxGraphQLClient");
        yield return new TestCaseData(
            typeof(ServiceExtensions).GetMethod("AddKeyedTraxGraphQLClient")
        ).SetName("AddKeyedTraxGraphQLClient");
    }

    [TestCaseSource(nameof(ExecutorSurface))]
    public void Is_obsolete_pointing_at_Trax_Client(MemberInfo? member)
    {
        var found = member.NotNull();
        var obsolete = found.GetCustomAttribute<ObsoleteAttribute>();

        obsolete.Should().NotBeNull($"{found.Name} hands out the executor Trax.Client replaces");
        var message = obsolete.NotNull().Message;
        message.Should().Contain("Trax.Client");
        message
            .Should()
            .Contain("https://traxsharp.net/docs/sdk-reference/client-api/dotnet-client");
        message.Should().EndWith("It is removed at the next major.");
        obsolete.IsError.Should().BeFalse("a caller keeps building until the next major");
    }
}
