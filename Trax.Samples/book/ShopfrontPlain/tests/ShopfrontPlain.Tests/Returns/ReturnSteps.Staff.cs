using Reqnroll;
using ShopfrontPlain.Auth;

namespace ShopfrontPlain.Tests.Returns;

// The steps of Shopfront's features/staff.feature that returns.feature does not have.
public sealed partial class ReturnSteps
{
    [Given(@"^(\w+) is a staff member$")]
    public void IsAStaffMember(string person)
    {
        people[person] = ReturnsHost.ClientFor($"{person}-{Guid.NewGuid():N}", Roles.Staff);
        staff.Add(person);
    }

    // Sent with a reason, and the check failed.
    [Given(@"^(\w+)'s return could not be checked$")]
    public async Task CouldNotBeChecked(string person)
    {
        await HasAReason(person).ConfigureAwait(false);
        await Sends(person).ConfigureAwait(false);
        ReturnsHost.Check.Answer = () =>
            throw new InvalidOperationException("The order service is down.");
        await ReturnsHost.RunChecks().ConfigureAwait(false);
        await ReturnIs(person, "could not be checked").ConfigureAwait(false);
    }

    [When(@"^(\w+) (accepts|refuses) (\w+)'s return$")]
    public async Task Decides(string person, string decision, string owner)
    {
        var move = string.Equals(decision, "accepts", StringComparison.Ordinal)
            ? "accept"
            : "refuse";
        // The answer is kept rather than checked: the support feature's agent is refused this.
        lastAnswer = await people[person]
            .PostAsync($"/api/staff/returns/{returns[owner]}/{move}", content: null)
            .ConfigureAwait(false);
    }

    [When(@"^the refund (is scheduled|cannot be scheduled|is called off)$")]
    public Task TheRefundAnswers(string outcome)
    {
        ReturnsHost.Refunds.Answer = outcome switch
        {
            "is scheduled" => () => Task.CompletedTask,
            "cannot be scheduled" => () =>
                throw new InvalidOperationException("The order cannot be read."),
            _ => () => throw new OperationCanceledException(),
        };
        return ReturnsHost.RunApprovals();
    }
}
