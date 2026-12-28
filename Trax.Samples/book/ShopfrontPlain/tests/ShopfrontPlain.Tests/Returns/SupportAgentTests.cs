using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Returns;
using ShopfrontPlain.Tests.Agent;

namespace ShopfrontPlain.Tests.Returns;

// The support agent against the hub, signed in with its own role. It fills in and sends Ada's
// return from her email, and the reads and moves are recorded; a return her email gives no reason
// for is refused with the feature's message; and accepting one is not its to do.
[TestFixture]
public class SupportAgentTests
{
    private const string AnOrder = "3f2b8c1e-5d4a-4f7b-9c2e-1a6d8e0b7f45";

    private WebApplicationFactory<Program>? app;
    private StringWriter log = new();

    [SetUp]
    public async Task StartTheApplication()
    {
        log = new StringWriter();
        await TestDatabase.Reset().ConfigureAwait(false);
        app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseEnvironment("Development")
                .UseSetting("ConnectionStrings:Shopfront", TestDatabase.Tests)
        );
    }

    [TearDown]
    public async Task StopTheApplication()
    {
        await TestContext.Out.WriteAsync(log.ToString()).ConfigureAwait(false);
        await log.DisposeAsync().ConfigureAwait(false);
        if (app is not null)
            await app.DisposeAsync().ConfigureAwait(false);
    }

    private HttpClient SignedIn(string user, string role)
    {
        var client = (app ?? throw new InvalidOperationException("Not started.")).CreateClient();
        client.DefaultRequestHeaders.Authorization = new(
            "Bearer",
            DevJwt.Mint(user, role, TimeProvider.System)
        );
        return client;
    }

    // Ada starts a return on the storefront; her email says the rest.
    private async Task<Guid> AdaStartsAReturn()
    {
        using var ada = SignedIn("ada", Roles.Customer);
        var response = await ada.PostAsync("/api/returns", content: null).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var ret = await response.Content.ReadFromJsonAsync<ReturnDto>().ConfigureAwait(false);
        return (ret ?? throw new InvalidOperationException("The hub answered nothing.")).Id;
    }

    [Test]
    public async Task AnEmailWithAReason_IsFilledInAndSentToBeChecked()
    {
        var id = await AdaStartsAReturn().ConfigureAwait(false);
        using var hub = SignedIn("sam", Roles.SupportAgent);

        var move = await new SupportAgent(hub, log)
            .Handle(new CustomerEmail(id, AnOrder, "It arrived broken"))
            .ConfigureAwait(false);

        move.Should().Be(new Move("Checking", Problem: null, Message: null));
        log.ToString()
            .Should()
            .Be($"return {id}: describe ok, Draft\nreturn {id}: send ok, Checking\n");
        var db = TestDatabase.NewContext();
        await using (db.ConfigureAwait(false))
        {
            var reads = await db
                .StaffReads.Where(r => r.ReturnId == id)
                .ToListAsync()
                .ConfigureAwait(false);
            reads.Select(r => r.Actor).Should().Equal("sam", "sam");
            var moves = await db
                .ReturnTransitions.Where(t => t.ReturnId == id && t.Actor == "sam")
                .Select(t => t.Move)
                .ToListAsync()
                .ConfigureAwait(false);
            moves.Should().BeEquivalentTo(ReturnRules.Describe, ReturnRules.Send);
        }
    }

    [Test]
    public async Task AnEmailWithNoReason_IsRefusedWithTheFeaturesMessage()
    {
        var id = await AdaStartsAReturn().ConfigureAwait(false);
        using var hub = SignedIn("sam", Roles.SupportAgent);

        var move = await new SupportAgent(hub, log)
            .Handle(new CustomerEmail(id, AnOrder, Why: null))
            .ConfigureAwait(false);

        move.Should().Be(new Move(State: null, "GUARD_FAILED", "Say why you are sending it back."));
    }

    [Test]
    public async Task TheAgent_IsNotAllowedToAcceptAReturn()
    {
        var id = await AdaStartsAReturn().ConfigureAwait(false);
        using var hub = SignedIn("sam", Roles.SupportAgent);

        var move = await new SupportAgent(hub, log).Fire("accept", id).ConfigureAwait(false);

        move.Problem.Should().Be("FORBIDDEN");
    }
}
