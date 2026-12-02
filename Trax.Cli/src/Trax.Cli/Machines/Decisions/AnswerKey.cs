using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Trax.Cli.Machines.Decisions;

/// <summary>
/// What identifies one recorded answer: the decision, the feature file, the scenario's name as written, the outline
/// row, and which asking of the decision in that scenario it is. A file and line is not used, since editing a feature
/// moves every line below the edit, and Reqnroll knows a scenario by its title and an outline row by its values, never
/// by line.
/// </summary>
/// <param name="Decision">The decision's name.</param>
/// <param name="Feature">The feature file, relative to the features directory, '/'-separated.</param>
/// <param name="Scenario">The scenario's name as written: an outline's with its placeholders unfilled.</param>
/// <param name="Row">
/// For an outline row, <see cref="RowHash"/> of its values; null otherwise. Two rows with the same values are one
/// scenario run twice, and are refused.
/// </param>
/// <param name="Occurrence">Which asking of the decision in the scenario it is, from 1.</param>
internal sealed record AnswerKey(
    string Decision,
    string Feature,
    string Scenario,
    string? Row,
    int Occurrence
)
{
    /// <summary>
    /// The SHA-256, as lowercase hex, of an outline row: the UTF-8 of a JSON array holding one <c>[column, value]</c>
    /// array per cell in the header's order, written compactly. Hashed so the answers file does not repeat the text a
    /// row may hold.
    /// </summary>
    internal static string RowHash(IReadOnlyList<KeyValuePair<string, string>> row)
    {
        var cells = new JsonArray();
        foreach (var (column, value) in row)
            cells.Add(new JsonArray(column, value));
        return Sha256(cells.ToJsonString());
    }

    /// <summary>The SHA-256 of <paramref name="text"/>'s UTF-8, as lowercase hex.</summary>
    internal static string Sha256(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    /// <summary>How a report names it.</summary>
    public override string ToString() =>
        string.Create(
            System.Globalization.CultureInfo.InvariantCulture,
            $"{Feature} '{Scenario}'{(Row is null ? "" : $" (row {Row[..12]})")}, {Decision} #{Occurrence}"
        );
}
