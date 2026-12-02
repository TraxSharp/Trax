using Trax.Samples.Shared.Auth;

namespace Trax.Samples.SupportDesk.Api.Auth;

/// <summary>
/// The demo's sign-in, Development only (ADR <c>Trax.Docs/adr/0035</c>): a token for one person, named and given one
/// role, signed with a key published in this repository. The feature tests mint one per person per scenario. The key
/// carries <c>do-not-use-in-production</c>, so a host using it refuses to start outside Development.
/// </summary>
public static class DemoTokens
{
    public const string SigningKeyText = "supportdesk-sample-signing-key-do-not-use-in-production";

    public static readonly DemoTokenIssuer Issuer = new(
        issuer: "trax-samples-supportdesk-dev",
        audience: "trax-samples-supportdesk",
        signingKeyText: SigningKeyText,
        roles: SupportDeskRoles.All
    );
}
