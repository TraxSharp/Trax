// ---------------------------------------------------------------------------
// Trax Scheduler with the operations console
//
// Runs the HelloWorld train every 20 seconds and shows each run in the operations console.
// In Development it runs with no database: the in-memory provider keeps every run in
// this process and loses it on restart. Set ConnectionStrings__Trax to use Postgres,
// which it needs anywhere else. README.md says how to switch to Postgres, add a train
// and run the tests; https://traxsharp.net/docs/reference/templates describes
// every file.
//
// Try it (Development, which `dotnet run` starts through launchSettings.json):
//   dotnet run
//   http://localhost:5401/trax/dashboard   the operations console
//   Paste the operator key when it asks: operator-key-do-not-use-in-production
//
// Outside Development there is no demo key and the console is not served
// (/trax/dashboard is a 404) until you choose who may use it. See "Before deploying" in
// README.md.
// ---------------------------------------------------------------------------

using Microsoft.AspNetCore.HttpOverrides;
using Trax.Api.Auth.ApiKey;
using Trax.Api.Dashboard.Extensions;
using Trax.Api.Extensions;
using Trax.Api.GraphQL.Extensions;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;
using Trax.Effect.Provider.Parameter.Extensions;
using Trax.Mediator.Extensions;
using Trax.Samples.Scheduler.Auth;
using Trax.Samples.Scheduler.Trains.HelloWorld;
using Trax.Scheduler.Extensions;
using Trax.Scheduler.Services.Scheduling;

var builder = WebApplication.CreateBuilder(args);

// -- 1. Authentication and authorization --------------------------------------
// The console reads and changes everything through the GraphQL operations namespace, which
// needs the Operator role. The demo key holds it, and it exists only in Development: Trax.Api
// refuses to start a host outside Development with a key containing
// "do-not-use-in-production" registered. Anywhere else, register real credentials (AddHashed
// keys from a secret store, or AddTraxJwtAuth) before removing the IsDevelopment() check:
// https://traxsharp.net/docs/security/secure-a-graphql-host.
// AddAuthentication() stays outside the check. AddTraxApiKeyAuth registers authentication
// itself, so without this line a start outside Development fails in UseAuthentication().
if (builder.Environment.IsDevelopment())
    builder.Services.AddTraxApiKeyAuth(keys =>
        keys.Add(DemoKeys.OperatorKey, id: "operator", DemoKeys.OperatorRole)
    );
builder.Services.AddAuthentication();
builder.Services.AddAuthorization();

// -- Where runs are recorded --------------------------------------------------
// In Postgres when ConnectionStrings:Trax is set (ConnectionStrings__Trax in the environment), so
// runs survive a restart and every process sees the same ones. Without it, in memory, which loses
// them on restart: in Development, or anywhere Trax:AllowInMemory is true (the tests set it).
// Anywhere else the host refuses to start rather than lose every run when it stops.
var traxDatabase = builder.Configuration.GetConnectionString("Trax");
if (
    traxDatabase is null
    && !builder.Environment.IsDevelopment()
    && !builder.Configuration.GetValue<bool>("Trax:AllowInMemory")
)
    throw new InvalidOperationException(
        "ConnectionStrings:Trax is not set. Outside Development this host does not keep its runs in "
            + "memory, where a restart loses them, unless Trax:AllowInMemory is true. Set "
            + "ConnectionStrings__Trax to a Postgres connection string: "
            + "https://traxsharp.net/docs/reference/switch-a-template-to-postgres"
    );

// -- 2. Trax: the effect system, the mediator and the scheduler -----------------
// AddTrax comes before AddTraxGraphQL, which throws without it.
//   UsePostgres/UseInMemory where runs are recorded, chosen above.
//   SaveTrainParameters()  stores each run's input and output, which the console shows.
//   AddJunctionProgress()  records the running junction and lets the console cancel a run
//                          between junctions.
//   AddMediator(...)       registers every train in the assemblies named, under its
//                          interface. Schedule<T> refuses to start for a train it did not
//                          register.
//   AddScheduler(...)      stores each Schedule(...) as a manifest at startup and runs it.
//                          The console needs it: the operations namespace reads the
//                          scheduler's services.
builder.Services.AddTrax(trax =>
    trax.AddEffects(effects =>
            (traxDatabase is null ? effects.UseInMemory() : effects.UsePostgres(traxDatabase))
                .SaveTrainParameters()
                .AddJunctionProgress()
        )
        .AddMediator(typeof(Program).Assembly)
        .AddScheduler(scheduler =>
            scheduler
            // "hello-world" is the manifest's id. Schedule updates the manifest with
            // that id, so renaming it creates a new manifest rather than changing this one.
            .Schedule<IHelloWorldTrain>(
                "hello-world",
                new HelloWorldInput { Name = "Trax" },
                Every.Seconds(20)
            )
        )
);

// -- 3. GraphQL operations ------------------------------------------------------
// The operations namespace (runs, the work queue, dead letters, schedules, and the actions on
// them) is off until exposed, and exposing it without a gate refuses to start. The console
// needs both halves; GateOperations puts the Operator role in front of it.
builder.Services.AddTraxGraphQL(graphql =>
    graphql
        .ExposeOperationQueries()
        .ExposeOperationMutations()
        .GateOperations(roles: DemoKeys.OperatorRole)
);
builder.Services.AddHealthChecks().AddTraxHealthCheck();

// -- Behind a load balancer ----------------------------------------------------
// A load balancer that ends TLS tells the host the caller's address and scheme in
// X-Forwarded-For and X-Forwarded-Proto. The host believes them only from the networks in
// Trax:Proxy:KnownNetworks (CIDR, comma-separated, such as the VPC's 10.0.0.0/16). With none set
// it reads neither header, since ASP.NET Core trusts every sender when it is given no networks.
var proxyNetworks = (builder.Configuration["Trax:Proxy:KnownNetworks"] ?? "").Split(
    ',',
    StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries
);
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.KnownProxies.Clear();
    options.KnownIPNetworks.Clear();
    foreach (var network in proxyNetworks)
        options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
    options.ForwardedHeaders =
        proxyNetworks.Length == 0
            ? ForwardedHeaders.None
            : ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

var app = builder.Build();
app.UseForwardedHeaders();

// A browser that reached the host over HTTPS keeps to HTTPS for it (Strict-Transport-Security).
// Sent only on HTTPS requests, so not in Development, where the host is http://localhost.
if (!app.Environment.IsDevelopment())
    app.UseHsts();

app.UseAuthentication();
app.UseAuthorization();
app.UseTraxGraphQL();
app.MapHealthChecks("/trax/health");

// -- 4. Operations console (Development only) ----------------------------------
// The console can queue, run and cancel trains and change scheduler settings. Each request it
// sends needs the operator key, which it asks for on every load. UseTraxApiDashboard() refuses
// to start until it is told who may load the page. AllowAnonymousShell() puts no sign-in in
// front of the page, so it is declared only here, and the console is not served outside
// Development. To serve it elsewhere, add a sign-in the browser carries (a cookie or OpenID
// Connect), choose RequirePolicy("<policy>") or RequireRoles("<role>") instead, and drop the
// IsDevelopment() check: https://traxsharp.net/docs/sdk-reference/api-dashboard/use-trax-api-dashboard.
if (app.Environment.IsDevelopment())
    app.UseTraxApiDashboard(dashboard => dashboard.AllowAnonymousShell());

// Serves, or, for a deployment step, migrates the database (--trax-migrate) or reports what the
// host needs from its deployment (--trax-export-deploy) and exits.
await app.RunTraxAsync(args).ConfigureAwait(false);
