namespace Trax.Samples.SupportDesk.Api.Auth;

/// <summary>
/// The role the lexicon's one actor carries, a customer owning their tickets, and the operator's, who reads the
/// operations console.
/// </summary>
public static class SupportDeskRoles
{
    public const string Customer = "customer";
    public const string Operator = "operator";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.Ordinal)
    {
        Customer,
        Operator,
    };
}
