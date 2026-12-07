using System.Text.RegularExpressions;

namespace Trax.Cli.Generator.Contracts;

/// <summary>
/// <c>trax generate --contract --check</c>: compares a contract schema file with the registration a hub was generated
/// with. The same SHA-256 passes. A file that changed fails when one of its root fields has no mapping in the
/// registration, or a mapping names a field the file no longer declares, since the host would refuse to start; it
/// passes, with a note, when every field still has its train, since startup checks each train still fits.
/// </summary>
internal static partial class ContractCheck
{
    /// <summary>Checks <paramref name="contract"/> against the registration at <paramref name="registrationPath"/>.</summary>
    /// <returns>0 when the hub still serves the file, 1 when it does not.</returns>
    public static async Task<int> RunAsync(
        ContractSchema contract,
        string registrationPath,
        TextWriter stdout,
        TextWriter stderr
    )
    {
        if (!File.Exists(registrationPath))
        {
            await stderr
                .WriteLineAsync(
                    $"No contract registration at {registrationPath}: generate the hub with trax generate --contract first."
                )
                .ConfigureAwait(false);
            return 1;
        }
        var registration = await File.ReadAllTextAsync(registrationPath).ConfigureAwait(false);
        var recorded = RecordedHash.Match(registration);
        if (
            recorded.Success
            && string.Equals(
                recorded.Groups["hash"].Value,
                contract.Sha256,
                StringComparison.Ordinal
            )
        )
        {
            await stdout
                .WriteLineAsync(
                    $"{contract.FileName} is the file {registrationPath} was generated from."
                )
                .ConfigureAwait(false);
            return 0;
        }

        return await ReportChangedAsync(contract, registration, registrationPath, stdout, stderr)
            .ConfigureAwait(false);
    }

    // The file changed: names each field with no train, and each mapping of a field the file no longer declares.
    private static async Task<int> ReportChangedAsync(
        ContractSchema contract,
        string registration,
        string registrationPath,
        TextWriter stdout,
        TextWriter stderr
    )
    {
        var mapped = Mapped
            .Matches(registration)
            .Select(m => m.Groups["coordinate"].Value)
            .ToHashSet(StringComparer.Ordinal);
        var declared = contract.Fields.Select(f => f.Coordinate).ToList();
        var unmapped = declared.Where(c => !mapped.Contains(c)).ToList();
        var gone = mapped
            .Where(c => !declared.Contains(c, StringComparer.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToList();
        foreach (var coordinate in unmapped)
            await stdout.WriteLineAsync($"  NO TRAIN {coordinate}").ConfigureAwait(false);
        foreach (var coordinate in gone)
            await stdout.WriteLineAsync($"  GONE     {coordinate}").ConfigureAwait(false);

        if (unmapped.Count > 0 || gone.Count > 0)
        {
            await stderr
                .WriteLineAsync(
                    $"{contract.FileName} changed since {registrationPath} was generated, and the host would refuse "
                        + "it: map each field above to a train (or run trax generate --contract into a new directory "
                        + "and copy its trains across), remove each mapping of a field the file no longer declares, "
                        + $"and set SchemaSha256 to {contract.Sha256}."
                )
                .ConfigureAwait(false);
            return 1;
        }
        await stdout
            .WriteLineAsync(
                $"{contract.FileName} changed since {registrationPath} was generated, but every field still has a "
                    + "train; the host checks at startup that each still fits. Set SchemaSha256 to "
                    + $"{contract.Sha256} once you have checked them."
            )
            .ConfigureAwait(false);
        return 0;
    }

    [GeneratedRegex(
        "SchemaSha256\\s*=\\s*\"(?<hash>[0-9a-f]{64})\"",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex RecordedHash { get; }

    [GeneratedRegex(
        "\\.Field\\(\\s*\"(?<coordinate>[^\"]+)\"",
        RegexOptions.ExplicitCapture,
        matchTimeoutMilliseconds: 1000
    )]
    private static partial Regex Mapped { get; }
}
