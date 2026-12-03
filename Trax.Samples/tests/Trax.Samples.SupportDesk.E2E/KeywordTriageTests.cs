using AwesomeAssertions;
using Trax.Core.Decisions;
using Trax.Samples.SupportDesk.Api.Deciders;
using Trax.StateMachine.Persistence.Decisions;

namespace Trax.Samples.SupportDesk.E2E;

/// <summary>
/// The keyword decider standing in for a model: one kind of keyword is a sure answer, several are a torn one the
/// lexicon's bars hold back, none is a guess; it names itself as the model, and refuses a question it has no rule for.
/// </summary>
public class KeywordTriageTests
{
    private static readonly ChoiceQuestion Route = new(
        "ticket-route",
        "Which team should handle this support ticket?",
        [
            new("Refund", Description: null),
            new("Escalate", Description: null),
            new("SelfServe", Description: null),
        ]
    );

    private static async Task<Answer> AskAsync(Question question, string text)
    {
        var result = await new KeywordTriage()
            .Decide(new DecisionRequest("test", new DecisionAbout(text), [question]), default)
            .ConfigureAwait(false);
        return result.Answers[question.Key];
    }

    [TestCase("I was charged twice, I want my money back", "Refund", 0.9)]
    [TestCase("The dashboard is down for all of us", "Escalate", 0.9)]
    [TestCase("How do I export my invoices?", "SelfServe", 0.9)]
    [TestCase("The site is down, I want a refund", "Escalate", 0.6)]
    [TestCase("hello?", "SelfServe", 0.2)]
    public async Task A_ticket_is_routed_by_its_keywords(string text, string choice, double sure)
    {
        var answer = await AskAsync(Route, text).ConfigureAwait(false);

        answer
            .Should()
            .BeEquivalentTo(new ChoiceAnswer(choice, sure) { Model = KeywordTriage.Model });
    }

    [Test]
    public async Task An_upset_customer_is_a_likely_yes()
    {
        var upset = new YesNoQuestion("upset", "Is the customer upset?", Yes: null, No: null);

        var angry = await AskAsync(upset, "This is the third time I have written")
            .ConfigureAwait(false);
        var calm = await AskAsync(upset, "Thanks, that fixed it").ConfigureAwait(false);

        angry.Should().BeOfType<YesNoAnswer>().Which.Probability.Should().Be(0.9);
        calm.Should().BeOfType<YesNoAnswer>().Which.Probability.Should().BeApproximately(0.1, 1e-9);
    }

    [Test]
    public async Task A_question_it_has_no_rule_for_is_refused()
    {
        var unknown = new YesNoQuestion("urgent", "Is it urgent?", Yes: null, No: null);

        await FluentActions
            .Awaiting(() => AskAsync(unknown, "anything"))
            .Should()
            .ThrowAsync<InvalidOperationException>()
            .WithMessage("*no rule for the question 'urgent'*");
    }
}
