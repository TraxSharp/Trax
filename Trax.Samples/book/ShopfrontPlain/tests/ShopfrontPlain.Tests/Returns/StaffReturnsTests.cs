using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Http;
using ShopfrontPlain.Returns;

namespace ShopfrontPlain.Tests.Returns;

// What the staff page and the storefront see of each other's returns. Bo, staff, lists Ada's
// return, and the read is recorded; Grace, another customer, neither reads nor decides it.
[TestFixture]
public class StaffReturnsTests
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

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>().ConfigureAwait(false)
            ?? throw new InvalidOperationException("The hub answered nothing.");
    }

    private async Task<Guid> AdasReturn()
    {
        using var ada = SignedIn("ada", Roles.Customer);
        var response = await ada.PostAsync("/api/returns", content: null).ConfigureAwait(false);
        return (await Read<ReturnDto>(response).ConfigureAwait(false)).Id;
    }

    [Test]
    public async Task StaffList_ShowsACustomersReturn_AndRecordsTheRead()
    {
        var adas = await AdasReturn();
        using var bo = SignedIn("bo", Roles.Staff);

        var rows = await Read<List<ReturnRow>>(await bo.GetAsync("/api/staff/returns"));

        rows.Select(r => r.Id).Should().Equal(adas);
        var db = TestDatabase.NewContext();
        await using (db.ConfigureAwait(false))
        {
            var reads = await db.StaffReads.Where(r => r.ReturnId == adas).ToListAsync();
            reads.Select(r => r.Actor).Should().Equal("bo");
        }
    }

    [Test]
    public async Task AnotherCustomer_NeitherReadsNorDecidesAdasReturn()
    {
        var adas = await AdasReturn();
        using var grace = SignedIn("grace", Roles.Customer);

        (await grace.GetAsync($"/api/returns/{adas}"))
            .StatusCode.Should()
            .Be(HttpStatusCode.NotFound);
        (await Read<List<ReturnRow>>(await grace.GetAsync("/api/returns"))).Should().BeEmpty();
        var accepted = await grace.PostAsync($"/api/staff/returns/{adas}/accept", content: null);
        accepted.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await accepted.Content.ReadFromJsonAsync<Problem>())?.Code.Should().Be("FORBIDDEN");
    }

    [Test]
    public async Task Staff_CannotAcceptAReturnTheCheckHasNotLeft()
    {
        var adas = await AdasReturn();
        using var bo = SignedIn("bo", Roles.Staff);

        var accepted = await bo.PostAsync($"/api/staff/returns/{adas}/accept", content: null);

        accepted.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await accepted.Content.ReadFromJsonAsync<Problem>())?.Code.Should().Be("NO_TRANSITION");
    }
}
