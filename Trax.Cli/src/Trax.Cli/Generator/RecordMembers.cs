namespace Trax.Cli.Generator;

/// <summary>
/// The members every C# record declares or inherits whatever its properties are. A property of one of these names
/// would clash with it (CS0102) or hide it (CS0108), so the generators either rename it or refuse it.
/// </summary>
internal static class RecordMembers
{
    public static readonly IReadOnlySet<string> Names = new HashSet<string>(
        [
            "Clone",
            "Deconstruct",
            "EqualityContract",
            "Equals",
            "Finalize",
            "GetHashCode",
            "GetType",
            "MemberwiseClone",
            "PrintMembers",
            "ReferenceEquals",
            "ToString",
        ],
        StringComparer.Ordinal
    );
}
