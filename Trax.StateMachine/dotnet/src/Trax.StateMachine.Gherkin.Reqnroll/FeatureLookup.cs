using System.Text.Json.Nodes;

namespace Trax.StateMachine.Gherkin.Reqnroll;

/// <summary>
/// A value a Given gave a lookup, for the arranger registered with <see cref="TraxFeatureDriverOptions.Arrange"/> to
/// make true in what the host's own lookup reads.
/// </summary>
/// <param name="Name">The lookup's name in the glossary.</param>
/// <param name="Machine">The machine whose guard reads it, by its id in the glossary.</param>
/// <param name="Person">The person whose instance it is, or null for a system instance.</param>
/// <param name="Instance">The instance's id on the host.</param>
/// <param name="Context">The instance's context as the host holds it now; a copy.</param>
/// <param name="Value">The value the host's lookup must give for the instance's next moves; a copy.</param>
/// <seealso href="https://traxsharp.net/docs/sdk-reference/statemachine-api/feature-bindings">SDK reference</seealso>
public sealed record FeatureLookup(
    string Name,
    string Machine,
    string? Person,
    Guid Instance,
    JsonObject Context,
    JsonNode? Value
);
