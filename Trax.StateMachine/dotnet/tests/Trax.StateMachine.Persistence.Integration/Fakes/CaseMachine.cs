using System.Text.Json.Nodes;
using static Trax.StateMachine.Rules;

namespace Trax.StateMachine.Persistence.Integration.Fakes;

/// <summary>
/// A support case: from <c>Open</c>, <c>Triage</c> (any caller, guarded on its input's priority), <c>Cancel</c>
/// (Approver only) and <c>Close</c> (any caller, guarded on the context's title not being empty).
/// </summary>
public sealed class CaseMachine : Machine<CaseState, CaseTrigger>
{
    public const string Id = "case";

    public const string Approver = "Approver";

    protected override void Configure(IMachineBuilder<CaseState, CaseTrigger> m)
    {
        m.Id(Id)
            .Version(1)
            .StartsAt(CaseState.Open, () => new JsonObject { ["title"] = "" })
            .Get(r => r.OwnerOnly())
            .Watch(r => r.OwnerOnly())
            .Discard(r => r.OwnerOnly());

        m.In(CaseState.Open)
            .Context<CaseContext>()
            .On(CaseTrigger.Triage)
            .WithInput<CaseTriageInput>()
            .AnyAuthenticated()
            .When(Input((CaseTriageInput i) => i.Priority).GreaterThan(0))
            .To(CaseState.Triaged)
            .On(CaseTrigger.Cancel)
            .Requires(Approver)
            .To(CaseState.Cancelled)
            .On(CaseTrigger.Close)
            .AnyAuthenticated()
            .When(Field((CaseContext c) => c.Title).NonEmpty())
            .To(CaseState.Closed);

        m.In(CaseState.Triaged).Context<CaseContext>();
        m.In(CaseState.Cancelled).Context<CaseContext>();
        m.In(CaseState.Closed).Context<CaseContext>();
    }
}
