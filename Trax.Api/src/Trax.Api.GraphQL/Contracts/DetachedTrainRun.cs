using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Trax.Core.Extensions;
using Trax.Mediator.Services.TrainDiscovery;
using Trax.Mediator.Services.TrainExecution;

namespace Trax.Api.GraphQL.Contracts;

/// <summary>
/// Runs a contract field's train for a caller outside the request that asked for it: a
/// subscription's event and re-check, which arrive long after the subscribe request ended, and an
/// idempotent mutation's run, which outlives the first caller's wait.
/// </summary>
/// <remarks>
/// The run gets a service scope of its own and an execution context of its own, with no
/// <see cref="ExecutionContext"/> flowed from the caller. <see cref="IHttpContextAccessor"/> keeps
/// the current context in a holder that every flow copied from the request shares, and setting it
/// clears that holder; so the caller's context is set only inside the fresh flow, where no other
/// operation of the caller's socket or request can see it change.
/// </remarks>
internal static class DetachedTrainRun
{
    /// <summary>
    /// Runs <paramref name="train"/> with <paramref name="inputJson"/> as its input, as
    /// <paramref name="user"/>, in its own scope and execution context, and returns its output as
    /// the tree a contract schema's fields read.
    /// </summary>
    public static Task<JsonElement> RunAsync(
        IServiceScopeFactory scopes,
        ClaimsPrincipal? user,
        TrainRegistration train,
        string inputJson,
        CancellationToken ct
    )
    {
        // Read here, so input that does not fit the field fails before anything runs.
        var input = ContractResolvers.ReadInput(train, inputJson);
        Task<JsonElement> run;
        using (ExecutionContext.SuppressFlow())
            run = Task.Run(() => RunInScopeAsync(scopes, user, train, input, ct), ct);
        return run;
    }

    private static async Task<JsonElement> RunInScopeAsync(
        IServiceScopeFactory scopes,
        ClaimsPrincipal? user,
        TrainRegistration train,
        object input,
        CancellationToken ct
    )
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            // This flow is the run's own, so the accessor's holder set here is no one else's.
            var accessor = scope.ServiceProvider.GetService<IHttpContextAccessor>();
            if (accessor is not null)
                accessor.HttpContext = new DefaultHttpContext
                {
                    User = user ?? new ClaimsPrincipal(new ClaimsIdentity()),
                    RequestServices = scope.ServiceProvider,
                };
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
    }
}
