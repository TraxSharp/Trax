using System.Text.Json.Nodes;

namespace Trax.StateMachine.Persistence.Integration;

/// <summary>
/// A customer's inquiry, which callers in the <c>staff</c> role read whoever owns it, and answer: <c>Answer</c> is
/// moved by staff, <c>Close</c> by nobody but the owner.
/// </summary>
public sealed class InquiryMachine : Machine<InquiryState, InquiryTrigger>
{
    public const string Id = "inquiry";

    protected override void Configure(IMachineBuilder<InquiryState, InquiryTrigger> m)
    {
        m.Id(Id)
            .Version(1)
            .StartsAt(InquiryState.Open, () => new JsonObject())
            .ReadBy("staff", "support")
            .MovedBy(InquiryTrigger.Answer, "staff");
        m.In(InquiryState.Open)
            .On(InquiryTrigger.Answer)
            .Requires("customer", "staff", "support")
            .To(InquiryState.Answered);
        m.In(InquiryState.Open).On(InquiryTrigger.Close).To(InquiryState.Closed);
    }
}
