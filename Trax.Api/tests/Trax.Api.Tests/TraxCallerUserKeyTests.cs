using System.Security.Claims;
using AwesomeAssertions;
using Microsoft.AspNetCore.Http;
using NSubstitute;
using Trax.Api.Auth;
using Trax.Effect.Enums;
using Trax.Mediator.Services.TrustedExecution;
using Trax.StateMachine.Persistence;

namespace Trax.Api.Tests;

/// <summary>
/// <see cref="TraxCaller.UserKey"/>: the principal's id, or in a run a user-owned machine instance
/// invoked, the instance's owner. Never a throw, and never an authenticated caller.
/// </summary>
[TestFixture]
public class TraxCallerUserKeyTests
{
    private sealed record Order(string CustomerId, int Number);

    private static readonly Order[] Orders = [new("ada", 1), new("lin", 2)];

    [Test]
    public void In_an_invoked_run_a_filter_reads_the_instances_owner()
    {
        var caller = Caller(user: null);

        using (UseRun(new InvokedRun("checkout", Guid.NewGuid(), SnapshotOwnerKind.User, "ada")))
        {
            caller.UserKey.Should().Be("ada");
            Filter(caller).Should().Equal(1);
            caller.IsAuthenticated.Should().BeFalse("the owner does not authenticate anyone");
            caller.Principal.Should().BeNull();
            caller.IsInRole("staff").Should().BeFalse("the owner carries no roles");
        }

        caller.UserKey.Should().BeNull();
    }

    [Test]
    public void Outside_a_run_with_no_principal_the_filter_matches_nothing()
    {
        var caller = Caller(user: null);

        caller.UserKey.Should().BeNull();
        Filter(caller).Should().BeEmpty();
    }

    [Test]
    public void A_run_a_system_owned_instance_invoked_has_no_key()
    {
        var caller = Caller(user: null);

        using (
            UseRun(
                new InvokedRun("restock", Guid.NewGuid(), SnapshotOwnerKind.System, UserKey: null)
            )
        )
            Filter(caller).Should().BeEmpty();
    }

    [Test]
    public void A_run_whose_owner_cannot_be_told_has_no_key_and_does_not_throw()
    {
        var caller = Caller(user: null);

        using (
            InvokedRunScope.Use(
                new InvokedRunScope.Resolution(Run: null, Refusal: "the instance no longer exists")
            )
        )
        {
            caller.UserKey.Should().BeNull();
            Filter(caller).Should().BeEmpty();
        }
    }

    [Test]
    public void The_principal_wins_and_its_roles_answer_IsInRole()
    {
        var caller = Caller(new TraxPrincipal("lin", "Lin", ["staff"]));

        using (UseRun(new InvokedRun("checkout", Guid.NewGuid(), SnapshotOwnerKind.User, "ada")))
        {
            caller.UserKey.Should().Be("TraxApiKey:lin");
            caller.IsInRole("staff").Should().BeTrue();
            caller.IsInRole("Staff").Should().BeFalse("roles compare ordinally");
        }
    }

    // The query filter an app writes: a non-null column against the caller's key.
    private static IEnumerable<int> Filter(TraxCaller caller) =>
        Orders
            .Where(o => string.Equals(o.CustomerId, caller.UserKey, StringComparison.Ordinal))
            .Select(o => o.Number);

    private static IDisposable UseRun(InvokedRun run) =>
        InvokedRunScope.Use(new InvokedRunScope.Resolution(run, Refusal: null));

    private static TraxCaller Caller(TraxPrincipal? user)
    {
        var accessor = Substitute.For<IHttpContextAccessor>();
        accessor.HttpContext.Returns(
            user is null
                ? null
                : new DefaultHttpContext { User = user.ToClaimsPrincipal("TraxApiKey") }
        );
        return new TraxCaller(accessor, new TrustedExecutionScope());
    }
}
