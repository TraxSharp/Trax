using System.Net.Http.Json;
using Reqnroll;
using ShopfrontPlain.Auth;
using ShopfrontPlain.Http;
using ShopfrontPlain.Returns;

namespace ShopfrontPlain.Tests.Returns;

// The steps of Shopfront's features/returns.feature, against the plain hub. Every person of every
// scenario signs in as a user of their own, so no scenario sees another's returns. The staff
// feature's own steps are in ReturnSteps.Staff.cs.
[Binding]
public sealed partial class ReturnSteps
{
    private const string AnOrder = "3f2b8c1e-5d4a-4f7b-9c2e-1a6d8e0b7f45";

    private readonly Dictionary<string, HttpClient> people = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Guid> returns = new(StringComparer.Ordinal);
    private readonly HashSet<string> staff = new(StringComparer.Ordinal);
    private HttpResponseMessage? lastAnswer;

    [BeforeTestRun]
    public static Task StartTheHub() => ReturnsHost.Start();

    [AfterTestRun]
    public static Task StopTheHub() => ReturnsHost.Stop();

    [Given(@"^(\w+) is a customer$")]
    public void IsACustomer(string person) =>
        people[person] = ReturnsHost.ClientFor($"{person}-{Guid.NewGuid():N}", Roles.Customer);

    [Given(@"^(\w+) has a return$")]
    public async Task HasAReturn(string person)
    {
        var response = await people[person]
            .PostAsync("/api/returns", content: null)
            .ConfigureAwait(false);
        returns[person] = (await Read<ReturnDto>(response).ConfigureAwait(false)).Id;
    }

    [When(@"^(\w+) fills in her return for order ""(.*)"" because ""(.*)""$")]
    public Task FillsIn(string person, string orderId, string reason) =>
        Describe(person, orderId, reason);

    [Given(@"^(\w+)'s return has a reason$")]
    public Task HasAReason(string person) => Describe(person, AnOrder, "It arrived broken");

    [Given(@"^(\w+)'s return has no reason$")]
    public async Task HasNoReason(string person) =>
        (await Return(person).ConfigureAwait(false)).Reason.Should().BeNull();

    [When(@"^(\w+) sends her return$")]
    public async Task Sends(string person) =>
        lastAnswer = await people[person]
            .PostAsync($"/api/returns/{returns[person]}/send", content: null)
            .ConfigureAwait(false);

    [Then(@"^(\w+) is told ""(.*)""$")]
    public async Task IsTold(string person, string message)
    {
        people.Should().ContainKey(person);
        var answer = lastAnswer ?? throw new InvalidOperationException("Nothing was sent.");
        answer.IsSuccessStatusCode.Should().BeFalse();
        var problem = await answer.Content.ReadFromJsonAsync<Problem>().ConfigureAwait(false);
        problem?.Message.Should().Be(message);
    }

    [Then(
        @"^(\w+)'s return (is a draft|is still a draft|is being checked|is accepted|was refused|"
            + "could not be checked|is being refunded|was declined)$"
    )]
    public async Task ReturnIs(string person, string phrase) =>
        (await Return(person).ConfigureAwait(false))
            .State.Should()
            .Be(
                phrase switch
                {
                    "is a draft" or "is still a draft" => nameof(ReturnState.Draft),
                    "is being checked" => nameof(ReturnState.Checking),
                    "is accepted" => nameof(ReturnState.Accepted),
                    "was refused" => nameof(ReturnState.Refused),
                    "is being refunded" => nameof(ReturnState.Refunding),
                    "was declined" => nameof(ReturnState.Declined),
                    _ => nameof(ReturnState.Unchecked),
                }
            );

    [Then(@"^(\w+)'s returns show reason ""(.*)""$")]
    public async Task ShowReason(string person, string reason) =>
        (await Row(person).ConfigureAwait(false)).Reason.Should().Be(reason);

    [Then(@"^(\w+)'s returns show status ""(.*)""$")]
    public async Task ShowStatus(string person, string status) =>
        (await Row(person).ConfigureAwait(false)).Status.Should().Be(status);

    [When(@"^the return (is accepted|is refused|cannot be checked|is called off)$")]
    public Task TheCheckAnswers(string outcome)
    {
        ReturnsHost.Check.Answer = outcome switch
        {
            "is accepted" => () => Task.FromResult(true),
            "is refused" => () => Task.FromResult(false),
            "cannot be checked" => () =>
                throw new InvalidOperationException("The order service is down."),
            _ => () => throw new OperationCanceledException(),
        };
        return ReturnsHost.RunChecks();
    }

    private async Task Describe(string person, string orderId, string reason)
    {
        var response = await people[person]
            .PostAsJsonAsync(
                $"/api/returns/{returns[person]}/describe",
                new DescribeReturn(orderId, reason)
            )
            .ConfigureAwait(false);
        await Read<ReturnDto>(response).ConfigureAwait(false);
    }

    private async Task<ReturnDto> Return(string person)
    {
        var response = await people[person]
            .GetAsync($"/api/returns/{returns[person]}")
            .ConfigureAwait(false);
        return await Read<ReturnDto>(response).ConfigureAwait(false);
    }

    // The row of the person's return in the view as they read it; for staff, who have none of
    // their own, the scenario's one return.
    private async Task<ReturnRow> Row(string person)
    {
        var path = staff.Contains(person) ? "/api/staff/returns" : "/api/returns";
        var response = await people[person].GetAsync(path).ConfigureAwait(false);
        var rows = await Read<List<ReturnRow>>(response).ConfigureAwait(false);
        var id = returns.TryGetValue(person, out var own) ? own : returns.Values.Single();
        return rows.Single(r => r.Id == id);
    }

    private static async Task<T> Read<T>(HttpResponseMessage response)
    {
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>().ConfigureAwait(false)
            ?? throw new InvalidOperationException("The hub answered nothing.");
    }
}
