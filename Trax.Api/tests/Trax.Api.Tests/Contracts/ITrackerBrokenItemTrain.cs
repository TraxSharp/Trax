using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Contracts;

public interface ITrackerBrokenItemTrain : IServiceTrain<TrackerBrokenItemQuery, TrackerBrokenItem>;
