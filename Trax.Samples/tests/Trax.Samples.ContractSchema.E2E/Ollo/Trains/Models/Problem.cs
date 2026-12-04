namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

/// <summary>Why a request didn't go through, for the person to read.</summary>
public record Problem
{
    /// <summary>NOT_LISTED, NO_SESSION, NOT_ALLOWED, LEFT, CLOSED, STALE, BAD_TARGET, TOO_LONG, UNKNOWN_REPOSITORY, LIMITED.</summary>
    public required string Code { get; init; }

    /// <summary>Shown, cut at 300 characters.</summary>
    public required string Message { get; init; }
}
