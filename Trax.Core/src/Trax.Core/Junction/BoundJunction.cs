using Trax.Core.Functional;

namespace Trax.Core.Junction;

/// <summary>
/// Runs a <see cref="BoundRun"/> as a junction in a plain train, with the arguments the chain
/// found for it.
/// </summary>
internal sealed class BoundJunction<TOut> : Junction<IReadOnlyList<object?>, TOut>
{
    private readonly BoundRun _run;
    private readonly object? _target;

    public BoundJunction(BoundRun run, object? target)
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
