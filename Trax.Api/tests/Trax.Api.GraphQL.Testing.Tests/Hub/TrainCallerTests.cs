using Microsoft.Extensions.DependencyInjection;
using Trax.Api.Auth;
using Trax.Api.Tests.Hub.Trains;
using Trax.Mediator.Testing;

namespace Trax.Api.GraphQL.Testing.Tests.Hub;

/// <summary>
/// A train test's caller, registered once with <c>As</c>: the junction's <see cref="TraxPrincipal"/> is the one a
/// bearer token for the same user gives, and <see cref="TraxCaller"/> sees it too.
/// </summary>
public class TrainCallerTests
{
    [Test]
    public async Task As_gives_the_train_the_caller_a_bearer_token_would()
    {
        await using var host = TrainTestHost.For<ICallerTrain>().As("ada", "Customer").Build();

        var output = await host.Bus.RunAsync<CallerOutput>(new CallerInput { Note = "n" });

        output.Id.Should().Be("TraxJwt:ada");
    }

    [Test]
    public async Task The_caller_is_one_principal_with_its_roles()
    {
        await using var host = TrainTestHost
            .For<ICallerTrain>()
            .As("ada", "Customer", "Staff")
            .Build();
        await using var scope = host.Services.CreateAsyncScope();

        var principal = scope.ServiceProvider.GetRequiredService<TraxPrincipal>();
        var caller = scope.ServiceProvider.GetRequiredService<TraxCaller>();

        principal.Id.Should().Be("TraxJwt:ada");
        principal.Roles.Should().Equal("Customer", "Staff");
        caller.Principal.Should().BeEquivalentTo(principal);
        caller.IsTrusted.Should().BeFalse();
    }

    [Test]
    public async Task Another_scheme_qualifies_the_id_with_its_name()
    {
        await using var host = TrainTestHost
            .For<ICallerTrain>()
            .As(new TraxPrincipal("key-1", "Key one", ["Customer"]), "TraxApiKey")
            .Build();

        var output = await host.Bus.RunAsync<CallerOutput>(new CallerInput { Note = "n" });

        output.Id.Should().Be("TraxApiKey:key-1");
    }
}
