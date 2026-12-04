using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Hosting;

namespace Trax.Samples.ContractSchema.E2E.Fixtures;

/// <summary>
/// Hosts the Widgets sample on Kestrel at a free port, in Development so its demo keys exist. A
/// real port, because Tracker's client follows the push over a real socket.
/// </summary>
public sealed class WidgetsFactory : WebApplicationFactory<Program>
{
    public WidgetsFactory()
    {
        UseKestrel(0);
        StartServer();
    }

    /// <summary>Where Tracker's contract is served.</summary>
    public Uri Tracker => new(ClientOptions.BaseAddress, "/tracker/graphql");

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseEnvironment(Environments.Development);
}
