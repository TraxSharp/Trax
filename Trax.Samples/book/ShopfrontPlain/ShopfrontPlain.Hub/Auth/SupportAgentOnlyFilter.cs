using ShopfrontPlain.Http;

namespace ShopfrontPlain.Auth;

public static class SupportAgentOnlyFilter
{
    // Signed in as the support agent. A role check here rather than a policy, so the refusal
    // carries the problem body.
    public static RouteGroupBuilder SupportAgentOnly(this RouteGroupBuilder group)
    {
        group
            .RequireAuthorization()
            .AddEndpointFilter(
                (context, next) =>
                    context.HttpContext.User.IsInRole(Roles.SupportAgent)
                        ? next(context)
                        : ValueTask.FromResult<object?>(Problems.Forbidden())
            );
        return group;
    }
}
