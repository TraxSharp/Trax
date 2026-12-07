using Trax.Api.Auth;

namespace Trax.Samples.ContractSchema.E2E.Ollo;

/// <summary>Who the caller is to Ollo: the login its token names.</summary>
public static class OlloCaller
{
    public static string Login(TraxCaller who) => who.Principal?.DisplayName ?? "anonymous";
}
