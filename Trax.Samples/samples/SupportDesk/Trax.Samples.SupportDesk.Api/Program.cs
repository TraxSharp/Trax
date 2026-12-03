// ─────────────────────────────────────────────────────────────────────────────
// Trax SupportDesk: a help desk whose tickets route themselves
//
// A customer's ticket is a machine written only as features (features/*.feature and features/supportdesk.lexicon).
// Three of its states ask a decision the lexicon declares: which team takes the ticket, whether a follow-up is from an
// upset customer, and how bad an escalated problem is. The features say where every answer goes; a decider supplies
// the answer. A refund is costly, so the refunds team pays back at most 200 on its own and a larger one goes to a
// person, however sure the decider is. `trax machine from-gherkin` derives machines/ from the features, and this host
// serves that directory as committed. There is no C# machine class and no train: each decision runs Trax's own
// library train, which hands the decider the one field the decision is about.
//
// Prerequisites (from the Trax.Samples folder):
//   docker compose up -d database
//   dotnet run --project samples/SupportDesk/Trax.Samples.SupportDesk.Api
// Then sign in and send a ticket over GraphQL, as samples/SupportDesk/README.md shows.
//
// Auth: a token per person from POST /dev/token { "name": "Ada", "role": "customer" }, Development only, signed with
// a demo key that refuses to start anywhere else. Outside Development the host has no sign-in, so nothing is served.
// ─────────────────────────────────────────────────────────────────────────────

using Trax.Api.Dashboard.Extensions;
using Trax.Api.Extensions;
using Trax.Api.GraphQL.Extensions;
using Trax.Api.GraphQL.PersistedOperations.Extensions;
using Trax.Core.Decisions;
using Trax.Effect.Configuration.ClientExport;
using Trax.Effect.Data.Extensions;
using Trax.Effect.Data.Postgres.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.JunctionProvider.Progress.Extensions;
using Trax.Effect.Provider.Json.Extensions;
using Trax.Mediator.Extensions;
using Trax.Samples.Shared.Auth;
using Trax.Samples.SupportDesk.Api;
using Trax.Samples.SupportDesk.Api.Auth;
using Trax.Samples.SupportDesk.Api.Deciders;
using Trax.Scheduler.Extensions;
using Trax.StateMachine.Persistence;

var builder = WebApplication.CreateBuilder(args);

// An export of the client manifest (--trax-export-client) opens no database.
var connectionString =
    builder.Configuration.GetConnectionString("TraxDatabase")
    ?? (
        TraxClientExport.Requested
            ? "Host=localhost"
            : throw new InvalidOperationException("Set ConnectionStrings:TraxDatabase.")
    );

// ── The decider ─────────────────────────────────────────────────────────────
// Every decision in the lexicon says `Decided by: support-model`, so the host answers them with the decider
// registered under that key, and refuses to start without one. KeywordTriage is a rule table standing in for a model;
// a host with a model registers its decider here instead (AddSystemOneDecider, or any IDecider), and nothing else
// changes.
builder.Services.AddKeyedSingleton<IDecider>(KeywordTriage.Key, new KeywordTriage());

// ── Trax ────────────────────────────────────────────────────────────────────
builder.Services.AddTrax(trax =>
    trax.AddEffects(effects =>
            effects
                .UsePostgres(connectionString)
                .AddJson()
                // Reads a run's cancel flag between junctions, so a ticket that leaves a deciding state stops its run.
                .AddJunctionProgress()
                // Records each decision's answer on its run, so the operations console shows it and a requeued run
                // replays the answer rather than asking again.
                .AddDecisionRecording()
        )
        .AddStateMachines(o =>
        {
            // The ticket machine from-gherkin wrote, with who may do what, the tickets view, and the three decisions
            // on its states.
            o.ServeFeatures("machines");
            // Each decision is a paid call once a model answers it, so a customer who sends tickets in a loop is held
            // to a budget: twenty decisions a minute in all, and at most ten of them triage.
            o.DecisionBudget(budget =>
            {
                budget.PerOwner = 20;
                budget.Window = TimeSpan.FromMinutes(1);
                budget.Decision("ticket-route", perOwner: 10);
                budget.RefusalMessage =
                    "You have sent a lot of messages in the last minute. Wait a little, then try again.";
            });
            // How often the host sweeps for decisions that ended without telling it. Development and the feature
            // tests shorten it.
            if (
                builder.Configuration.GetValue<TimeSpan?>("SupportDesk:MachineSweepInterval") is
                { } sweep
            )
            {
                o.InvokeOutcomeSweepInterval = sweep;
                o.InvokeOutcomeSweepIntervalWhileListening = sweep;
            }
        })
        .AddMediator(typeof(KeywordTriage).Assembly)
        // Runs each decision's train on this host's local workers.
        .AddScheduler(scheduler =>
            scheduler.ConfigureLocalWorkers(workers =>
                workers.PollingInterval = TimeSpan.FromMilliseconds(250)
            )
        )
);

// ── Sign-in: one token per person, Development only ─────────────────────────
builder.AddDemoSignIn(DemoTokens.Issuer);
builder.Services.AddAuthentication();
builder.Services.AddAuthorization();
builder.Services.AddScoped<ISnapshotPrincipal, TraxCallerSnapshotPrincipal>();

// ── GraphQL ─────────────────────────────────────────────────────────────────
// Persisted documents only, everywhere: Trax generates and registers one per machine operation and per view, and the
// feature tests send the same ids from the committed client manifest.
builder.Services.AddTraxGraphQL(graphql =>
    graphql
        .ExposeOperationQueries()
        .GateOperations(roles: SupportDeskRoles.Operator)
        .UsePersistedOperations(persisted =>
            persisted.SingleNode().RequirePersisted(require: true).DisableIntrospection()
        )
);
builder.Services.AddHealthChecks().AddTraxHealthCheck();

var app = builder.Build();

app.UseAuthentication();
app.UseAuthorization();
app.UseTraxGraphQL();
app.MapHealthChecks("/trax/health");

// A token for one person: a name and a role, nothing else. Development only, like the key that signs it.
app.MapDemoSignIn(DemoTokens.Issuer);

if (app.Environment.IsDevelopment())
{
    // The operations console, where each decision's answer is recorded on its run. It asks for an operator's token on
    // every load.
    app.UseTraxApiDashboard(dashboard => dashboard.AllowAnonymousShell());
}

await app.RunTraxAsync(args).ConfigureAwait(false);

namespace Trax.Samples.SupportDesk.Api
{
    /// <summary>
    /// Names this assembly for <c>WebApplicationFactory&lt;Program&gt;</c> in the E2E suite. It is
    /// never created: the host is the top-level program above.
    /// </summary>
    public sealed class Program
    {
        private Program() { }
    }
}
