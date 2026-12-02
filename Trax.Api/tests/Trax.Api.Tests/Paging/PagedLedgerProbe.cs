using HotChocolate;
using HotChocolate.Types;

namespace Trax.Api.Tests.Paging;

/// <summary>
/// Resolvers that read their parent ledger, to show what projection leaves on an entity reached
/// through an offset page's <c>items</c>.
/// </summary>
[ExtendObjectType(typeof(PagedLedger))]
public sealed class PagedLedgerProbe
{
    /// <summary>The key, which Trax requires for every non-column field.</summary>
    public int GetEchoId([Parent] PagedLedger ledger) => ledger.Id;

    /// <summary>A column nobody selected or required: must stay unset.</summary>
    public string GetEchoName([Parent] PagedLedger ledger) =>
        string.IsNullOrEmpty(ledger.Name) ? "<unset>" : ledger.Name;

    /// <summary>The same column, required: must arrive.</summary>
    public string GetEchoNameRequired(
        [Parent(requires: nameof(PagedLedger.Name))] PagedLedger ledger
    ) => string.IsNullOrEmpty(ledger.Name) ? "<unset>" : ledger.Name;
}
