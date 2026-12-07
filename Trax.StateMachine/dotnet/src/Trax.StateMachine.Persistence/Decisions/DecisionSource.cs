namespace Trax.StateMachine.Persistence.Decisions;

/// <summary>Where a decision a host serves was declared, so a refusal of it can say where to fix it.</summary>
internal enum DecisionSource
{
    /// <summary>In the host file of the machines served from features.</summary>
    HostFile,

    /// <summary>By a C# machine's <c>Decides</c>, in one of its states.</summary>
    Code,
}
