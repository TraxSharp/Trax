using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Hub.Trains;

public interface ICallerTrain : IServiceTrain<CallerInput, CallerOutput>;
