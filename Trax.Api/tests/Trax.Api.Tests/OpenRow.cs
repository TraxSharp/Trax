using System.ComponentModel.DataAnnotations.Schema;
using Trax.Effect.Attributes;

namespace Trax.Api.Tests;

/// <summary>A public query model whose extension field is gated by a policy alone.</summary>
[TraxQueryModel]
[TraxAllowAnonymous]
[Table("open_rows")]
public sealed class OpenRow
{
    [Column("id")]
    public long Id { get; set; }
}
