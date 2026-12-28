using Microsoft.AspNetCore.Hosting;
using Shopfront.Auth;
using Shopfront.Tests.Agent;
using Shopfront.Tests.Generated;

namespace Shopfront.Tests.IntegrationTests;

// The support agent against the hub, signed in with its own role. It fills in and sends Ada's
// return from her email; a return her email gives no reason for is refused with the feature's
// message; and accepting one is not its to do.
public class SupportAgentTests : ShopHubTests
{
    private const string AnOrder = "3f2b8c1e-5d4a-4f7b-9c2e-1a6d8e0b7f45";

    private StringWriter _log = new();

    // As deployed: only registered documents run.
    protected override void ConfigureHost(IWebHostBuilder host)
    {
        base.ConfigureHost(host);
        host.UseSetting("PersistedOperations:Require", "true");
    }

    [SetUp]
    public void NewLog() => _log = new StringWriter();

    [TearDown]
    public async ValueTask WriteTheLog()
    {
        await TestContext.Out.WriteAsync(_log.ToString()).ConfigureAwait(false);
        await _log.DisposeAsync().ConfigureAwait(false);
    }

    // Ada starts a return on the storefront; her email says the rest.
    private async Task<Guid> AdaStartsAReturn() =>
        (
            await Shop("ada", Roles.Customer)
                .OrderReturn.StartAsync(requestId: $"s-{Guid.NewGuid():N}")
                .ConfigureAwait(false)
        )
            .Data
            ?.Id
        ?? throw new InvalidOperationException("The return did not start.");

    private SupportAgent Agent() => new(Shop("sam", Roles.SupportAgent), _log);

    [Test]
    public async Task AnEmailWithAReason_IsFilledInAndSentToBeChecked()
    {
        var id = await AdaStartsAReturn();

        var move = await Agent().Handle(new CustomerEmail(id, AnOrder, "It arrived broken"));

        move.Should().Be(new Move(OrderReturnMachineState.Checking, Problem: null, Message: null));
        _log.ToString()
            .Should()
            .Be($"return {id}: describe ok, Draft\nreturn {id}: send ok, Checking\n");
    }

    [Test]
    public async Task AnEmailWithNoReason_IsRefusedWithTheFeaturesMessage()
    {
        var id = await AdaStartsAReturn();

        var move = await Agent().Handle(new CustomerEmail(id, AnOrder, Why: null));

        move.Should()
            .Be(new Move(State: null, RefusalCode.GuardFailed, "Say why you are sending it back."));
    }

    [Test]
    public async Task TheAgent_IsNotAllowedToAcceptAReturn()
    {
        var id = await AdaStartsAReturn();

        var move = await Agent().Fire("accept", id);

        move.Problem.Should().Be(RefusalCode.Forbidden);
    }
}
