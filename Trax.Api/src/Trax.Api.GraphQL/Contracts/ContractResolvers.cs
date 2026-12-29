using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using HotChocolate;
using HotChocolate.Execution.Configuration;
using HotChocolate.Language;
using HotChocolate.Resolvers;
using Microsoft.Extensions.DependencyInjection;
using Trax.Api.Exceptions;
using Trax.Core.Extensions;
using Trax.Mediator.Services.Principal;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Mediator.Services.TrainExecution;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// Serves a checked contract schema: its file as the document, each root query and mutation field
/// answered by running its train through <see cref="ITrainExecutionService"/> (so the train's
/// authorization applies and the run is recorded with its caller), and every other field read by
/// name from the answer.
/// </summary>
internal static class ContractResolvers
{
    /// <summary>The code an unauthenticated caller's refusal carries on a contract schema.</summary>
    public const string UnauthenticatedCode = "UNAUTHENTICATED";

    private const string PrincipalKey = "ClaimsPrincipal";

    /// <summary>Adds <paramref name="plan"/>'s document and resolvers to <paramref name="schema"/>.</summary>
    public static void Describe(IRequestExecutorBuilder schema, ContractSchemaPlan plan)
    {
        var document = plan.Document;
        schema.AddDocumentFromString(document.Sdl);

        foreach (var field in plan.Fields.Where(f => !f.IsSubscription))
        {
            var answering = field;
            schema.AddResolver(
                field.TypeName,
                field.Field.Name.Value,
                async ctx => await AnswerAsync(ctx, plan, answering).ConfigureAwait(false)
            );
        }

        // Subscription fields are answered by ContractSubscriptions; the resolver here only lets
        // the schema build, and is replaced before the field is completed.
        foreach (var field in plan.Fields.Where(f => f.IsSubscription))
            schema.AddResolver(field.TypeName, field.Field.Name.Value, _ => null);
        if (plan.Fields.Any(f => f.IsSubscription))
            schema.TryAddTypeInterceptor(new ContractSubscriptions(plan));

        foreach (var type in document.Objects.Where(o => !document.IsRoot(o.Name.Value)))
        foreach (var field in type.Fields)
        {
            var name = field.Name.Value;
            var fieldType = field.Type;
            schema.AddResolver(
                type.Name.Value,
                name,
                ctx =>
                    ContractJson.Read(
                        ContractJson.Member(ctx.Parent<JsonElement>(), name),
                        fieldType,
                        document
                    )
            );
        }
    }

    private static async Task<object?> AnswerAsync(
        IResolverContext ctx,
        ContractSchemaPlan plan,
        ContractFieldPlan field
    )
    {
        var input = InputJson(ctx, field.Field, field.Unwrap);
        // An answer is kept per caller. A caller with no principal id has none to keep it under,
        // so each of their calls runs.
        var answer =
            field.IdempotencyPath is { } path
            && ctx.Service<ICurrentPrincipalProvider>().GetCurrentPrincipalId() is { } caller
                ? await AnswerOnceAsync(ctx, plan, field, path, input, caller).ConfigureAwait(false)
                : await RunAsync(ctx, field.Train, input, ctx.RequestAborted).ConfigureAwait(false);
        return ContractJson.Read(answer, field.Field.Type, plan.Document);
    }

    /// <summary>
    /// Answers an idempotent call from the store. The stored run outlives the request that
    /// started it, so a retry is answered by it even when the first caller went away: everything
    /// it needs is read from the request here, and it runs in a scope and flow of its own.
    /// </summary>
    private static async Task<JsonElement> AnswerOnceAsync(
        IResolverContext ctx,
        ContractSchemaPlan plan,
        ContractFieldPlan field,
        IReadOnlyList<string> path,
        string input,
        string caller
    )
    {
        var user = ctx.GetGlobalStateOrDefault<ClaimsPrincipal>(PrincipalKey);
        var authenticated = user?.Identity?.IsAuthenticated == true;
        var scopes = ctx.Service<IServiceScopeFactory>();
        var train = field.Train;
        var key = IdempotencyKey(caller, plan, field, path, input);
        try
        {
            return await ctx.Service<IContractIdempotencyStore>()
                .AnswerOnceAsync(
                    key,
                    ct => DetachedTrainRun.RunAsync(scopes, user, train, input, ct),
                    ctx.RequestAborted
                )
                .ConfigureAwait(false);
        }
        catch (TrainAuthorizationException ex) when (!authenticated)
        {
            throw new GraphQLException(Unauthenticated(), ex);
        }
        catch (ContractIdempotencyLimitException ex)
        {
            throw new GraphQLException(
                ErrorBuilder
                    .New()
                    .SetMessage(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"No new idempotency key is taken while {ex.Limit} answers are kept. Send a key already used, or retry once an answer expires."
                        )
                    )
                    .SetCode(IdempotencyLimitCode)
                    .SetExtension("limit", ex.Limit)
                    .Build(),
                ex
            );
        }
    }

    /// <summary>The code of a call refused because the idempotency store has no room for its key.</summary>
    public const string IdempotencyLimitCode = "TRAX_IDEMPOTENCY_LIMIT";

    /// <summary>
    /// Runs <paramref name="train"/> with the field's arguments as its input, for the caller, and
    /// returns its output as the tree the schema's fields read.
    /// </summary>
    public static async Task<JsonElement> RunAsync(
        IResolverContext ctx,
        TrainRegistration train,
        string argumentsJson,
        CancellationToken ct
    )
    {
        var input = ReadInput(train, argumentsJson);
        try
        {
            var result = await ctx.Service<ITrainExecutionService>()
                .RunAsync(
                    train.ServiceType.FullName.NotNull(),
                    TrainInputReader.Write(input, train.InputType),
                    new RunTrainOptions { RecordCaller = true },
                    ct
                )
                .ConfigureAwait(false);
            return ContractJson.ToTree(result.Output, train.OutputType);
        }
        catch (TrainAuthorizationException ex) when (!Authenticated(ctx))
        {
            throw new GraphQLException(Unauthenticated(), ex);
        }
    }

    /// <summary>
    /// <paramref name="argumentsJson"/> read as <paramref name="train"/>'s input, or a
    /// <c>TRAX_INVALID_INPUT</c> error when it does not fit.
    /// </summary>
    public static object ReadInput(TrainRegistration train, string argumentsJson)
    {
        try
        {
            return JsonSerializer.Deserialize(argumentsJson, train.InputType, ContractJson.Input)
                ?? throw new JsonException("The arguments read as null.");
        }
        catch (JsonException ex)
        {
            throw new GraphQLException(
                ErrorBuilder
                    .New()
                    .SetMessage("The arguments do not fit the field.")
                    .SetCode("TRAX_INVALID_INPUT")
                    .Build(),
                ex
            );
        }
    }

    /// <summary>The refusal an unauthenticated caller is given, so a client knows to sign in again.</summary>
    public static IError Unauthenticated() =>
        ErrorBuilder.New().SetMessage("Not signed in.").SetCode(UnauthenticatedCode).Build();

    /// <summary>The field's arguments as JSON, the one <c>input</c> object alone when it unwraps.</summary>
    public static string InputJson(IResolverContext ctx, FieldDefinitionNode field, string? unwrap)
    {
        var arguments = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var argument in field.Arguments)
            arguments[argument.Name.Value] = ctx.ArgumentValue<object?>(argument.Name.Value);
        return ContractJson.ArgumentsJson(arguments, unwrap);
    }

    private static bool Authenticated(IResolverContext ctx) =>
        ctx.GetGlobalStateOrDefault<ClaimsPrincipal>(PrincipalKey)?.Identity?.IsAuthenticated
        == true;

    /// <summary>
    /// The store key of an idempotent call: the caller, the schema, the field and the key the
    /// caller sent, so one caller's key never answers another's.
    /// </summary>
    private static string IdempotencyKey(
        string caller,
        ContractSchemaPlan plan,
        ContractFieldPlan field,
        IReadOnlyList<string> path,
        string inputJson
    )
    {
        using var arguments = JsonDocument.Parse(inputJson);
        var value = arguments.RootElement;
        // The input JSON is already the unwrapped object when the field unwraps its input, so a
        // path through "input" starts one level down.
        var start =
            field.Unwrap is not null
            && path.Count > 1
            && string.Equals(path[0], field.Unwrap, StringComparison.Ordinal)
                ? 1
                : 0;
        for (var i = start; i < path.Count; i++)
            value = ContractJson.Member(value, path[i]);
        var key = value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
        return string.Join('\u001f', caller, plan.Name, field.Coordinate, key);
    }
}
