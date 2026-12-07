using System.Text.Json;
using HotChocolate.AspNetCore.Subscriptions.Protocols;

namespace Trax.Api.GraphQL.Subscriptions;

/// <summary>
/// Deserializes the <c>connection_init</c> payload of a GraphQL-over-WebSocket frame
/// into a typed record.
/// </summary>
/// <remarks>
/// HotChocolate hands the payload over as raw JSON. Clients send the well-known keys in
/// camelCase (<c>authToken</c>, <c>apiKey</c>, <c>bearer</c>), so the reader uses the web
/// defaults: camelCase naming plus case-insensitive matching, which also accepts the
/// PascalCase spellings some hand-rolled clients emit.
/// <para>
/// A payload that is absent, null, or not valid JSON for the target shape yields
/// <see langword="null"/> rather than throwing — the interceptors treat a missing payload and a
/// malformed one identically, rejecting the connection with the same message.
/// </para>
/// </remarks>
internal static class ConnectionInitPayloadReader
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = false,
        RespectRequiredConstructorParameters = false,
    };

    /// <summary>
    /// The token of an <c>authorization</c> value in the <c>Bearer</c> scheme, as a client sends it
    /// on HTTP (<c>"Bearer eyJ…"</c>), or <see langword="null"/> for any other scheme or none.
    /// </summary>
    public static string? BearerOf(string? authorization)
    {
        const string Scheme = "Bearer ";
        if (
            authorization is null
            || !authorization.StartsWith(Scheme, StringComparison.OrdinalIgnoreCase)
        )
            return null;
        var token = authorization[Scheme.Length..].Trim();
        return token.Length == 0 ? null : token;
    }

    /// <summary>
    /// The JWT a payload carries: <c>authToken</c>, else <c>bearer</c>, else a Bearer
    /// <c>authorization</c>. A key that is empty or blank carries no token, so the next is read.
    /// </summary>
    public static string? JwtOf(string? authToken, string? bearer, string? authorization) =>
        NotBlank(authToken) ?? NotBlank(bearer) ?? BearerOf(authorization);

    /// <summary>
    /// The API key a payload carries: <c>authToken</c>, else <c>apiKey</c>. A key that is empty or
    /// blank carries no key, so the next is read.
    /// </summary>
    public static string? ApiKeyOf(string? authToken, string? apiKey) =>
        NotBlank(authToken) ?? NotBlank(apiKey);

    private static string? NotBlank(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;

    /// <summary>
    /// Reads the payload as <typeparamref name="T"/>, or returns <see langword="null"/> when the
    /// frame carries no payload or the payload does not deserialize.
    /// </summary>
    public static T? TryRead<T>(IOperationMessagePayload payload)
        where T : class
    {
        try
        {
            return payload.Payload?.Deserialize<T>(Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
