using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Trax.Cli.Deploy;

/// <summary>The sign-in a stack creates.</summary>
internal sealed class DeployAuth
{
    public const string Cognito = "cognito";

    public const string MfaOptional = "optional";
    public const string MfaRequired = "required";

    public string Kind { get; set; } = Cognito;

    /// <summary>The setting the hosts read the issuer from.</summary>
    public string AuthorityKey { get; set; } = "Auth__Authority";

    /// <summary>
    /// Whether the pool the stack creates requires a second factor (an authenticator app) at sign-in:
    /// <c>optional</c> (the default), each user chooses; <c>required</c>, a user without one is sent to set one up at
    /// their next sign-in, which the app's sign-in must handle (Cognito's <c>MFA_SETUP</c> challenge).
    /// </summary>
    public string Mfa { get; set; } = MfaOptional;

    /// <summary>The setting the hosts read the audience (the app client's id) from.</summary>
    public string AudienceKey { get; set; } = "Auth__Audience";
}
