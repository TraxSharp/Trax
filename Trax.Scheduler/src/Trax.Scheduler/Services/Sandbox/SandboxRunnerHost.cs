namespace Trax.Scheduler.Services.Sandbox;

/// <summary>
/// Registered by <c>AddTraxSandboxRunner</c> and nowhere else: the service whose presence lets a
/// <see cref="TraxSandboxAttribute"/> train run in this process. Internal, so a hub does not register it
/// by accident.
/// </summary>
internal sealed class SandboxRunnerHost;
