using Trax.Effect.Models.Manifest;

namespace Trax.Scheduler.Tests.Integration.Fakes.Trains;

/// <summary>Input for the sandboxed scheduler test train.</summary>
public record SandboxedSchedulerTestInput : IManifestProperties
{
    public string Note { get; set; } = "";
}
