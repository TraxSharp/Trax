using Trax.Core.Junction;

namespace Trax.Samples.ContractSchema.Widgets.Tracker.Sessions.Junctions;

/// <summary>Reads the session as the caller sees it.</summary>
public sealed class ReadSessionJunction(Participations participations)
    : Junction<SessionQuery, SessionAnswer?>
{
    public override Task<SessionAnswer?> Run(SessionQuery input) =>
        participations.ReadAsync(input.Id, CancellationToken);
}
