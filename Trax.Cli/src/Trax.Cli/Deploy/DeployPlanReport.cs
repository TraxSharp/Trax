using System.Text.Json;

namespace Trax.Cli.Deploy;

/// <summary>
/// What <c>trax deploy plan --json</c> prints: the environment, its target (<c>aws</c>, <c>kubernetes</c> or
/// <c>podman</c>), every file the plan wrote, and the objects those files create (a CloudFormation stack, or a
/// Kubernetes object by kind and name). Every key is always written, so a reader can rely on the shape.
/// </summary>
internal sealed class DeployPlanReport(string environment)
{
    public string Environment { get; } = environment;

    public string Target { get; set; } = "";

    public List<string> Files { get; } = [];

    public List<PlannedObject> Objects { get; } = [];

    /// <summary>One object a plan's files create.</summary>
    public sealed record PlannedObject(string Kind, string Name);

    public string ToJson() => JsonSerializer.Serialize(this, DeployReportJson.Options);
}
