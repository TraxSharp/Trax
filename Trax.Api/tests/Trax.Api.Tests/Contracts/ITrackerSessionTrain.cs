using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

public interface ITrackerSessionTrain : IServiceTrain<TrackerSessionRead, TrackerSession>;
