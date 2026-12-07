using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Trax.Api.Auth.Jwt;
using Trax.Api.Auth.Jwt.Testing;
using Trax.Api.Extensions;
using Trax.Api.GraphQL.Extensions;
using Trax.Core.Extensions;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.Provider.Json.Extensions;
using Trax.Mediator.Extensions;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Servers.Server;

namespace Trax.Samples.ContractSchema.E2E.Ollo;

/// <summary>
/// A context server for Ollo: serves Ollo's <c>ollo-context.graphql</c>, unchanged, at
/// <c>/ollo/graphql</c> through the registration and trains <c>trax generate --contract</c> wrote
/// from it, on Kestrel at a free port. Callers sign in with a bearer token, as Ollo's do.
/// </summary>
public sealed class OlloHost : IAsyncDisposable
{
    private const string Issuer = "https://widgets.example";
    private const string Audience = "ollo";
    private static readonly byte[] Key = Encoding.UTF8.GetBytes(new string('w', 32));

    private readonly WebApplication _app;

    private OlloHost(WebApplication app, Uri endpoint)
    {
        _app = app;
        Endpoint = endpoint;
    }

    /// <summary>Where Ollo's schema is served.</summary>
    public Uri Endpoint { get; }

    public OlloDesk Desk => _app.Services.GetRequiredService<OlloDesk>();

    public IServiceProvider Services => _app.Services;

    /// <summary>A token for <paramref name="login"/>, as Ollo holds after the device flow.</summary>
    public static string TokenFor(string login) =>
        TestTokenIssuer
            .Symmetric(Issuer, Audience, Key)
            .Mint(token => token.WithSubject(login).WithClaim("name", login));

    public static async Task<OlloHost> StartAsync()
    {
        // In Development, so the schema download the first test reads is served.
        var builder = WebApplication.CreateBuilder(
            new WebApplicationOptions { EnvironmentName = Environments.Development }
        );
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        var services = builder.Services;
        services.AddTraxJwtAuth(jwt => jwt.UseSymmetricKey(Issuer, Audience, Key));
        services.AddTrax(trax =>
            trax.AddEffects(effects => effects.UseInMemory().AddJson())
                .AddMediator(mediator =>
                    mediator
                        .ScanAssemblies(typeof(IServerTrain).Assembly)
                        .AllowMissingAuthorizationService()
                )
        );
        services.AddTraxApi();
        services.AddSingleton<OlloDesk>();
        services.AddTraxGraphQL(graphql => graphql.AddOlloContextContract());

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseTraxGraphQL();
        await app.StartAsync(CancellationToken.None).ConfigureAwait(false);
        var address = app
            .Services.GetRequiredService<IServer>()
            .Features.Get<IServerAddressesFeature>()
            .NotNull()
            .Addresses.First();
        return new OlloHost(app, new Uri(new Uri(address), "/ollo/graphql"));
    }

    public async ValueTask DisposeAsync()
    {
        await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
        await _app.DisposeAsync().ConfigureAwait(false);
    }
}
