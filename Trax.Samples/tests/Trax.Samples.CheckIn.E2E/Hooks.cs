using Reqnroll;
using Trax.Core.Extensions;
using Trax.Samples.CheckIn.Api.Auth;
using Trax.Samples.CheckIn.E2E.Fixtures;
using Trax.Samples.Shared.Testing;
using Trax.StateMachine;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Gherkin.Reqnroll;

namespace Trax.Samples.CheckIn.E2E;

/// <summary>
/// Starts the CheckIn host once and points the Trax feature bindings at it: every person of every scenario signs in
/// with a token of their own, so no scenario sees another's bookings or desks, and every request goes by the persisted
/// id the page's client manifest holds, since the host runs no other.
/// </summary>
[Binding]
public sealed class Hooks
{
    private static CheckInApiFactory? s_factory;

    [BeforeTestRun]
    public static async Task Start()
    {
        s_factory = new CheckInApiFactory();
        var client = s_factory.CreateClient();
        var manifest = ClientManifest.Read(
            await File.ReadAllTextAsync(
                    Path.Combine(AppContext.BaseDirectory, "client", "manifest.json")
                )
                .ConfigureAwait(false)
        );
        TraxFeatures.Configure(o =>
        {
            o.Host = s_factory.Services;
            o.Client = client;
            o.Glossary = Lexicon
                .ReadDirectory(
                    Path.Combine(AppContext.BaseDirectory, "features"),
                    [typeof(Trax.Samples.CheckIn.Trains.IIssueBoardingPassTrain).Assembly]
                )
                .NotNull()
                .GlossaryOrThrow();
            o.Manifest = manifest;
            o.Credential = DemoFeatureCredentials.PerPerson(DemoTokens.Issuer);
        });
    }

    /// <summary>
    /// A scenario tagged <c>@in-memory</c> shows what an outcome the host's own train never produces by itself does
    /// (a boarding pass that cannot be issued, or is called off). It runs in memory (<see cref="InMemoryRunTests"/>), not here.
    /// </summary>
    [BeforeScenario("in-memory")]
    public void InMemoryOnly() =>
        // ci-skip-allowed: an @in-memory scenario runs in InMemoryRunTests, not here.
        Assert.Ignore(
            "Runs in memory only: the host's boarding pass train neither fails nor is called off by itself."
        );

    [AfterTestRun]
    public static async Task Stop()
    {
        if (s_factory is not null)
            await s_factory.DisposeAsync().ConfigureAwait(false);
        Npgsql.NpgsqlConnection.ClearAllPools();
    }
}
