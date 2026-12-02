---
title: Semantic control flow
description: "Why a Trax decision declares every path in code or the lexicon and lets a model pick only among them, and what CI and trax machine eval each prove."
type: explanation
area: trains
nav_order: 6
---

# Semantic control flow

Some branches depend on what a piece of text means: whether a support ticket asks for a refund, whether a customer is
upset, how bad a reported problem is. No rule written in code reads that well, and a model does. Semantic control flow
is the name for letting a model make that call without letting it decide anything else. The programmer declares every
path; a decider supplies the judgment; the model never changes the graph. In short, deterministic orchestration,
probabilistic judgment.

## Where the line is drawn

An agent framework hands the model the next step: it reads the situation, picks a tool or writes a plan, and the path
the run takes is whatever the model produced. That is the right shape when the steps cannot be known in advance. It is
the wrong one when they can, because nobody can list, review or test the paths a run might take, and the model's
mistakes become new paths.

A Trax decision is the other shape. The chain or the machine names every track before anything runs. The decider is
asked one typed question about one value and answers with an option from a closed list, a confidence and, for a
choice, a probability per option. Trax checks the answer fits, compares it to the bars the declaration set, and takes
the track the declaration put there. An answer naming an option nobody declared is refused, not followed. The host's
[startup check](/docs/core/decisions#what-the-startup-check-verifies) has already read every track, so a path no one
wrote cannot exist. With decision recording on, every answer is kept with the run, and a retry replays it rather than
asking again.

What this gives up is the model's freedom to find a route nobody thought of. A decision is for a branch whose options
the team can write down. An open-ended task still wants an agent, and Trax has its place around one in
[Trax and AI agents](/docs/ai-agents).

## Three kinds of question

Every decision is one of three kinds, written in C# on a train or in the lexicon for a machine written as features.

| Question | In C# | In the lexicon | Answers |
| --- | --- | --- | --- |
| Which of these? | `Choice<TTrack>()` and [Switch](/docs/sdk-reference/train-methods/switch) | `Decision: <name> "<question>"` with `Option:` lines | one option |
| Yes or no? | `YesNo<TQuestion>()` and [Gate](/docs/sdk-reference/train-methods/gate) | `Decision: <name> "<question>" yes or no` | `Yes` or `No` |
| How much, on an ordered scale? | `Score<TLevel>()` and [Scale](/docs/sdk-reference/train-methods/scale) | `Decision: <name> "<question>" on a scale` with `Level:` lines, lowest first | one level |

The words matter more than the names. A model judges by the question and each option's description, so both are part
of the declaration, and a reworded description is a change to the decision like any other.

In C#, the tracks are chains inside a `Switch`, and the bars are `requireConfidence` per track and `RequireConfidence`
for the switch. [Decisions](/docs/core/decisions) owns the detail:

```csharp from=Trax.Core/tests/Trax.Core.Tests.Integration/Examples/Decisions/SupportDesk.cs
public class TriageTicket(IDecider decider) : Train<SupportRequest, Resolution>
{
    protected override Task<Either<Exception, Resolution>> Junctions() =>
        AddServices(decider)
            .Chain<ParseTicket>()
            .Switch<Ticket, TicketTrack>(tracks =>
                tracks
                    .When(
                        TicketTrack.Refund,
                        t => t.Chain<IssueRefund>().Chain<NotifyCustomer>(),
                        requireConfidence: 0.7
                    )
                    .When(TicketTrack.Escalate, t => t.Chain<OpenIncident>())
                    .When(TicketTrack.SelfServe, t => t.Chain<SendHelpArticle>())
                    .RequireConfidence(0.5)
                    .Otherwise(t => t.Chain<QueueForHuman>())
            )
            .Chain<CloseTicket>()
            .Resolve();
}
```

In the lexicon, the same decision is declared once, and each machine state that makes it says where every answer goes.
This is the [SupportDesk sample](https://github.com/TraxSharp/Trax/tree/main/Trax.Samples/samples/SupportDesk):

```text from=Trax.Samples/samples/SupportDesk/features/supportdesk.lexicon
Decision: ticket-route "Which team should handle this support ticket?"
  About: message
  Option: Refund    "The customer wants their money back for something they paid for." at 0.7 costly
  Option: Escalate  "Something is broken or unsafe: an outage, lost data, a break-in to an account or a legal threat."
  Option: SelfServe "A how-to question the help centre already answers."
  At least: 0.5
  Eval: at least 0.8
  Decided by: support-model
# ...
Decides: ticket-route in Triaging
  Outcome: "the ticket goes to refunds"  when Refund and context refund is at most 200
  Outcome: "the ticket goes to a person" when Refund
  Outcome: "the ticket is escalated"     when Escalate
  Outcome: "the ticket gets an article"  when SelfServe
  Outcome: "the triage is unsure"        when unsure
  Outcome: "the triage fails"            when it fails
  Outcome: "the triage is called off"    when it is called off
```

The yes or no and the scale kinds look the same, with their own answers:

```text from=Trax.Samples/samples/SupportDesk/features/supportdesk.lexicon
Decision: upset "Is the customer upset?" yes or no
  About: message
  Option: Yes "Angry or fed up: complaining about waiting, writing again, or threatening to leave." at 0.7
  Option: No  "Calm, even when the problem is a serious one."
  Refuses to guess
  Decided by: support-model

Decision: severity "How bad is the problem the customer reports?" on a scale
  About: impact
  Level: Minor    "One person is affected, and there is a way around it."
  Level: Major    "Several people are affected, or there is no way around it."
  Level: Critical "Everyone is affected, or data, money or an account is at risk."
  At least: 0.5
  Decided by: support-model
```

The lexicon is stricter than C# about what has to be written down. Every answer has an outcome, and so do an unsure
answer (unless the decision refuses to guess), a failure and a cancellation. The state runs one library train,
[IDecideTrain](/docs/sdk-reference/statemachine-api/decide-train), through the same invoke path as any train a state
runs, so the per-owner run cap and decision recording apply to it. Every keyword, and every refusal, is in the
[lexicon reference](/docs/reference/lexicon#under-decision).

## The features are the examples

A threshold is only as good as the labelled cases it was tuned on. In a machine written as features, a scenario that
reaches a decision is one of those cases, written by the person who owns the behaviour:

```gherkin from=Trax.Samples/samples/SupportDesk/features/triage.feature
Scenario: A refund over the limit goes to a person
  When Ada asks for "450" back on her ticket
  Then Ada's ticket is new
  And Ada's tickets show refund "450"
  When Ada sends her ticket saying "My new laptop arrived with a cracked screen. I want a full refund, not a repair."
  Then Ada's ticket is being triaged
  When the ticket goes to a person
  Then Ada's ticket is with a person
  And Ada's tickets show route "With a person"
```

The message is what the decider would be given. The When that names an outcome is the label, and the Then says where
that outcome leads. Two different checks read these scenarios, and they prove different things.

| | CI, with no model | `trax machine eval`, with a live decider |
| --- | --- | --- |
| Asks | nobody: each decision is answered from the When that names its outcome | the decider, once per case, with the judged field as the host would send it |
| Proves | the routing: every answer goes where the Then says, through the host's own rules and guards | the judgment: how often the decider's answer routes where the features say |
| Fails when | a Then does not hold, a When names an outcome the decision does not have, or an outcome has no scenario | nothing: it warns about a decision under its floor and records the answers anyway, for the check below to fail on |
| Writes | nothing | `<name>.answers` beside each feature: the answer, the decision's fingerprint, the model and a hash of the text |

CI then holds the recorded answers to the features. `trax machine from-gherkin --check` fails when an `.answers` file
is stale (the question or an option was reworded, the model or decider key changed, a message was edited, a scenario
was added or removed) and when a decision's recorded accuracy is under its `Eval: at least` floor. A pull request that
rewords a question or moves to a new model therefore shows the answers that changed and what that did to accuracy, and
cannot merge with answers recorded against the old wording. CI never calls the model: the eval is run by a person with
access to the decider, and its result is committed. The [CLI reference](/docs/reference/cli#trax-machine-eval) has the
options, and [Feature bindings](/docs/sdk-reference/statemachine-api/feature-bindings) how the host tests answer from
the When.

A C# train has no features to read, so its labelled cases are tests with a `ScriptedDecider`
([Test a train's decisions](/docs/core/test-train-decisions)) and, on real traffic, a
[shadow](/docs/core/try-a-decider-in-shadow).

## Bars are for accuracy, not security

A confidence bar stops the train acting on an answer the decider was unsure of. That is all it does. A model's
confidence is whatever the text talks it into, and the text is written by whoever sends it: a message that says it is
plainly a refund request, in every way the model finds convincing, gets a confident `Refund`. A bar filters honest
uncertainty, not a customer arguing with the model.

So an option that costs something when it is wrong needs a guard the text cannot reach. In the lexicon, an option
marked `costly` must be guarded on a context field other than the judged one, and a later outcome must take the same
answer when the guard fails; derivation refuses the lexicon otherwise. In SupportDesk, `Refund` goes to the refunds
team only when `refund is at most 200`, and to a person otherwise, however sure the decider was.

The guard is only as good as the field it reads. It should be one the customer cannot set, or can set only against
their own interest. SupportDesk's guard reads the refund the customer asked for, which works because the amount asked
is the most the refunds team would pay: writing a smaller number to get under the limit gets the customer less, not
more. A field the customer could raise to their advantage would make the guard worthless; read a value the server
holds instead, such as an order total from your own records. In C#, nothing checks this for you: a costly track guards
itself, with a junction or a nested routing step that reads such a value before it acts.

## What the decider sees

A lexicon decision names one context field with `About:`, and the host hands the decider that value and nothing else
of the instance: not the owner, not the other fields, not the machine's history. A decision cannot leak what it was
never given, and the decider's request can be read in full from the lexicon. A C# decider is handed the state the step
names, so give a decision a type that holds only what it should judge.

The features' messages are sent to the decider by `trax machine eval`, and they are committed to the repository.
Write them as examples. Never paste a real customer's message into a feature: it would be published with the code and
sent to whichever decider the eval names. The `.answers` file stores a hash of each message, never the text, and the
eval refuses an endpoint off the machine unless it is given `--allow-remote`.

## Budgets

A decision is a paid call that finishes in about a second, so the live-run cap, which bounds how many run at once,
does not bound how many are asked. A host that serves lexicon decisions holds each owner to a
[decision budget](/docs/sdk-reference/statemachine-api/decide-train#budget) per window, refused at the send that would
start one over it, before any model is called. The defaults are finite and there is no setting for no budget.

The budget bounds what one owner can buy, not how many requests reach the model at once. Set `MaxConcurrentRequests`
on [AddSystemOneDecider](/docs/sdk-reference/configuration/add-system-one-decider) on every host that runs decisions,
so a burst from many owners waits for a slot instead of being turned away by the provider.

## SDK Reference

> [Switch](/docs/sdk-reference/train-methods/switch) | [Gate](/docs/sdk-reference/train-methods/gate) | [Scale](/docs/sdk-reference/train-methods/scale) | [IDecideTrain](/docs/sdk-reference/statemachine-api/decide-train) | [Feature bindings](/docs/sdk-reference/statemachine-api/feature-bindings) | [AddSystemOneDecider](/docs/sdk-reference/configuration/add-system-one-decider)
