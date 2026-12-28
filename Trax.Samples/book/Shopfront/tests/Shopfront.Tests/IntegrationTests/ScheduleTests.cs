using Shopfront.Auth;
using Trax.Core.Extensions;

namespace Shopfront.Tests.IntegrationTests;

public class ScheduleTests : ShopHubTests
{
    [Test]
    public async Task Manifests_TheReportAndTheCheckAreScheduled()
    {
        var client = Hub.As("lin", Roles.Staff);

        var response = await client.Post(
            "{ operations { manifests(take: 10) { items { externalId cronExpression } } } }"
        );

        var manifests = response
            .GetProperty("data")
            .GetProperty("operations")
            .GetProperty("manifests")
            .GetProperty("items")
            .EnumerateArray()
            .ToDictionary(
                m => m.GetProperty("externalId").GetString().NotNull(),
                m => m.GetProperty("cronExpression").GetString(),
                StringComparer.Ordinal
            );
        manifests
            .Should()
            .ContainKey(ManifestNames.StockReport)
            .WhoseValue.Should()
            .Be("0 2 * * *");
        manifests.Should().ContainKey(ManifestNames.LowStockCheck);
    }
}
