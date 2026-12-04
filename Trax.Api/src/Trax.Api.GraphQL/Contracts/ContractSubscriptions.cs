using System.Security.Claims;
using System.Text.Json;
using HotChocolate;
using HotChocolate.Configuration;
using HotChocolate.Execution;
using HotChocolate.Resolvers;
using HotChocolate.Subscriptions;
using HotChocolate.Types.Descriptors.Configurations;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.GraphQL.Configuration;
using Trax.Api.GraphQL.Subscriptions;
using Trax.Core.Extensions;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Mediator.Services.TrainExecution;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// Serves a contract schema's subscription fields. Subscribing runs the field's topic train as
/// the caller, so its rules decide who may subscribe, and its answer names the
/// <see cref="ITopicEventSender"/> topic to follow. Each <see cref="ContractTopicEvent"/> sent to
/// it runs the answering train for that subscriber. At every connection re-check the topic train
/// runs again for the subscriber; when it refuses or names another topic, the stream ends with
/// <c>TRAX_AUTHORIZATION</c>, as the trax schema's subscriptions do.
/// </summary>
internal sealed class ContractSubscriptions(ContractSchemaPlan plan) : TypeInterceptor
{
    private const string PrincipalKey = "ClaimsPrincipal";

    public override void OnBeforeCompleteType(
        ITypeCompletionContext completionContext,
        TypeSystemConfiguration configuration
    )
    {
        if (
            configuration is not ObjectTypeConfiguration type
            || !string.Equals(type.Name, plan.Document.SubscriptionType, StringComparison.Ordinal)
        )
            return;

        foreach (var field in type.Fields)
        {
            var mapped = plan.Fields.FirstOrDefault(f =>
                f.IsSubscription
                && string.Equals(f.Field.Name.Value, field.Name, StringComparison.Ordinal)
            );
            if (mapped is null)
                continue;
            field.SubscribeResolver = ctx => SubscribeAsync(ctx, mapped);
            field.Resolver = ctx => AnswerAsync(ctx, mapped);
        }
    }

    private async ValueTask<ISourceStream> SubscribeAsync(
        IResolverContext ctx,
        ContractFieldPlan field
    )
    {
        var input = ContractResolvers.InputJson(ctx, field.Field, field.Unwrap);
        var topic = TopicOf(
            await ContractResolvers
                .RunAsync(ctx, field.Train, input, ctx.RequestAborted)
                .ConfigureAwait(false)
        );
        var user = ctx.GetGlobalStateOrDefault<ClaimsPrincipal>(PrincipalKey);
        ctx.SetScopedState(PrincipalKey, user);
        ctx.SetScopedState(InputKey, input);

        var services = ctx.Services;
        var source = await TopicSubscribe
            .OneAtATimeAsync<ContractTopicEvent>(
                services.GetRequiredService<ITopicEventReceiver>(),
                topic,
                ctx.RequestAborted
            )
            .ConfigureAwait(false);
        var recheck = SubscriptionRecheck.Of(
            Protections(services),
            services.GetService<TimeProvider>() ?? TimeProvider.System,
            services.GetRequiredService<IServiceScopeFactory>(),
            user,
            async ct =>
                await StillTopicAsync(services, user, field.Train, input, topic, ct)
                    .ConfigureAwait(false)
        );
        return new ContractSourceStream(
            source,
            recheck.Until(source.ReadEventsAsync(), ct: ctx.RequestAborted)
        );
    }

    private const string InputKey = "Trax.Contract.Input";

    private async ValueTask<object?> AnswerAsync(IResolverContext ctx, ContractFieldPlan field)
    {
        var answering = field.AnswerWith.NotNull();
        var user =
            ctx.GetScopedStateOrDefault<ClaimsPrincipal>(PrincipalKey)
            ?? ctx.GetGlobalStateOrDefault<ClaimsPrincipal>(PrincipalKey);
        var input =
            ctx.GetScopedStateOrDefault<string>(InputKey)
            ?? ContractResolvers.InputJson(ctx, field.Field, field.Unwrap);
        var answer = await RunAsAsync(ctx.Services, user, answering, input, ctx.RequestAborted)
            .ConfigureAwait(false);
        return ContractJson.Read(answer, field.Field.Type, plan.Document);
    }

    private Hardening.ISchemaProtections? Protections(IServiceProvider services) =>
        services
            .GetService<GraphQLConfiguration>()
            ?.BuiltSchemaProtections.GetValueOrDefault(plan.Name);

    /// <summary>Whether the topic train still lets <paramref name="user"/> follow <paramref name="topic"/>.</summary>
    private static async Task<bool> StillTopicAsync(
        IServiceProvider services,
        ClaimsPrincipal? user,
        TrainRegistration train,
        string input,
        string topic,
        CancellationToken ct
    )
    {
        try
        {
            var answer = await RunAsAsync(services, user, train, input, ct).ConfigureAwait(false);
            return string.Equals(TopicOf(answer), topic, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>
    /// Runs <paramref name="train"/> for <paramref name="user"/> in a scope of its own, outside the
    /// request: an event arrives, and the re-check runs, long after the subscribe request ended.
    /// </summary>
    private static async Task<JsonElement> RunAsAsync(
        IServiceProvider services,
        ClaimsPrincipal? user,
        TrainRegistration train,
        string inputJson,
        CancellationToken ct
    )
    {
        var scope = services.GetRequiredService<IServiceScopeFactory>().CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var accessor = scope.ServiceProvider.GetService<IHttpContextAccessor>();
            var previous = accessor?.HttpContext;
            if (accessor is not null)
                accessor.HttpContext = new DefaultHttpContext
                {
                    User = user ?? new ClaimsPrincipal(new ClaimsIdentity()),
                    RequestServices = scope.ServiceProvider,
                };
            try
            {
                var input =
                    JsonSerializer.Deserialize(inputJson, train.InputType, ContractJson.Input)
                    ?? throw new JsonException("The arguments read as null.");
                var result = await scope
                    .ServiceProvider.GetRequiredService<ITrainExecutionService>()
                    .RunAsync(
                        train.ServiceType.FullName.NotNull(),
                        TrainInputReader.Write(input, train.InputType),
                        new RunTrainOptions { RecordCaller = true },
                        ct
                    )
                    .ConfigureAwait(false);
                return ContractJson.ToTree(result.Output, train.OutputType);
            }
            finally
            {
                if (accessor is not null)
                    accessor.HttpContext = previous;
            }
        }
    }

    private static string TopicOf(JsonElement answer) =>
        answer.ValueKind == JsonValueKind.String && answer.GetString() is { Length: > 0 } topic
            ? topic
            : throw new GraphQLException(
                ErrorBuilder
                    .New()
                    .SetMessage("The subscription has no topic.")
                    .SetCode("TRAX_TRAIN_ERROR")
                    .Build()
            );
}
