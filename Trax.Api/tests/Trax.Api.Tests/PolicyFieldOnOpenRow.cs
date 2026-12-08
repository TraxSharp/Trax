using HotChocolate;
using HotChocolate.Types;
using Trax.Effect.Attributes;

namespace Trax.Api.Tests;

/// <summary>A field on <see cref="OpenRow"/> gated by a policy alone.</summary>
[ExtendObjectType(typeof(OpenRow))]
public sealed class PolicyFieldOnOpenRow
{
    [TraxAuthorize(Policy = "OpenPolicy")]
    public string PolicyField([Parent] OpenRow row) =>
        row.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
