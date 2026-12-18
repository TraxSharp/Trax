using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Trax.Api.GraphQL.PersistedOperations.Configuration;

public sealed partial class PersistedOperationsBuilder
{
    /// <summary>
    /// The setting <see cref="RequirePersistedOutsideDevelopment"/> reads in Development.
    /// </summary>
    internal const string RequireSetting = "PersistedOperations:Require";

    /// <summary>
    /// Reject requests with an inline <c>query</c> body. Defaults to true.
    /// Set false to operate in shadow mode (combine with
    /// <see cref="LogNonPersistedRequests"/>).
    /// </summary>
    public PersistedOperationsBuilder RequirePersisted(bool require = true)
    {
        _requirePersisted = require;
        return this;
    }

    /// <summary>
    /// When true, log every inline-query request at Information level.
    /// Enable during phased rollout so you can see what would be rejected
    /// before flipping <see cref="RequirePersisted"/> on.
    /// </summary>
    public PersistedOperationsBuilder LogNonPersistedRequests(bool log = true)
    {
        _logNonPersistedRequests = log;
        return this;
    }

    /// <summary>
    /// The usual posture in one call: persisted operations are required in every environment but
    /// Development. In Development the <c>PersistedOperations:Require</c> setting decides, and it
    /// defaults to true; set it to false to run documents sent as text while writing tests or
    /// exploring by hand. When enforcement ends up off, every inline request is logged.
    /// </summary>
    /// <remarks>
    /// Outside Development the setting is not read, so no configuration source can turn
    /// enforcement off in production. An unset environment is Production. Introspection follows
    /// enforcement: it passes only while enforcement is off, unless the host also calls
    /// <see cref="AllowIntrospection"/>.
    /// </remarks>
    public PersistedOperationsBuilder RequirePersistedOutsideDevelopment(
        IHostEnvironment environment,
        IConfiguration configuration
    )
    {
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(configuration);

        var require =
            !environment.IsDevelopment()
            || configuration.GetValue(RequireSetting, defaultValue: true);

        return RequirePersisted(require).LogNonPersistedRequests(!require);
    }
}
