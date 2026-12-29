using System.Text.Json;
using System.Text.Json.Serialization;

namespace Trax.Cli.Deploy;

/// <summary>The options both deploy reports are written with: camelCase, indented, nulls written.</summary>
internal static class DeployReportJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };
}
