using Trax.Core.Extensions;
using Trax.Effect.Data.Services.DataContext;
using Trax.Effect.Models.WorkQueue;
using Trax.Effect.Models.WorkQueue.DTOs;

namespace Trax.StateMachine.Persistence.Integration.Fakes;

/// <summary>
/// Stands in for the mediator's launcher, which this folder cannot reference: it writes the run's work queue entry
/// into the caller's data context under the external id it is handed, as the mediator does, and records each launch.
/// </summary>
internal sealed class RecordingLauncher : IInvokedTrainLauncher
{
    public List<InvokedTrainLaunch> Launches { get; } = [];

    public IReadOnlyList<string> Refusals(
        InvokedTrainDeclaration declaration,
        IServiceProvider services
    ) => [];

    public async Task Launch(
        InvokedTrainLaunch launch,
        IDataContext context,
        CancellationToken cancellationToken = default
    )
    {
        var entry = WorkQueue.Create(
            new CreateWorkQueue
            {
                TrainName = launch.TrainType.FullName.NotNull(),
                Input = "{}",
                InputTypeName = launch.Input.GetType().FullName,
                InvokedBy = launch.InvokedBy,
                StarterHash = launch.StarterHash,
            }
        );
        entry.ExternalId = launch.ExternalId;
        await context.Track(entry).ConfigureAwait(false);
        await context.SaveChanges(cancellationToken).ConfigureAwait(false);
        // Sends a test makes at once launch at once.
        lock (Launches)
            Launches.Add(launch);
    }
}
