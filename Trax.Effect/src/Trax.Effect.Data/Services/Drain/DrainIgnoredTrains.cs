namespace Trax.Effect.Data.Services.Drain;

/// <summary>
/// Trains whose runs a drain does not wait on, by canonical name: the scheduler's own (the manifest manager, the job
/// runner, the dispatcher, the cleanups). They keep the scheduler's bookkeeping going while it is drained and end in
/// moments, and a drain that waited on them could never be sure it had seen the last.
/// </summary>
/// <remarks>
/// Named here rather than registered by <c>AddScheduler</c>: a deploy's drain runs on the image of the service that
/// serves the API, which in an api and scheduler split never calls it, and must still leave them out as the console's
/// busy list does. <c>AdminTrainsTests</c> in Trax.Scheduler holds this list to the scheduler's <c>AdminTrains</c>.
/// </remarks>
internal static class DrainIgnoredTrains
{
    /// <summary>The canonical names, interfaces and classes both.</summary>
    public static readonly IReadOnlyList<string> Names =
    [
        "Trax.Scheduler.Trains.ManifestManager.IManifestManagerTrain",
        "Trax.Scheduler.Trains.ManifestManager.ManifestManagerTrain",
        "Trax.Scheduler.Trains.ManifestManager.InMemoryManifestManagerTrain",
        "Trax.Scheduler.Trains.JobRunner.IJobRunnerTrain",
        "Trax.Scheduler.Trains.JobRunner.JobRunnerTrain",
        "Trax.Scheduler.Trains.MetadataCleanup.IMetadataCleanupTrain",
        "Trax.Scheduler.Trains.MetadataCleanup.MetadataCleanupTrain",
        "Trax.Scheduler.Trains.JobDispatcher.IJobDispatcherTrain",
        "Trax.Scheduler.Trains.JobDispatcher.JobDispatcherTrain",
        "Trax.Scheduler.Trains.DeadLetterCleanup.IDeadLetterCleanupTrain",
        "Trax.Scheduler.Trains.DeadLetterCleanup.DeadLetterCleanupTrain",
    ];
}
