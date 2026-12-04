namespace Trax.Samples.ContractSchema.Widgets.Tracker.Server;

/// <summary>Tracker's <c>Server</c> type: who answers, at which protocol version, with which features.</summary>
public sealed record ServerAnswer(string Name, int Version, IReadOnlyList<string> Features);
