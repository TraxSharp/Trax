using HotChocolate.Subscriptions;
using Trax.Api.Auth;
using Trax.Core.Junction;
using Trax.Samples.ContractSchema.E2E.Ollo.Trains.Models;

namespace Trax.Samples.ContractSchema.E2E.Ollo.Trains.Answers.Answer.Junctions;

public sealed class AnswerJunction : Junction<AnswerInput, AnswerResult>
{
    public override Task<AnswerResult> Run(AnswerInput input) =>
        Task.FromResult(new AnswerResult { Outcome = SendOutcome.Answered });
}
