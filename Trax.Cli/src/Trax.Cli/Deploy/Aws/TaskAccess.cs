using System.Text.Json.Nodes;

namespace Trax.Cli.Deploy.Aws;

/// <summary>What an ECS task is given by reference, and the execution role allowed to read it.</summary>
internal sealed record TaskAccess(List<(string Name, JsonNode From)> Secrets, string ExecutionRole);
