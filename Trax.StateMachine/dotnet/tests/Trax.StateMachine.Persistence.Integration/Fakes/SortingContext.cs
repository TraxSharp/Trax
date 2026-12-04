namespace Trax.StateMachine.Persistence.Integration.Fakes;

/// <summary>A parcel: the label its decision judges.</summary>
public sealed record SortingContext
{
    public string Label { get; init; } = "";
}
