using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Contributes.Contribute.Junctions;

public sealed class ContributeJunction(OlloDesk desk, TraxCaller who)
    : Junction<ContributeInput, ContributionResult>
{
    public override Task<ContributionResult> Run(ContributeInput input) =>
        Task.FromResult(
            desk.HasJoined(input.Session, OlloCaller.Login(who))
                ? new ContributionResult
                {
                    Outcome = SendOutcome.Sent,
                    Session = desk.Read(input.Session, OlloCaller.Login(who)),
                }
                : new ContributionResult
                {
                    Outcome = SendOutcome.Refused,
                    Problem = new Problem
                    {
                        Code = "NOT_JOINED",
                        Message = "Join the session first.",
                    },
                }
        );
}
