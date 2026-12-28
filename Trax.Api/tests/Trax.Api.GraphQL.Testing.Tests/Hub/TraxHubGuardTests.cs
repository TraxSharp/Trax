namespace Trax.Api.GraphQL.Testing.Tests.Hub;

/// <summary>
/// A hub refuses a host whose assembly references a <c>*.Testing</c> assembly: test support never ships in a host.
/// This assembly references Trax.Api.GraphQL.Testing, so a type of it stands in for such a host.
/// </summary>
public class TraxHubGuardTests
{
    [Test]
    public void A_host_that_references_a_testing_assembly_is_refused()
    {
        FluentActions
            .Invoking(() => new TraxHub<TraxHubGuardTests>((_, _) => "token"))
            .Should()
            .Throw<InvalidOperationException>()
            .WithMessage("*Trax.Api.GraphQL.Testing*must not ship in a host*");
    }

    [Test]
    public void The_test_hub_references_none()
    {
        TestingReferences.Of(typeof(Program).Assembly).Should().BeEmpty();
    }
}
