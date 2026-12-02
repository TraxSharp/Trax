using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Decisions;
using Trax.Samples.Shared.Testing;
using Trax.Samples.SupportDesk.Api.Deciders;
using Trax.StateMachine.Gherkin.Reqnroll;

namespace Trax.Samples.SupportDesk.E2E.Fixtures;

/// <summary>
/// Boots the SupportDesk host against a dedicated test database (<c>supportdesk_e2e_tests</c>, which CI provisions),
/// with persisted operations required as it ships, and with no model: the feature bindings' decider answers every
/// decision under the key the lexicon names, from the When that names its outcome. So the features check the routing,
/// and the host's own rules (the refund limit among them) still decide where an answer goes.
/// </summary>
public class SupportDeskApiFactory : SampleApiFactory<Api.Program>
{
    public const string DefaultConnectionString =
        "Host=localhost;Port=5432;Database=supportdesk_e2e_tests;Username=trax;Password=trax123;"
        + "Maximum Pool Size=20;Minimum Pool Size=0";

    protected override string ConnectionString => TestPostgres.WithPort(DefaultConnectionString);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseEnvironment("Development");
        builder.UseSetting("SupportDesk:MachineSweepInterval", "00:00:00.200");
        builder.ConfigureTestServices(services =>
            services.AddKeyedSingleton<IDecider>(KeywordTriage.Key, TraxFeatures.Decider)
        );
    }
}
