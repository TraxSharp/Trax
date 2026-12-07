using Trax.Core.Junction;

namespace Trax.Api.Tests.Contracts;

/// <summary>Answers whatever <see cref="TrackerAnswers"/> holds for its input type.</summary>
internal sealed class TrackerJunction<TIn, TOut> : Junction<TIn, TOut>
    where TIn : notnull
{
    public override async Task<TOut> Run(TIn input)
    {
        await TrackerAnswers.HoldOf<TIn>().ConfigureAwait(false);
        return TrackerAnswers.Answer<TIn, TOut>(input);
    }
}
