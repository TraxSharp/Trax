using Trax.Effect.Attributes;

namespace Trax.Scheduler.Services.Sandbox;

/// <summary>
/// Marks a train as one that runs in a sandbox of its own: a fresh, short-lived one per run (a
/// Kata microVM on a cluster, gVisor under podman on one host), started by the sandbox launcher,
/// with no network and no credentials. A sandbox runs only trains
/// that carry it, and a hub can send only these to a launcher.
/// </summary>
/// <remarks>
/// Every limit is declared, none has a default: what the work needs is the train author's to say.
/// The launcher refuses a run whose limits are over its host-wide caps, and kills one that runs
/// over its memory or its timeout. Put it on the train's class, not its interface.
/// <para>
/// The train runs only in a sandbox. Anywhere else, a hub included, it refuses to run by any path
/// (the train bus, a queue, the scheduler, the API, or the train injected and run directly) with a
/// <c>TrainException</c>, and its queue hooks refuse too. Run it through <see cref="ITraxSandbox"/>.
/// </para>
/// </remarks>
/// <param name="profile">
/// The launcher profile to run in, which names the image (pinned by digest in the launcher's own
/// configuration; a request cannot name one).
/// </param>
/// <param name="cpuMillicores">CPU, in thousandths of a core.</param>
/// <param name="memoryMiB">Memory, in MiB.</param>
/// <param name="diskMiB">Output volume and scratch directory size, in MiB each.</param>
/// <param name="timeoutSeconds">Wall-clock time, in seconds.</param>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/attributes/trax-sandbox">SDK reference</seealso>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = false)]
public sealed class TraxSandboxAttribute(
    string profile,
    int cpuMillicores,
    int memoryMiB,
    int diskMiB,
    int timeoutSeconds
) : TraxConfinedAttribute
{
    /// <summary>The service only a sandbox's host registers (<c>AddTraxSandboxRunner</c>).</summary>
    public override Type Host => typeof(SandboxRunnerHost);

    /// <inheritdoc />
    public override string Refusal(Type train) =>
        $"{train.FullName} is marked [TraxSandbox] and runs only inside a sandbox, so this "
        + "process does not run it. Run it through ITraxSandbox, which hands it to the sandbox "
        + "launcher.";

    /// <summary>The launcher profile the train runs in.</summary>
    public string Profile { get; } = profile;

    /// <summary>CPU, in thousandths of a core.</summary>
    public int CpuMillicores { get; } = cpuMillicores;

    /// <summary>Memory, in MiB.</summary>
    public int MemoryMiB { get; } = memoryMiB;

    /// <summary>Output volume and scratch directory size, in MiB each.</summary>
    public int DiskMiB { get; } = diskMiB;

    /// <summary>Wall-clock time, in seconds.</summary>
    public int TimeoutSeconds { get; } = timeoutSeconds;

    /// <summary>The limits as the launcher reads them.</summary>
    public SandboxLimits Limits => new(CpuMillicores, MemoryMiB, DiskMiB, TimeoutSeconds);
}
