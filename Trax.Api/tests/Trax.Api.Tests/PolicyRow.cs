using System.ComponentModel.DataAnnotations.Schema;
using Trax.Effect.Attributes;

namespace Trax.Api.Tests;

/// <summary>A query model gated by a policy alone.</summary>
[TraxQueryModel]
[TraxAuthorize(Policy = "OpenPolicy")]
[Table("policy_rows")]
public sealed class PolicyRow
{
    [Column("id")]
    public long Id { get; set; }
}
