// ─────────────────────────────────────────────────────────────────────────────
// Trax contract schema sample — the Widgets host
//
// Tracker, another app, owns contracts/tracker.graphql. Widgets serves it as
// written at /tracker/graphql, each root field answered by one of its trains
// and held to every protection the trax schema has. Tracker's client calls it
// like any server of its protocol.
//
//   query    server (anyone), item, session
//   mutation fileWork, joinSession (each idempotent on input.idempotencyKey)
//   push     sessionChanged, for a caller who joined the session
//
// The demo keys (X-Api-Key: kim-key-do-not-use-in-production, or Sam's) exist
// only in Development, which `dotnet run` starts.
// ─────────────────────────────────────────────────────────────────────────────

using Trax.Api.Auth.ApiKey;
using Trax.Api.Extensions;
using Trax.Api.GraphQL.Extensions;
using Trax.Effect.Data.InMemory.Extensions;
using Trax.Effect.Extensions;
using Trax.Effect.Provider.Json.Extensions;
using Trax.Mediator.Extensions;
using Trax.Samples.ContractSchema.Widgets;
using Trax.Samples.ContractSchema.Widgets.Auth;
using Trax.Samples.ContractSchema.Widgets.Tracker;
using Trax.Samples.ContractSchema.Widgets.Tracker.Items;
using Trax.Samples.ContractSchema.Widgets.Tracker.Server;
using Trax.Samples.ContractSchema.Widgets.Tracker.Sessions;
using Trax.StateMachine.Persistence;

var builder = WebApplication.CreateBuilder(args);

// The demo keys are published in this repository, so they are registered only in Development.
// Anywhere else no credential exists until you register a real scheme, so only Query.server answers.
if (builder.Environment.IsDevelopment())
    builder.Services.AddTraxApiKeyAuth(keys =>
        keys.Add(DemoKeys.KimKey, id: "kim").Add(DemoKeys.SamKey, id: "sam")
    );
builder.Services.AddAuthentication();
builder.Services.AddAuthorization();

// Runs, drafts and the participation machine are kept in memory: the sample needs no database.
builder.Services.AddTrax(trax =>
    trax.AddEffects(effects => effects.UseInMemory().AddJson())
        .AddStateMachines(typeof(ParticipationMachine).Assembly)
        .AddMediator(typeof(ParticipationMachine).Assembly)
);
builder.Services.AddTraxApi();
builder.Services.AddScoped<ISnapshotPrincipal, CallerSnapshotPrincipal>();
builder.Services.AddSingleton<WidgetCatalog>();
builder.Services.AddSingleton<SessionBoard>();
builder.Services.AddScoped<Participations>();

// The contract: every root field of Tracker's file mapped to the train that answers it. The host
// does not start if one has no train, or a train's input or answer does not fit its field.
//
// Widgets serves nothing of its own on /trax/graphql (no [TraxQuery] train, no served machine), so
// no trax schema is built and only /tracker/graphql is mapped.
builder.Services.AddTraxGraphQL(graphql =>
    graphql.AddContractSchema(
        "tracker",
        contract =>
            contract
                .FromFile("contracts/tracker.graphql")
                .At(WidgetsHost.TrackerPath)
                .Field("Query.server", f => f.Train<IServerTrain>())
                .Field("Query.item", f => f.Train<IItemTrain>())
                .Field("Query.session", f => f.Train<ISessionTrain>())
                .Field(
                    "Mutation.fileWork",
                    f => f.Train<IFileWorkTrain>().Idempotent("input.idempotencyKey")
                )
                .Field(
                    "Mutation.joinSession",
                    f => f.Train<IJoinSessionTrain>().Idempotent("input.idempotencyKey")
                )
                .Field(
                    "Subscription.sessionChanged",
                    f => f.Topic<ISessionTopicTrain>().AnswerWith<ISessionTrain>()
                )
    )
);

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.UseTraxGraphQL(); // /tracker/graphql only: Widgets has nothing for /trax/graphql
await app.RunAsync().ConfigureAwait(false);
