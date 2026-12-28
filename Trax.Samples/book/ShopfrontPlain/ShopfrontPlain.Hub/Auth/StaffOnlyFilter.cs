using ShopfrontPlain.Http;

namespace ShopfrontPlain.Auth;

public static class StaffOnlyFilter
{
    // Signed in as staff. A role check here rather than a policy, so the refusal carries the
    // problem body.
    public static RouteGroupBuilder StaffOnly(this RouteGroupBuilder group)
    {
        group
            .RequireAuthorization()
            .AddEndpointFilter(
                (context, next) =>
                    context.HttpContext.User.IsInRole(Roles.Staff)
                        ? next(context)
                        : ValueTask.FromResult<object?>(Problems.Forbidden())
            );
        return group;
    }
}
