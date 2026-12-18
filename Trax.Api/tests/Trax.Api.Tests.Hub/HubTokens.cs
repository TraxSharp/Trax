using System.Text;

namespace Trax.Api.Tests.Hub;

/// <summary>The hub's JWT issuer, audience and key, for Development, which the tests mint their tokens with.</summary>
public static class HubTokens
{
    public const string Issuer = "trax-tests-hub";

    public const string Audience = "trax-tests";

    public static byte[] Key { get; } =
        Encoding.UTF8.GetBytes("trax-tests-hub-signing-key-do-not-use-in-production");
}
