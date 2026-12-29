using System.Text.Json;

namespace Trax.Cli.Deploy;

/// <summary>
/// What <c>trax deploy status --json</c> prints. On aws: each stack that exists with its CloudFormation status, the
/// address the runtime serves on, and each service's copies. On kubernetes: the namespace and context, and each
/// Deployment or StatefulSet. <c>deployed</c> is false when the runtime stack or the namespace does not exist. Every
/// key is always written, null where the target has no such value, so a reader can rely on the shape.
/// </summary>
internal sealed class DeployStatusReport(string environment, string target)
{
    public string Environment { get; } = environment;

    public string Target { get; } = target;

    public bool Deployed { get; set; }

    public string? Url { get; set; }

    public string? Namespace { get; set; }

    public string? Context { get; set; }

    public List<StackStatus> Stacks { get; } = [];

    public List<ServiceStatus> Services { get; } = [];

    /// <summary>A CloudFormation stack and its status (<c>UPDATE_COMPLETE</c>).</summary>
    public sealed record StackStatus(string Name, string Status);

    /// <summary>
    /// One service: how many copies are wanted, ready and (on aws) starting, the ECS rollout state and task
    /// definition on aws, the workload's kind and image on kubernetes.
    /// </summary>
    public sealed record ServiceStatus(
        string Name,
        int Desired,
        int Ready,
        int? Pending,
        string? Rollout,
        string? TaskDefinition,
        string? Kind,
        string? Image
    );

    public string ToJson() => JsonSerializer.Serialize(this, DeployReportJson.Options);
}
