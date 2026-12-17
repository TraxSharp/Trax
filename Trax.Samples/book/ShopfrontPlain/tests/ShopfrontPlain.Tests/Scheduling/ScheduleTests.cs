using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Scheduling;

namespace ShopfrontPlain.Tests.Scheduling;

[TestFixture]
public class ScheduleTests
{
    private WebApplicationFactory<Program>? app;

    [SetUp]
    public async Task StartTheApplication()
    {
        await TestDatabase.Reset();
        app = new WebApplicationFactory<Program>().WithWebHostBuilder(host =>
            host.UseEnvironment("Development")
                .UseSetting("ConnectionStrings:Shopfront", TestDatabase.Tests)
        );
    }

    [TearDown]
    public async Task StopTheApplication()
    {
        if (app is not null)
            await app.DisposeAsync();
    }

    private HttpClient SignedIn(string user, string role)
    {
        var client = (app ?? throw new InvalidOperationException("Not started.")).CreateClient();
        client.DefaultRequestHeaders.Authorization = new(
            "Bearer",
            DevJwt.Mint(user, role, TimeProvider.System)
        );
        return client;
    }

    [Test]
    public async Task Schedules_TheReportAndTheCheckAreScheduled()
    {
        var schedules = await SignedIn("lin", Roles.Staff)
            .GetFromJsonAsync<List<ScheduleRow>>("/api/schedules");

        var byName = (schedules ?? []).ToDictionary(s => s.Name, StringComparer.Ordinal);
        byName
            .Should()
            .ContainKey(ShopSchedules.StockReport)
            .WhoseValue.Cron.Should()
            .Be("0 2 * * *");
        byName.Should().ContainKey(ShopSchedules.LowStockCheck);
    }

    [Test]
    public async Task Schedules_Customer_IsForbidden()
    {
        var response = await SignedIn("ada", Roles.Customer).GetAsync("/api/schedules");

        response.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }
}
