using System.Text.Json.Nodes;

namespace Trax.StateMachine.Persistence.Integration;

/// <summary>A customer's inquiry, which callers in the <c>staff</c> role read whoever owns it.</summary>
public sealed class InquiryMachine : Machine<InquiryState, InquiryTrigger>
{
    public const string Id = "inquiry";

    protected override void Configure(IMachineBuilder<InquiryState, InquiryTrigger> m)
    {
        m.Id(Id).Version(1).StartsAt(InquiryState.Open, () => new JsonObject()).ReadBy("staff");
        m.In(InquiryState.Open).On(InquiryTrigger.Close).To(InquiryState.Closed);
    }
}
