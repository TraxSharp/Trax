namespace Trax.Docs.Tests.Infrastructure;

/// <summary>
/// A public API baseline (or several), read into declarations and looked up by type and member
/// name: what a signature fence's declarations are compared against.
/// </summary>
internal sealed partial class PublicApi
{
    /// <summary>
    /// Values of framework enums the baselines name as a parameter default. The baseline writes
    /// an enum default as its number; a page writes the member, which for a Trax enum is read
    /// from the baselines and for these from this table. A page naming a framework enum member
    /// not here fails until it is added.
    /// </summary>
    private static readonly Dictionary<string, string> FrameworkEnums = new(StringComparer.Ordinal)
    {
        ["HealthStatus.Unhealthy"] = "0",
        ["HealthStatus.Degraded"] = "1",
        ["HealthStatus.Healthy"] = "2",
        ["ServiceLifetime.Singleton"] = "0",
        ["ServiceLifetime.Scoped"] = "1",
        ["ServiceLifetime.Transient"] = "2",
    };

    [GeneratedRegex(
        @"= (?:[A-Za-z_]\w*\.)*(?<member>[A-Za-z_]\w*\.[A-Za-z_]\w*)(?=,|\)|$)",
        RegexOptions.None,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex EnumDefault { get; }

    private readonly Dictionary<string, string> _enumValues;

    private readonly Dictionary<string, List<Signatures.Declaration>> _types;
    private readonly Dictionary<string, List<Signatures.Declaration>> _membersByName;
    private readonly Dictionary<(string Owner, string Name), List<Signatures.Declaration>> _members;

    private PublicApi(IEnumerable<Signatures.Declaration> declarations)
    {
        var all = declarations.ToList();
        _enumValues = all.Where(IsEnumValue)
            .GroupBy(d => $"{d.Owner}.{d.Name}", StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => g.First().Normal[Signatures.EnumValuePrefix.Length..],
                StringComparer.Ordinal
            );
        _types = all.Where(d => d.IsType)
            .GroupBy(d => d.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var members = all.Where(d => !d.IsType).ToList();
        _membersByName = members
            .Where(d => !IsEnumValue(d))
            .GroupBy(d => d.Name, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        _members = members
            .Where(d => d.Owner is not null)
            .GroupBy(d => (d.Owner ?? "", d.Name))
            .ToDictionary(g => g.Key, g => g.ToList());
    }

    private static bool IsEnumValue(Signatures.Declaration d) =>
        !d.IsType && d.Normal.StartsWith(Signatures.EnumValuePrefix, StringComparison.Ordinal);

    /// <summary>
    /// The normal form with each enum member a default names (<c>= Shade.Dark</c>) replaced by
    /// its value, as the baseline writes it. A member this API or the framework table does not
    /// know is left as written.
    /// </summary>
    public string ResolveEnumDefaults(string normal) =>
        EnumDefault.Replace(
            normal,
            m =>
                _enumValues.TryGetValue(m.Groups["member"].Value, out var value)
                || FrameworkEnums.TryGetValue(m.Groups["member"].Value, out value)
                    ? "= " + value
                    : m.Value
        );

    /// <summary>The API the code declares.</summary>
    public static PublicApi Of(string code) => new(Signatures.Read(code));

    /// <summary>The API of every file, read once each.</summary>
    public static async Task<PublicApi> OfFilesAsync(IEnumerable<string> files)
    {
        var declarations = new List<Signatures.Declaration>();
        foreach (var file in files)
            declarations.AddRange(
                Signatures.Read(await File.ReadAllTextAsync(file).ConfigureAwait(false))
            );
        return new PublicApi(declarations);
    }

    /// <summary>The types declared with this simple name.</summary>
    public IReadOnlyList<Signatures.Declaration> Types(string name) =>
        _types.TryGetValue(name, out var found) ? found : [];

    /// <summary>The members with this name, on any type.</summary>
    public IReadOnlyList<Signatures.Declaration> Members(string name) =>
        _membersByName.TryGetValue(name, out var found) ? found : [];

    /// <summary>
    /// The members with this name on the type, or on a type it derives from that this API
    /// declares too.
    /// </summary>
    public IReadOnlyList<Signatures.Declaration> Members(string owner, string name)
    {
        var found = new List<Signatures.Declaration>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>([owner]);
        while (queue.TryDequeue(out var type))
        {
            if (!seen.Add(type))
                continue;
            if (_members.TryGetValue((type, name), out var members))
                found.AddRange(members);
            foreach (var declaration in Types(type))
            foreach (var b in declaration.Bases)
                queue.Enqueue(b.Split('<')[0]);
        }
        return found;
    }
}
