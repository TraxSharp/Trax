using Trax.Api.Tests.Stress.Fakes.Trains;
using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Stress.Trains;

/// <summary>
/// The train every seeded manifest names. A manifest trigger or dead-letter requeue authorizes
/// the caller for the manifest's train and refuses one the host does not register, so the
/// manifests name a train the suite registers. The namespace keeps the name as short as the
/// seed's other train names (<c>Trax.Stress.Trains.IStressTrain</c> and a number): the attention
/// read groups half a million dead letters by it and their reason, and with the probe train's
/// longer name the planner sorted them on disk instead of hashing them, 1,070 ms against 440 ms
/// in the runner VM. Never executed.
/// </summary>
public interface IStressTrain : IServiceTrain<StressProbeInput, Unit>;
