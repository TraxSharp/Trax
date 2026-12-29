using Reqnroll;
using Trax.Core.Extensions;
using Trax.Samples.Shared.Testing;
using Trax.Samples.SupportDesk.Api.Auth;
using Trax.Samples.SupportDesk.E2E.Fixtures;
using Trax.StateMachine;
using Trax.StateMachine.Gherkin;
using Trax.StateMachine.Gherkin.Reqnroll;

namespace Trax.Samples.SupportDesk.E2E;

/// <summary>
/// Starts the SupportDesk host once and points the Trax feature bindings at it: every person of every scenario signs in
/// with a token of their own, so no scenario sees another's tickets, and every request goes by the persisted id the
/// committed client manifest holds, since the host runs no other.
/// </summary>
[Binding]
public sealed class Hooks
{
    private static SupportDeskApiFactory? s_factory;

    [BeforeTestRun]
    public static async Task Start()
    {
        s_factory = new SupportDeskApiFactory();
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
                .ReadDirectory(Path.Combine(AppContext.BaseDirectory, "features"))
                .NotNull()
                .GlossaryOrThrow();
            o.Manifest = manifest;
            o.Credential = DemoFeatureCredentials.PerPerson(DemoTokens.Issuer);
            // A decision is asked when its state is entered, and answered once the When that names its outcome is read.
            o.Slack = TimeSpan.FromSeconds(15);
        });
    }

    /// <summary>
    /// A scenario tagged <c>@in-memory</c> shows what a decision called off does. Only the host cancels a decision's run,
    /// so no step can make it happen there; it runs in memory (<see cref="InMemoryRunTests"/>), not here.
    /// </summary>
    [BeforeScenario("in-memory")]
    public void InMemoryOnly() =>
        // ci-skip-allowed: an @in-memory scenario runs in InMemoryRunTests, not here.
        Assert.Ignore(
            "Runs in memory only: a decision is called off only when the host cancels its run."
        );

    [AfterTestRun]
    public static async Task Stop()
    {
        if (s_factory is not null)
            await s_factory.DisposeAsync().ConfigureAwait(false);
        Npgsql.NpgsqlConnection.ClearAllPools();
    }
}
