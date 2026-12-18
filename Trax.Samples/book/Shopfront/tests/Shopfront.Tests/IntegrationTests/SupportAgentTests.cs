using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Shopfront.Auth;
using Shopfront.Tests.Agent;
using Trax.Core.Extensions;
using Trax.StateMachine;

namespace Shopfront.Tests.IntegrationTests;

// The support agent against the hub, signed in with its own role. It fills in and sends Ada's
// return from her email; a return her email gives no reason for is refused with the feature's
// message; and accepting one is not its to do.
[TestFixture]
public class SupportAgentTests
{
    private const string AnOrder = "3f2b8c1e-5d4a-4f7b-9c2e-1a6d8e0b7f45";

    private static readonly ClientManifest Manifest = ClientManifest.Read(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "manifest.json"))
    );

    private WebApplicationFactory<Program>? _app;
    private StringWriter _log = new();

    [SetUp]
    public async Task StartTheApplication()
    {
        _log = new StringWriter();
        await TestDatabase.Reset();
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseEnvironment("Development")
                .UseSetting("ConnectionStrings:Shopfront", TestDatabase.ConnectionString)
                .UseSetting("PersistedOperations:Require", "true")
        );
    }

    [TearDown]
    public async ValueTask StopTheApplication()
    {
        await TestContext.Out.WriteAsync(_log.ToString()).ConfigureAwait(false);
        await _log.DisposeAsync().ConfigureAwait(false);
        if (_app is not null)
            await _app.DisposeAsync().ConfigureAwait(false);
    }

    private HttpClient SignedIn(string user, string role)
    {
        var client = _app.NotNull().CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer",
            DevJwt.Mint(user, role, TimeProvider.System)
        );
        return client;
    }

    // Ada starts a return on the storefront; her email says the rest.
    private async Task<string> AdaStartsAReturn()
    {
        using var ada = SignedIn("ada", Roles.Customer);
        var start = Manifest
            .Machines.Single(m => string.Equals(m.Id, "order-return", StringComparison.Ordinal))
            .Documents.Single(d => string.Equals(d.Operation, "start", StringComparison.Ordinal))
            .Id;
        var response = await ada.PostAsJsonAsync(
                "/trax/graphql",
                new { id = start, variables = new { requestId = $"s-{Guid.NewGuid():N}" } }
            )
            .ConfigureAwait(false);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>().ConfigureAwait(false);
        return body.GetProperty("data")
            .GetProperty("machines")
            .GetProperty("orderReturn")
            .GetProperty("start")
            .GetProperty("id")
            .GetString()
            .NotNull();
    }

    private SupportAgent Agent(HttpClient hub) => new(hub, Manifest, _log);

    [Test]
    public async Task AnEmailWithAReason_IsFilledInAndSentToBeChecked()
    {
        var id = await AdaStartsAReturn();
        using var hub = SignedIn("sam", Roles.SupportAgent);

        var move = await Agent(hub).Handle(new CustomerEmail(id, AnOrder, "It arrived broken"));

        move.Should().Be(new Move("Checking", Problem: null, Message: null));
        _log.ToString()
            .Should()
            .Be($"return {id}: describe ok, Draft\nreturn {id}: send ok, Checking\n");
    }

    [Test]
    public async Task AnEmailWithNoReason_IsRefusedWithTheFeaturesMessage()
    {
        var id = await AdaStartsAReturn();
        using var hub = SignedIn("sam", Roles.SupportAgent);

        var move = await Agent(hub).Handle(new CustomerEmail(id, AnOrder, Why: null));

        move.Should()
            .Be(new Move(State: null, "GUARD_FAILED", "Say why you are sending it back."));
    }

    [Test]
    public async Task TheAgent_IsNotAllowedToAcceptAReturn()
    {
        var id = await AdaStartsAReturn();
        using var hub = SignedIn("sam", Roles.SupportAgent);

        var move = await Agent(hub).Fire("accept", id);

        move.Problem.Should().Be("FORBIDDEN");
    }
}
