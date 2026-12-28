using Trax.Core.Functional;
using Trax.Core.Junction;

namespace Trax.Effect.Services.EffectJunction;

/// <summary>
/// Runs an inline step, or a class whose <c>Run</c> parameters are bound one by one, in a service
/// train. It is an <see cref="EffectJunction{TIn,TOut}"/>, so the step is recorded under its name
/// with the junction events, progress and logging a junction class gets.
/// </summary>
internal sealed class BoundEffectJunction<TOut> : EffectJunction<IReadOnlyList<object?>, TOut>
{
    private readonly BoundRun _run;
    private readonly object? _target;

    public BoundEffectJunction(BoundRun run, object? target)
    {
        _run = run;
        _target = target;
        StepName = run.RecordedName;
        DeclaredInput = run.Input ?? typeof(Unit);
        AnswersNull = run.OutputNullable;
    }

    public override Task<TOut> Run(IReadOnlyList<object?> input) =>
        _run.Invoke<TOut>(_target, input, CancellationToken);
}
