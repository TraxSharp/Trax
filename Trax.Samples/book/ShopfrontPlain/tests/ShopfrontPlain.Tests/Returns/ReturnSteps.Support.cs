using System.Net;
using System.Net.Http.Json;
using Reqnroll;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Http;
using ShopfrontPlain.Returns;

namespace ShopfrontPlain.Tests.Returns;

// The steps of Shopfront's features/support.feature that the other two do not have: the support
// agent fills in and sends a customer's return through the support routes.
public sealed partial class ReturnSteps
{
    [Given(@"^(\w+) is the support agent$")]
    public void IsTheSupportAgent(string person) =>
        people[person] = ReturnsHost.ClientFor($"{person}-{Guid.NewGuid():N}", Roles.SupportAgent);

    [When(@"^(\w+) fills in (\w+)'s return for order ""(.*)"" because ""(.*)""$")]
    public async Task FillsInFor(string person, string owner, string orderId, string reason)
    {
        var response = await people[person]
            .PostAsJsonAsync(
                $"/api/support/returns/{returns[owner]}/describe",
                new DescribeReturn(orderId, reason)
            )
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
    }

    [When(@"^(\w+) sends (\w+)'s return$")]
    public async Task SendsFor(string person, string owner) =>
        lastAnswer = await people[person]
            .PostAsync($"/api/support/returns/{returns[owner]}/send", content: null)
            .ConfigureAwait(false);

    [Then(@"^(\w+) is not allowed$")]
    public async Task IsNotAllowed(string person)
    {
        people.Should().ContainKey(person);
        var answer = lastAnswer ?? throw new InvalidOperationException("Nothing was sent.");
        answer.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        var problem = await answer.Content.ReadFromJsonAsync<Problem>().ConfigureAwait(false);
        problem?.Code.Should().Be("FORBIDDEN");
    }
}
