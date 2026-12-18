using ShopfrontPlain.Http;

namespace ShopfrontPlain.Hosting;

// The API answers only the requests on this list: the storefront's, and the staff's that the
// console would send. Anything else under /api is refused, or, where refusing is switched off,
// logged. A path segment in braces stands for any value.
public static class PersistedOperations
{
    private static readonly (string Method, string Path)[] Registered =
    [
        // The storefront's.
        ("GET", "/api/products"),
        ("GET", "/api/orders"),
        ("POST", "/api/orders"),
        ("GET", "/api/runs/{id}"),
        ("POST", "/api/checkouts"),
        ("GET", "/api/checkouts/{id}"),
        ("POST", "/api/checkouts/{id}/SetLines"),
        ("POST", "/api/checkouts/{id}/SetAddress"),
        ("POST", "/api/checkouts/{id}/Back"),
        ("POST", "/api/checkouts/{id}/ChoosePayment"),
        ("POST", "/api/checkouts/{id}/PlaceOrder"),
        ("POST", "/api/checkouts/{id}/Retry"),
        ("POST", "/api/checkouts/{id}/StartOver"),
        ("POST", "/api/checkouts/{id}/Track"),
        ("POST", "/api/returns"),
        ("GET", "/api/returns"),
        ("GET", "/api/returns/{id}"),
        ("POST", "/api/returns/{id}/describe"),
        ("POST", "/api/returns/{id}/send"),
        // The staff's.
        ("GET", "/api/runs"),
        ("POST", "/api/runs/{id}/requeue"),
        ("POST", "/api/runs/{id}/resume"),
        ("GET", "/api/schedules"),
        ("POST", "/api/schedules/{name}/run"),
        ("GET", "/api/dead-letters"),
        ("POST", "/api/dead-letters/{id}/requeue"),
        ("POST", "/api/dead-letters/{id}/acknowledge"),
        // The staff page's.
        ("GET", "/api/staff/returns"),
        ("GET", "/api/staff/returns/{id}"),
        ("POST", "/api/staff/returns/{id}/accept"),
        ("POST", "/api/staff/returns/{id}/refuse"),
        // The support agent's.
        ("GET", "/api/support/returns/{id}"),
        ("POST", "/api/support/returns/{id}/describe"),
        ("POST", "/api/support/returns/{id}/send"),
    ];

    public static IApplicationBuilder UsePersistedOperations(
        this IApplicationBuilder app,
        bool require,
        ILogger logger
    ) =>
        app.Use(
            async (context, next) =>
            {
                var request = context.Request;
                if (
                    request.Path.StartsWithSegments("/api", StringComparison.Ordinal)
                    && !HttpMethods.IsOptions(request.Method)
                    && !IsRegistered(request.Method, request.Path.Value ?? "")
                )
                {
                    if (require)
                    {
                        await Problems
                            .PersistedOperationRequired()
                            .ExecuteAsync(context)
                            .ConfigureAwait(false);
                        return;
                    }
                    logger.LogWarning(
                        "Would refuse {Method} {Path}: not a registered request.",
                        request.Method,
                        request.Path
                    );
                }
                await next(context).ConfigureAwait(false);
            }
        );

    public static bool IsRegistered(string method, string path)
    {
        var segments = path.TrimEnd('/').Split('/');
        return Registered.Any(r =>
            string.Equals(r.Method, method, StringComparison.OrdinalIgnoreCase)
            && Matches(r.Path.Split('/'), segments)
        );
    }

    private static bool Matches(string[] pattern, string[] segments) =>
        pattern.Length == segments.Length
        && pattern
            .Zip(segments)
            .All(p =>
                p.First.StartsWith('{')
                || string.Equals(p.First, p.Second, StringComparison.OrdinalIgnoreCase)
            );
}
