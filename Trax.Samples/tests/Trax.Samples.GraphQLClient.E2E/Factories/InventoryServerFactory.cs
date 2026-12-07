using Microsoft.AspNetCore.Mvc.Testing;

namespace Trax.Samples.GraphQLClient.E2E.Factories;

/// <summary>
/// Boots the inventory server (server B) in-process, in Development, as WebApplicationFactory runs a host.
/// </summary>
public class InventoryServerFactory : WebApplicationFactory<InventoryServer.Program>;
