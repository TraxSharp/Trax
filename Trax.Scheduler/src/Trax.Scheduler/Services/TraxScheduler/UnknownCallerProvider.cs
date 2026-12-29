using Trax.Mediator.Services.TrainAuthorization;

namespace Trax.Scheduler.Services.TraxScheduler;

/// <summary>
/// The services a <see cref="TraxScheduler"/> resolved as its concrete type authorizes with: the
/// host's <see cref="ITrainAuthorizationService"/> and nothing else, so no trusted scope or
/// opt-out of the caller's applies.
/// </summary>
internal sealed class UnknownCallerProvider(ITrainAuthorizationService authorization)
    : IServiceProvider
{
    public object? GetService(Type serviceType) =>
        serviceType == typeof(ITrainAuthorizationService) ? authorization : null;
}
