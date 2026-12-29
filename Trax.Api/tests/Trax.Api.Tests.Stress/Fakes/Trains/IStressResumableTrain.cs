using Trax.Core.Functional;
using Trax.Effect.Services.ServiceTrain;

namespace Trax.Api.Tests.Stress.Fakes.Trains;

public interface IStressResumableTrain : IServiceTrain<StressProbeInput, Unit>;
